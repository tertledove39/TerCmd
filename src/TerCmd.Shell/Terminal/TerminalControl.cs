using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TerCmd.Contracts.Protocol;
using TerCmd.Contracts.Render;

namespace TerCmd.Shell.Terminal;

/// <summary>
/// Character-grid terminal surface: renders the output buffer/tables and hosts the bottom input bar.
/// The input bar is a real WPF TextBox so system IME (Chinese etc.) works natively: inline composition
/// text, candidate window at the caret, selection, paste and undo are handled by WPF/TSF.
/// </summary>
public sealed class TerminalControl : Grid
{
    private readonly TerminalTheme _theme = TerminalTheme.Dark;
    private readonly Typeface _typeface;
    private readonly double _fontSize;
    private readonly double _lineHeightRatio;
    private readonly byte _bgAlpha;
    private readonly TerminalBuffer _buffer;
    private readonly VtParser _parser;
    private readonly Dictionary<uint, SolidColorBrush> _brushes = [];
    private readonly Dictionary<uint, Pen> _pens = [];
    private readonly List<string> _history = [];
    private readonly TextBox _inputBox;
    private bool _renderPending;
    private bool _suppressCompletionReset;

    private double _cellWidth = 8;
    private double _cellHeight = 16;
    private int _cols = 120;
    private int _rows = 30;
    private bool _running;
    private string _cwd = string.Empty;
    private string _version = "0.1.0";
    private string _terminalId = "T-0000";
    private string _aiStatus = string.Empty;
    private bool _lastCommandFailed;
    private int _historyIndex = -1;
    private string _historyDraft = string.Empty;
    private CellPos? _selectionAnchor;
    private CellPos? _selectionFocus;
    private bool _selecting;
    private readonly List<string> _completionMatches = [];
    private int _completionIndex = -1;
    private int _completionStart;
    private int _completionLength;
    private bool _completionPending;

    public TerminalControl(string fontFamily, double fontSize, double lineHeightRatio = 1.28, double opacity = 0.93)
    {
        _fontSize = Math.Max(9, fontSize);
        _lineHeightRatio = Math.Clamp(lineHeightRatio, 1.0, 2.0);
        // Clamp background alpha so the overlay always remains readable and hit-testable.
        _bgAlpha = (byte)Math.Clamp(Math.Round(opacity * 255.0), 51.0, 255.0);
        var family = new FontFamily(string.IsNullOrWhiteSpace(fontFamily) ? "Consolas" : fontFamily);
        _typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Background = Brushes.Transparent;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);

        MeasureCell();
        _buffer = new TerminalBuffer(_cols, _rows, _theme.Foreground, _theme.Background);
        _parser = new VtParser(_buffer, _theme);

        // Real TextBox for the input line: native IME/TSF support (Chinese/Japanese/Korean composition,
        // candidate window at the caret), selection, clipboard, undo and horizontal scrolling.
        _inputBox = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            Foreground = Brush(_theme.Foreground),
            CaretBrush = Brush(_theme.Accent),
            SelectionBrush = Brush(_theme.Selection),
            FontFamily = family,
            FontSize = _fontSize,
            AcceptsReturn = false,
            AcceptsTab = false,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            VerticalContentAlignment = VerticalAlignment.Center,
            FocusVisualStyle = null,
            IsUndoEnabled = true,
        };
        TextOptions.SetTextFormattingMode(_inputBox, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(_inputBox, TextRenderingMode.Grayscale);
        InputMethod.SetIsInputMethodEnabled(_inputBox, true);
        _inputBox.TextChanged += OnInputTextChanged;
        _inputBox.PreviewKeyDown += OnInputPreviewKeyDown;
        Children.Add(_inputBox);

        Loaded += (_, _) =>
        {
            UpdateGridSize();
            _inputBox.Focus();
        };
    }

    public event Action<string>? CommandSubmitted;

    public event Action? CancelRequested;

    public event Action? HideRequested;

    public event Action<int, int>? Resized;

    public IReadOnlyList<string> History => _history;

    /// <summary>Tab-completion provider: receives the current input and caret, returns candidates to cycle.</summary>
    public Func<string, int, Task<CompleteResult>>? Completer { get; set; }

    public bool IsBusy => _running;

    public int Columns => _cols;

    public int VisibleRows => _rows;

    private double PixelsPerDip
    {
        get
        {
            try
            {
                return VisualTreeHelper.GetDpi(this).PixelsPerDip;
            }
            catch
            {
                return 1.0;
            }
        }
    }

    private void MeasureCell()
    {
        try
        {
            var probe = new FormattedText(
                "M",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                _typeface,
                _fontSize,
                Brushes.White,
                PixelsPerDip);
            _cellWidth = Math.Max(4, probe.WidthIncludingTrailingWhitespace);
            // Cell height must fit the full glyph box, otherwise the top row gets clipped.
            _cellHeight = Math.Max(
                Math.Round(_fontSize * _lineHeightRatio),
                Math.Ceiling(probe.Height) + 3);
        }
        catch
        {
            _cellWidth = _fontSize * 0.6;
            _cellHeight = _fontSize * 1.35;
        }
    }

    private void UpdateGridSize()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var cols = Math.Max(20, (int)(ActualWidth / _cellWidth));
        // One row at the bottom is reserved for the input bar.
        var rows = Math.Max(2, (int)(ActualHeight / _cellHeight) - 1);
        if (cols == _cols && rows == _rows)
        {
            return;
        }

        _cols = cols;
        _rows = rows;
        _buffer.Resize(cols, rows);
        LayoutInputBox();
        Resized?.Invoke(cols, rows);
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        UpdateGridSize();
    }

    // ---------------------------------------------------------------- public API

    public void WriteOp(RenderOp operation)
    {
        switch (operation)
        {
            case TextOp text:
                _parser.Feed(text.Text);
                break;
            case TableOp table:
                WriteTable(table);
                break;
            case ClearOp:
                ClearScreen();
                return;
            case NoticeOp notice:
                WriteNotice(notice);
                break;
        }

        RequestRender();
    }

    private void RequestRender()
    {
        if (_renderPending)
        {
            return;
        }

        _renderPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            _renderPending = false;
            InvalidateVisual();
        }));
    }

    public void SetRunning(bool running)
    {
        _running = running;
        if (!running)
        {
            _aiStatus = string.Empty;
        }

        _inputBox.IsReadOnly = running;
        _inputBox.Foreground = Brush(_running ? _theme.Dim : _theme.Foreground);
        LayoutInputBox();
        InvalidateVisual();
    }

    public void SetAiStatus(string? text)
    {
        _aiStatus = text ?? string.Empty;
        LayoutInputBox();
        InvalidateVisual();
    }

    public void SetCwd(string cwd)
    {
        _cwd = cwd;
        LayoutInputBox();
        InvalidateVisual();
    }

    /// <summary>Sets the identity printed in the clear banner: app version and terminal id.</summary>
    public void SetIdentity(string version, string terminalId)
    {
        _version = version;
        _terminalId = terminalId;
    }

    public string TerminalId => _terminalId;

    public void SetLastCommandFailed(bool failed)
    {
        _lastCommandFailed = failed;
        InvalidateVisual();
    }

    public void LoadHistory(IEnumerable<string> history)
    {
        _history.Clear();
        _history.AddRange(history.TakeLast(2000));
    }

    public string? GetLastHistoryEntry() => _history.Count == 0 ? null : _history[^1];

    public void InsertText(string text)
    {
        if (_running)
        {
            return;
        }

        var sanitized = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
        var start = _inputBox.SelectionStart;
        var length = _inputBox.SelectionLength;
        var current = _inputBox.Text;
        if (start < 0 || start > current.Length)
        {
            start = current.Length;
            length = 0;
        }

        if (length > current.Length - start)
        {
            length = current.Length - start;
        }

        var updated = current.Remove(start, length).Insert(start, sanitized);
        ReplaceInputText(updated, start + sanitized.Length);
        ResetCompletion();
        InvalidateVisual();
    }

    public void ClearScreen()
    {
        _buffer.Clear();
        WriteBanner();
        InvalidateVisual();
    }

    /// <summary>Prints the identity banner (also shown after every clear).</summary>
    public void ShowBanner()
    {
        WriteBanner();
        InvalidateVisual();
    }

    private void WriteBanner()
    {
        var line = $"\u001b[36mTerCmd {_version}\u001b[0m  \u001b[90m{_terminalId}\u001b[0m  " +
                   $"\u001b[90m{DateTime.Now:yyyy-MM-dd HH:mm:ss}\u001b[0m\n";
        _parser.Feed(line);
    }

    public void FocusInput()
    {
        Focus();
        Keyboard.Focus(_inputBox);
        _inputBox.Focus();
        _inputBox.CaretIndex = Math.Clamp(_inputBox.CaretIndex, 0, _inputBox.Text.Length);
        InvalidateVisual();
    }

    /// <summary>Positions the input TextBox over the bottom bar (after the prompt, left of the status).</summary>
    private void LayoutInputBox()
    {
        if (_inputBox is null || ActualWidth <= 0 || _cols <= 0)
        {
            return;
        }

        const int promptCells = 2;
        var statusText = string.IsNullOrEmpty(_aiStatus) ? _cwd : _aiStatus;
        var statusCells = statusText.Length == 0 ? 0 : CharWidth.StringWidth(statusText) + 2;
        var availableCells = Math.Max(4, _cols - promptCells - statusCells);
        var left = promptCells * _cellWidth;
        var top = _rows * _cellHeight;
        var width = Math.Max(24, Math.Min(availableCells * _cellWidth, Math.Max(24, ActualWidth - left - 6)));
        var margin = new Thickness(left, top, 0, 0);
        if (_inputBox.Margin != margin)
        {
            _inputBox.Margin = margin;
        }

        if (Math.Abs(_inputBox.Width - width) > 0.1)
        {
            _inputBox.Width = width;
        }

        if (Math.Abs(_inputBox.Height - _cellHeight) > 0.1)
        {
            _inputBox.Height = _cellHeight;
        }

        if (Math.Abs(_inputBox.FontSize - _fontSize) > 0.01)
        {
            _inputBox.FontSize = _fontSize;
        }
    }

    // ---------------------------------------------------------------- rendering

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        dc.DrawRectangle(Brush(_theme.Background, _bgAlpha), null, new Rect(0, 0, ActualWidth, ActualHeight));
        RenderBuffer(dc);
        RenderInputBar(dc);
    }

    private void RenderBuffer(DrawingContext dc)
    {
        var top = _buffer.ViewTop;
        var visible = Math.Min(_rows, _buffer.TotalLines - top);
        var dpi = PixelsPerDip;

        for (var row = 0; row < visible; row++)
        {
            var line = _buffer.Line(top + row);
            var y = row * _cellHeight;
            var limit = Math.Min(line.Length, _cols);

            // Pass 1: cell backgrounds. Selection is only a background overlay here; glyph layout
            // (pass 2) never depends on selection, so selecting text no longer shifts it sideways.
            var backgroundCol = 0;
            while (backgroundCol < limit)
            {
                var cell = line[backgroundCol];
                if (cell.IsContinuation)
                {
                    backgroundCol++;
                    continue;
                }

                var background = BackgroundOf(cell, top + row, backgroundCol);
                var start = backgroundCol;
                backgroundCol += Math.Max(1, CharWidth.Of(cell.Char));
                while (backgroundCol < limit)
                {
                    var next = line[backgroundCol];
                    if (next.IsContinuation)
                    {
                        backgroundCol++;
                        continue;
                    }

                    if (BackgroundOf(next, top + row, backgroundCol) != background)
                    {
                        break;
                    }

                    backgroundCol += Math.Max(1, CharWidth.Of(next.Char));
                }

                if (background != _theme.Background)
                {
                    dc.DrawRectangle(Brush(background), null,
                        new Rect(start * _cellWidth, y, (backgroundCol - start) * _cellWidth, _cellHeight));
                }
            }

            // Pass 2: glyphs grouped by foreground + attributes only; wide characters are drawn
            // individually so they stay pinned to their grid columns.
            var col = 0;
            while (col < limit)
            {
                var cell = line[col];
                if (cell.IsContinuation)
                {
                    col++;
                    continue;
                }

                var cellWidth = CharWidth.Of(cell.Char);
                if (cellWidth <= 0)
                {
                    col++;
                    continue;
                }

                var foreground = ForegroundOf(cell);
                if (cellWidth >= 2)
                {
                    if (!char.IsWhiteSpace(cell.Char))
                    {
                        DrawText(dc, cell.Char.ToString(), col, y, foreground, dpi, cell.Attributes);
                    }

                    col += cellWidth;
                    continue;
                }

                var runStart = col;
                var builder = new StringBuilder();
                while (col < limit)
                {
                    var current = line[col];
                    if (current.IsContinuation)
                    {
                        col++;
                        continue;
                    }

                    if (CharWidth.Of(current.Char) != 1)
                    {
                        break;
                    }

                    if (ForegroundOf(current) != foreground || current.Attributes != cell.Attributes)
                    {
                        break;
                    }

                    builder.Append(current.Char);
                    col++;
                }

                if (builder.Length > 0 && !string.IsNullOrWhiteSpace(builder.ToString()))
                {
                    DrawText(dc, builder.ToString(), runStart, y, foreground, dpi, cell.Attributes);
                }
            }
        }
    }

    private uint BackgroundOf(TerminalCell cell, int row, int col)
    {
        if (IsSelected(row, col))
        {
            return _theme.Selection;
        }

        return cell.Attributes.HasFlag(CellAttributes.Reverse) ? cell.Fg : cell.Bg;
    }

    private static uint ForegroundOf(TerminalCell cell) =>
        cell.Attributes.HasFlag(CellAttributes.Reverse) ? cell.Bg : cell.Fg;

    /// <summary>Draws text aligned to the character grid: narrow runs as one FormattedText, wide chars separately.</summary>
    private void DrawGridText(DrawingContext dc, string text, int startCol, double y, uint foreground, double dpi, CellAttributes attributes)
    {
        var col = startCol;
        var runStart = col;
        var builder = new StringBuilder();

        void Flush()
        {
            if (builder.Length == 0)
            {
                return;
            }

            var run = builder.ToString();
            builder.Clear();
            if (!string.IsNullOrWhiteSpace(run))
            {
                DrawText(dc, run, runStart, y, foreground, dpi, attributes);
            }
        }

        foreach (var ch in text)
        {
            var width = CharWidth.Of(ch);
            if (width != 1)
            {
                Flush();
                if (width >= 2)
                {
                    if (!char.IsWhiteSpace(ch))
                    {
                        DrawText(dc, ch.ToString(), col, y, foreground, dpi, attributes);
                    }

                    col += width;
                }

                runStart = col;
                continue;
            }

            if (builder.Length == 0)
            {
                runStart = col;
            }

            builder.Append(ch);
            col++;
        }

        Flush();
    }

    private void DrawText(DrawingContext dc, string text, int col, double y, uint foreground, double dpi, CellAttributes attributes)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            _typeface,
            _fontSize,
            Brush(foreground),
            dpi)
        {
            // Do not constrain width/height: runs are already sliced to the grid, and MaxTextWidth
            // could wrap the last glyph of a run onto a clipped second line.
            MaxTextWidth = 100000,
            MaxTextHeight = 100000,
            Trimming = TextTrimming.None,
        };

        var offsetY = y + (_cellHeight - formatted.Height) / 2;
        dc.DrawText(formatted, new Point(col * _cellWidth, offsetY));

        if (attributes.HasFlag(CellAttributes.Underline))
        {
            dc.DrawLine(UnderlinePen(foreground), new Point(col * _cellWidth, y + _cellHeight - 2),
                new Point(col * _cellWidth + Math.Min(formatted.WidthIncludingTrailingWhitespace, (_cols - col) * _cellWidth), y + _cellHeight - 2));
        }
    }

    private void RenderInputBar(DrawingContext dc)
    {
        LayoutInputBox();
        var barTop = _rows * _cellHeight;
        var barHeight = Math.Min(_cellHeight, Math.Max(_cellHeight, ActualHeight - barTop));
        var inputAlpha = (byte)Math.Min(255, _bgAlpha + 12);
        dc.DrawRectangle(Brush(_theme.InputBarBackground, inputAlpha), null, new Rect(0, barTop, ActualWidth, barHeight));
        dc.DrawRectangle(Brush(_theme.Accent, 0x55), null, new Rect(0, barTop, ActualWidth, 1));

        var promptText = _running ? "\u23F5 " : "\u276F ";
        var promptColor = _running ? _theme.Warning : _lastCommandFailed ? _theme.Error : _theme.Accent;
        var dpi = PixelsPerDip;
        DrawText(dc, promptText, 0, barTop, promptColor, dpi, CellAttributes.Bold);
        var promptWidth = CharWidth.StringWidth(promptText) * _cellWidth;

        // The editable text, caret, selection and IME composition are rendered by the input TextBox child.
        if (string.IsNullOrEmpty(_inputBox.Text))
        {
            DrawGridText(dc, "输入命令，双击 ~ 可随时唤出/隐藏", CharWidth.StringWidth(promptText), barTop, _theme.Dim, dpi, CellAttributes.None);
        }

        var statusText = string.IsNullOrEmpty(_aiStatus) ? _cwd : _aiStatus;
        if (statusText.Length > 0)
        {
            var statusWidth = CharWidth.StringWidth(statusText) * _cellWidth;
            var x = Math.Max(promptWidth, ActualWidth - statusWidth - 6);
            var statusCol = (int)(x / _cellWidth);
            var color = string.IsNullOrEmpty(_aiStatus) ? _theme.Dim : _theme.Accent;
            DrawGridText(dc, SliceByCells(statusText, 0, Math.Max(0, _cols - statusCol)), statusCol, barTop, color, dpi,
                string.IsNullOrEmpty(_aiStatus) ? CellAttributes.None : CellAttributes.Bold);
        }
    }

    private void DrawText(DrawingContext dc, string text, int col, double y, uint foreground, double dpi, CellAttributes attributes,
        Point? origin = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var brush = Brush(foreground);
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            _typeface,
            _fontSize,
            brush,
            dpi)
        {
            MaxTextWidth = Math.Max(_cellWidth, ActualWidth - col * _cellWidth),
            MaxTextHeight = _cellHeight,
            Trimming = TextTrimming.None,
        };

        if (attributes.HasFlag(CellAttributes.Bold))
        {
            formatted.SetFontWeight(FontWeights.Bold);
        }

        var position = origin ?? new Point(col * _cellWidth, y + (_cellHeight - formatted.Height) / 2);
        dc.DrawText(formatted, position);
    }

    private static string SliceByCells(string text, int skipCells, int maxCells)
    {
        if (text.Length == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        var skipped = 0;
        var used = 0;
        foreach (var c in text)
        {
            var width = CharWidth.Of(c);
            if (skipped < skipCells)
            {
                skipped += width;
                continue;
            }

            if (used + width > maxCells)
            {
                break;
            }

            builder.Append(c);
            used += width;
        }

        return builder.ToString();
    }

    // ---------------------------------------------------------------- structured blocks

    private void WriteNotice(NoticeOp notice)
    {
        var color = notice.Level switch
        {
            "warn" or "warning" => _theme.Warning,
            "error" => _theme.Error,
            "success" => _theme.Success,
            _ => _theme.Accent,
        };

        EnsureFreshLine();
        _buffer.WriteStyledLine("\u00B7 " + notice.Text, color, _theme.Background, CellAttributes.None);
        _buffer.SetCursorColumn(0);
    }

    private void WriteTable(TableOp table)
    {
        if (table.Columns.Count == 0)
        {
            return;
        }

        var columnCount = table.Columns.Count;
        var widths = new int[columnCount];
        for (var i = 0; i < columnCount; i++)
        {
            widths[i] = Math.Min(60, CharWidth.StringWidth(table.Columns[i]));
        }

        foreach (var row in table.Rows)
        {
            for (var i = 0; i < columnCount && i < row.Count; i++)
            {
                widths[i] = Math.Min(60, Math.Max(widths[i], CharWidth.StringWidth(row[i] ?? string.Empty)));
            }
        }

        while (TotalWidth(widths) > _cols && widths.Any(w => w > 4))
        {
            var index = Array.IndexOf(widths, widths.Max());
            widths[index]--;
        }

        EnsureFreshLine();
        WriteTableRow(table.Columns, widths, _theme.Accent, CellAttributes.Bold);
        var separator = string.Join("  ", widths.Select(w => new string('\u2500', w)));
        _buffer.WriteStyledLine(separator, _theme.Dim, _theme.Background, CellAttributes.None);
        foreach (var row in table.Rows)
        {
            WriteTableRow(row, widths, _theme.Foreground, CellAttributes.None);
        }

        _buffer.WriteStyledLine(string.Empty, _theme.Foreground, _theme.Background, CellAttributes.None);
        _buffer.SetCursorColumn(0);
    }

    private void WriteTableRow(IReadOnlyList<string> cells, int[] widths, uint color, CellAttributes attributes)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < widths.Length; i++)
        {
            var cell = i < cells.Count ? cells[i] ?? string.Empty : string.Empty;
            var isNumeric = double.TryParse(cell, NumberStyles.Any, CultureInfo.CurrentCulture, out _);
            builder.Append(isNumeric ? PadLeft(cell, widths[i]) : PadRight(cell, widths[i]));
            if (i < widths.Length - 1)
            {
                builder.Append("  ");
            }
        }

        _buffer.WriteStyledLine(builder.ToString(), color, _theme.Background, attributes);
    }

    private static string PadRight(string text, int width)
    {
        var truncated = Truncate(text, width);
        var padding = width - CharWidth.StringWidth(truncated);
        return truncated + new string(' ', Math.Max(0, padding));
    }

    private static string PadLeft(string text, int width)
    {
        var truncated = Truncate(text, width);
        var padding = width - CharWidth.StringWidth(truncated);
        return new string(' ', Math.Max(0, padding)) + truncated;
    }

    private static string Truncate(string text, int width)
    {
        if (CharWidth.StringWidth(text) <= width)
        {
            return text;
        }

        var builder = new StringBuilder();
        var used = 0;
        foreach (var c in text)
        {
            var cellWidth = CharWidth.Of(c);
            if (used + cellWidth > width - 1)
            {
                break;
            }

            builder.Append(c);
            used += cellWidth;
        }

        return builder.Append('\u2026').ToString();
    }

    private static int TotalWidth(IReadOnlyList<int> widths) => widths.Sum() + 2 * Math.Max(0, widths.Count - 1);

    private void EnsureFreshLine()
    {
        if (_buffer.CursorCol > 0)
        {
            _buffer.NewLine();
            _buffer.SetCursorColumn(0);
        }
    }

    // ---------------------------------------------------------------- input handling

    private bool IsSelected(int row, int col)
    {
        if (_selectionAnchor is not { } anchor || _selectionFocus is not { } focus)
        {
            return false;
        }

        var (start, end) = anchor.CompareTo(focus) <= 0 ? (anchor, focus) : (focus, anchor);
        if (row < start.Row || row > end.Row)
        {
            return false;
        }

        if (row == start.Row && col < start.Col)
        {
            return false;
        }

        return row != end.Row || col <= end.Col;
    }

    private string GetSelectionText()
    {
        if (_selectionAnchor is not { } anchor || _selectionFocus is not { } focus)
        {
            return string.Empty;
        }

        var (start, end) = anchor.CompareTo(focus) <= 0 ? (anchor, focus) : (focus, anchor);
        var builder = new StringBuilder();
        for (var row = start.Row; row <= end.Row && row < _buffer.TotalLines; row++)
        {
            var line = _buffer.Line(row);
            var from = row == start.Row ? start.Col : 0;
            var to = row == end.Row ? end.Col : line.Length - 1;
            var lineBuilder = new StringBuilder();
            for (var col = Math.Max(0, from); col <= Math.Min(to, line.Length - 1); col++)
            {
                var cell = line[col];
                if (!cell.IsContinuation)
                {
                    lineBuilder.Append(cell.Char);
                }
            }

            builder.AppendLine(lineBuilder.ToString().TrimEnd());
        }

        return builder.ToString().TrimEnd();
    }

    private void Submit()
    {
        if (_running)
        {
            return;
        }

        var command = _inputBox.Text.Trim();
        if (command.Length == 0)
        {
            return;
        }

        AddHistory(command);
        _parser.Feed($"\u001b[36m\u276F\u001b[0m {command}\n");
        ResetCompletion();
        ReplaceInputText(string.Empty, 0);
        _historyIndex = -1;
        InvalidateVisual();
        CommandSubmitted?.Invoke(command);
    }

    private void AddHistory(string command)
    {
        if (_history.Count > 0 && _history[^1] == command)
        {
            return;
        }

        _history.Add(command);
        if (_history.Count > 2000)
        {
            _history.RemoveAt(0);
        }
    }

    private void HistoryPrevious()
    {
        if (_history.Count == 0)
        {
            return;
        }

        if (_historyIndex < 0)
        {
            _historyDraft = _inputBox.Text;
            _historyIndex = _history.Count - 1;
        }
        else if (_historyIndex > 0)
        {
            _historyIndex--;
        }

        SetInput(_history[_historyIndex]);
    }

    private void HistoryNext()
    {
        if (_historyIndex < 0)
        {
            return;
        }

        if (_historyIndex < _history.Count - 1)
        {
            _historyIndex++;
            SetInput(_history[_historyIndex]);
        }
        else
        {
            _historyIndex = -1;
            SetInput(_historyDraft);
        }
    }

    private void SetInput(string text)
    {
        ResetCompletion();
        ReplaceInputText(text, text.Length);
        InvalidateVisual();
    }

    /// <summary>Writes the input TextBox without resetting an in-progress completion cycle.</summary>
    private void ReplaceInputText(string text, int caretIndex)
    {
        _suppressCompletionReset = true;
        try
        {
            if (!string.Equals(_inputBox.Text, text, StringComparison.Ordinal))
            {
                _inputBox.Text = text;
            }

            _inputBox.CaretIndex = Math.Clamp(caretIndex, 0, text.Length);
        }
        finally
        {
            _suppressCompletionReset = false;
        }
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_suppressCompletionReset)
        {
            ResetCompletion();
            _historyIndex = -1;
            _historyDraft = string.Empty;
        }

        InvalidateVisual();
    }

    private void ResetCompletion()
    {
        _completionMatches.Clear();
        _completionIndex = -1;
        _completionStart = 0;
        _completionLength = 0;
    }

    /// <summary>
    /// Tab / Shift+Tab completion: first press asks the host (PowerShell TabExpansion2 + TerCmd frontend
    /// commands); following presses cycle through the candidates. Any edit resets the cycle.
    /// </summary>
    private async Task HandleTabAsync(bool reverse)
    {
        if (_running || Completer is null)
        {
            return;
        }

        if (_completionMatches.Count > 0 && _completionIndex >= 0
            && _inputBox.CaretIndex == _completionStart + _completionLength
            && _completionStart + _completionLength <= _inputBox.Text.Length
            && string.CompareOrdinal(_inputBox.Text.Substring(_completionStart, _completionLength), _completionMatches[_completionIndex]) == 0)
        {
            CycleCompletion(reverse ? -1 : 1);
            return;
        }

        if (_completionPending)
        {
            return;
        }

        _completionPending = true;
        var input = _inputBox.Text;
        var caret = _inputBox.CaretIndex;
        CompleteResult result;
        try
        {
            result = await Completer(input, caret);
        }
        catch
        {
            result = new CompleteResult([], caret, 0);
        }
        finally
        {
            _completionPending = false;
        }

        if (_running || _inputBox.CaretIndex != caret || !_inputBox.Text.Equals(input, StringComparison.Ordinal))
        {
            return;
        }

        ApplyCompletion(result, reverse);
    }

    private void ApplyCompletion(CompleteResult result, bool reverse)
    {
        var matches = result.Completions;
        if (matches is null || matches.Length == 0)
        {
            return;
        }

        var text = _inputBox.Text;
        var start = Math.Clamp(result.ReplacementStart, 0, text.Length);
        var length = Math.Clamp(result.ReplacementLength, 0, text.Length - start);
        _completionMatches.Clear();
        _completionMatches.AddRange(matches);
        _completionStart = start;
        _completionIndex = reverse && matches.Length > 1 ? matches.Length - 1 : 0;
        ReplaceToken(_completionStart, length, _completionMatches[_completionIndex]);
        if (_completionMatches.Count <= 1)
        {
            ResetCompletion();
        }
    }

    private void CycleCompletion(int direction)
    {
        if (_completionMatches.Count == 0 || _completionIndex < 0)
        {
            return;
        }

        _completionIndex = (_completionIndex + direction + _completionMatches.Count) % _completionMatches.Count;
        ReplaceToken(_completionStart, _completionLength, _completionMatches[_completionIndex]);
    }

    private void ReplaceToken(int start, int length, string text)
    {
        var current = _inputBox.Text;
        if (start < 0 || start > current.Length)
        {
            return;
        }

        if (length > current.Length - start)
        {
            length = current.Length - start;
        }

        var updated = current.Remove(start, length).Insert(start, text);
        _completionLength = text.Length;
        ReplaceInputText(updated, start + text.Length);
        InvalidateVisual();
    }

    /// <summary>
    /// Key handling on the input TextBox: Enter/Esc/Tab/history/scroll/copy/paste shortcuts. Everything
    /// else (characters, IME composition, Backspace/Delete, Left/Right/Home/End, selection, undo) is
    /// handled natively by the TextBox, so Chinese IME keys never trigger terminal shortcuts.
    /// </summary>
    private void OnInputPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.Escape:
                HideRequested?.Invoke();
                e.Handled = true;
                break;

            case Key.Enter:
                if (!_running)
                {
                    Submit();
                }

                e.Handled = true;
                break;

            case Key.Tab:
                if (!_running)
                {
                    _ = HandleTabAsync(shift);
                }

                e.Handled = true;
                break;

            case Key.Up:
                HistoryPrevious();
                e.Handled = true;
                break;

            case Key.Down:
                HistoryNext();
                e.Handled = true;
                break;

            case Key.PageUp:
                _buffer.ScrollView(-_rows / 2);
                ClearSelection();
                InvalidateVisual();
                e.Handled = true;
                break;

            case Key.PageDown:
                _buffer.ScrollView(_rows / 2);
                ClearSelection();
                InvalidateVisual();
                e.Handled = true;
                break;

            case Key.C when control:
                if (_running)
                {
                    CancelRequested?.Invoke();
                    e.Handled = true;
                }
                else if (HasBufferSelection())
                {
                    CopySelection();
                    e.Handled = true;
                }
                else if (_inputBox.SelectionLength == 0)
                {
                    ReplaceInputText(string.Empty, 0);
                    ResetCompletion();
                    e.Handled = true;
                }

                break;

            case Key.V when control:
                InsertText(GetClipboardText());
                e.Handled = true;
                break;

            case Key.L when control:
                ClearScreen();
                e.Handled = true;
                break;

            case Key.Insert when shift:
                InsertText(GetClipboardText());
                e.Handled = true;
                break;
        }
    }

    private bool HasBufferSelection() => _selectionAnchor is not null && _selectionFocus is not null;
    private void CopySelection()
    {
        var text = GetSelectionText();
        if (text.Length == 0)
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
        }
        catch
        {
            // the clipboard can be locked by another process
        }

        ClearSelection();
        InvalidateVisual();
    }

    private void ClearSelection()
    {
        _selectionAnchor = null;
        _selectionFocus = null;
    }

    private static string GetClipboardText()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    // ---------------------------------------------------------------- mouse

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var position = e.GetPosition(this);
        var row = (int)(position.Y / _cellHeight);
        if (row >= _rows)
        {
            // Clicks on the input bar are handled by the input TextBox child (caret/selection/IME).
            return;
        }

        if (!_inputBox.IsKeyboardFocused)
        {
            _inputBox.Focus();
        }

        var col = (int)(position.X / _cellWidth);
        if (row >= 0)
        {
            _selecting = true;
            _selectionAnchor = new CellPos(_buffer.ViewTop + row, col);
            _selectionFocus = _selectionAnchor;
        }

        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_selecting || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var position = e.GetPosition(this);
        var row = Math.Max(0, (int)(position.Y / _cellHeight));
        var col = (int)(position.X / _cellWidth);
        _selectionFocus = new CellPos(_buffer.ViewTop + row, Math.Max(0, col));
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _selecting = false;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        _buffer.ScrollView(e.Delta > 0 ? -3 : 3);
        InvalidateVisual();
        e.Handled = true;
    }

    private SolidColorBrush Brush(uint color, byte alpha = 0xFF)
    {
        var key = ((uint)alpha << 24) | (color & 0xFFFFFF);
        if (_brushes.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var brush = new SolidColorBrush(Color.FromArgb(
            (byte)(key >> 24),
            (byte)((key >> 16) & 0xFF),
            (byte)((key >> 8) & 0xFF),
            (byte)(key & 0xFF)));
        brush.Freeze();
        _brushes[key] = brush;
        return brush;
    }

    private Pen UnderlinePen(uint color)
    {
        if (_pens.TryGetValue(color, out var cached))
        {
            return cached;
        }

        var pen = new Pen(Brush(color), 1);
        pen.Freeze();
        _pens[color] = pen;
        return pen;
    }

    private readonly record struct CellPos(int Row, int Col) : IComparable<CellPos>
    {
        public int CompareTo(CellPos other) => Row != other.Row ? Row.CompareTo(other.Row) : Col.CompareTo(other.Col);
    }
}
