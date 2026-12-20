using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TerCmd.Contracts.Render;

namespace TerCmd.Shell.Terminal;

/// <summary>
/// Custom character-grid terminal surface: renders the buffer, the structured table blocks and the
/// fixed input bar at the bottom. Owns the line editor state (history, caret, selection).
/// </summary>
public sealed class TerminalControl : FrameworkElement
{
    private readonly TerminalTheme _theme = TerminalTheme.Dark;
    private readonly Typeface _typeface;
    private readonly double _fontSize;
    private readonly double _lineHeightRatio;
    private readonly TerminalBuffer _buffer;
    private readonly VtParser _parser;
    private readonly Dictionary<uint, SolidColorBrush> _brushes = [];
    private readonly List<string> _history = [];
    private readonly StringBuilder _input = new();
    private readonly DispatcherTimer _caretTimer;

    private double _cellWidth = 8;
    private double _cellHeight = 16;
    private int _cols = 120;
    private int _rows = 30;
    private bool _caretOn = true;
    private bool _running;
    private string _cwd = string.Empty;
    private string _version = "0.1.0";
    private string _terminalId = "T-0000";
    private string _aiStatus = string.Empty;
    private bool _lastCommandFailed;
    private int _caret;
    private int _historyIndex = -1;
    private string _historyDraft = string.Empty;
    private CellPos? _selectionAnchor;
    private CellPos? _selectionFocus;
    private bool _selecting;

    public TerminalControl(string fontFamily, double fontSize, double lineHeightRatio = 1.28)
    {
        _fontSize = Math.Max(9, fontSize);
        _lineHeightRatio = Math.Clamp(lineHeightRatio, 1.0, 2.0);
        var family = new FontFamily(string.IsNullOrWhiteSpace(fontFamily) ? "Consolas" : fontFamily);
        _typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);

        MeasureCell();
        _buffer = new TerminalBuffer(_cols, _rows, _theme.Foreground, _theme.Background);
        _parser = new VtParser(_buffer, _theme);

        _caretTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(530),
        };
        _caretTimer.Tick += (_, _) =>
        {
            _caretOn = !_caretOn;
            if (IsKeyboardFocused && !_running)
            {
                InvalidateVisual();
            }
        };
        _caretTimer.Start();

        Loaded += (_, _) =>
        {
            UpdateGridSize();
            Focus();
        };
    }

    public event Action<string>? CommandSubmitted;

    public event Action? CancelRequested;

    public event Action? HideRequested;

    public event Action<int, int>? Resized;

    public IReadOnlyList<string> History => _history;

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
            _cellWidth = Math.Max(4, Math.Round(probe.WidthIncludingTrailingWhitespace));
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

        InvalidateVisual();
    }

    public void SetRunning(bool running)
    {
        _running = running;
        if (!running)
        {
            _aiStatus = string.Empty;
        }

        InvalidateVisual();
    }

    public void SetAiStatus(string? text)
    {
        _aiStatus = text ?? string.Empty;
        InvalidateVisual();
    }

    public void SetCwd(string cwd)
    {
        _cwd = cwd;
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
        var sanitized = text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
        _input.Insert(_caret, sanitized);
        _caret += sanitized.Length;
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
        Keyboard.Focus(this);
        _caretOn = true;
        InvalidateVisual();
    }

    // ---------------------------------------------------------------- rendering

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        dc.DrawRectangle(Brush(_theme.Background), null, new Rect(0, 0, ActualWidth, ActualHeight));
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
            var col = 0;
            var limit = Math.Min(line.Length, _cols);
            while (col < limit)
            {
                var cell = line[col];
                if (cell.IsContinuation)
                {
                    col++;
                    continue;
                }

                var selected = IsSelected(top + row, col);
                var background = selected
                    ? _theme.Selection
                    : cell.Attributes.HasFlag(CellAttributes.Reverse)
                        ? cell.Fg
                        : cell.Bg;

                var start = col;
                var builder = new StringBuilder();
                while (col < limit)
                {
                    var current = line[col];
                    if (current.IsContinuation)
                    {
                        col++;
                        continue;
                    }

                    if (IsSelected(top + row, col) != selected)
                    {
                        break;
                    }

                    if (current.Fg != cell.Fg || current.Bg != cell.Bg || current.Attributes != cell.Attributes)
                    {
                        break;
                    }

                    builder.Append(current.Char);
                    col += CharWidth.Of(current.Char) is 2 ? 2 : 1;
                }

                if (background != _theme.Background)
                {
                    dc.DrawRectangle(Brush(background), null,
                        new Rect(start * _cellWidth, y, (col - start) * _cellWidth, _cellHeight));
                }

                if (builder.Length > 0 && !string.IsNullOrWhiteSpace(builder.ToString()))
                {
                    var foreground = selected
                        ? _theme.Foreground
                        : cell.Attributes.HasFlag(CellAttributes.Reverse)
                            ? cell.Bg
                            : cell.Fg;

                    DrawText(dc, builder.ToString(), start, y, foreground, dpi, cell.Attributes);
                }
            }
        }
    }

    private void DrawText(DrawingContext dc, string text, int col, double y, uint foreground, double dpi, CellAttributes attributes)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            _typeface,
            _fontSize,
            Brush(foreground),
            dpi)
        {
            MaxTextWidth = Math.Max(_cellWidth, (_cols - col) * _cellWidth),
            MaxTextHeight = _cellHeight,
            Trimming = TextTrimming.None,
        };

        var offsetY = y + (_cellHeight - formatted.Height) / 2;
        dc.DrawText(formatted, new Point(col * _cellWidth, offsetY));

        if (attributes.HasFlag(CellAttributes.Underline))
        {
            var pen = new Pen(Brush(foreground), 1);
            dc.DrawLine(pen, new Point(col * _cellWidth, y + _cellHeight - 2),
                new Point(col * _cellWidth + formatted.WidthIncludingTrailingWhitespace, y + _cellHeight - 2));
        }
    }

    private void RenderInputBar(DrawingContext dc)
    {
        var barTop = _rows * _cellHeight;
        var barHeight = Math.Min(_cellHeight, Math.Max(_cellHeight, ActualHeight - barTop));
        dc.DrawRectangle(Brush(_theme.InputBarBackground), null, new Rect(0, barTop, ActualWidth, barHeight));
        dc.DrawRectangle(Brush(_theme.Accent, 0x55), null, new Rect(0, barTop, ActualWidth, 1));

        var promptText = _running ? "\u23F5 " : "\u276F ";
        var promptColor = _running ? _theme.Warning : _lastCommandFailed ? _theme.Error : _theme.Accent;
        var dpi = PixelsPerDip;
        DrawText(dc, promptText, 0, barTop, promptColor, dpi, CellAttributes.Bold);
        var promptWidth = CharWidth.StringWidth(promptText) * _cellWidth;

        var statusText = string.IsNullOrEmpty(_aiStatus) ? _cwd : _aiStatus;
        var statusCells = statusText.Length == 0 ? 0 : CharWidth.StringWidth(statusText) + 2;
        var availableCells = Math.Max(4, _cols - CharWidth.StringWidth(promptText) - statusCells);
        var inputText = _input.ToString();
        var caretWidth = CharWidth.StringWidth(inputText[..Math.Clamp(_caret, 0, inputText.Length)]);
        var scrollCells = caretWidth >= availableCells ? caretWidth - availableCells + 1 : 0;
        var visibleText = SliceByCells(inputText, scrollCells, availableCells);

        var textColor = _input.Length == 0 ? _theme.Dim : _theme.Foreground;
        var inputTextShown = _input.Length == 0 ? "输入命令，双击 ~ 可随时唤出/隐藏" : visibleText;
        DrawText(dc, inputTextShown, CharWidth.StringWidth(promptText), barTop, textColor, dpi, CellAttributes.None);

        if (IsKeyboardFocused && _caretOn && !_running)
        {
            var caretX = promptWidth + Math.Max(0, caretWidth - scrollCells) * _cellWidth;
            var barWidth = Math.Max(2, Math.Round(_cellWidth * 0.16));
            dc.DrawRectangle(Brush(_theme.Accent), null, new Rect(caretX, barTop + 2, barWidth, barHeight - 4));
        }

        if (statusText.Length > 0)
        {
            var statusWidth = CharWidth.StringWidth(statusText) * _cellWidth;
            var x = Math.Max(promptWidth, ActualWidth - statusWidth - 6);
            var statusCol = (int)(x / _cellWidth);
            var color = string.IsNullOrEmpty(_aiStatus) ? _theme.Dim : _theme.Accent;
            DrawText(dc, SliceByCells(statusText, 0, Math.Max(0, _cols - statusCol)), statusCol, barTop, color, dpi,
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

        var command = _input.ToString().Trim();
        if (command.Length == 0)
        {
            return;
        }

        AddHistory(command);
        _parser.Feed($"\u001b[36m\u276F\u001b[0m {command}\n");
        _input.Clear();
        _caret = 0;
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
            _historyDraft = _input.ToString();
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
        _input.Clear();
        _input.Append(text);
        _caret = _input.Length;
        InvalidateVisual();
    }

    private void HandleCommandKey(KeyEventArgs e)
    {
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        switch (e.Key)
        {
            case Key.Escape:
                HideRequested?.Invoke();
                e.Handled = true;
                return;

            case Key.Enter:
                Submit();
                e.Handled = true;
                return;

            case Key.Back:
                if (_caret > 0)
                {
                    _input.Remove(_caret - 1, 1);
                    _caret--;
                }

                e.Handled = true;
                break;

            case Key.Delete:
                if (_caret < _input.Length)
                {
                    _input.Remove(_caret, 1);
                }

                e.Handled = true;
                break;

            case Key.Left:
                _caret = Math.Max(0, _caret - 1);
                e.Handled = true;
                break;

            case Key.Right:
                _caret = Math.Min(_input.Length, _caret + 1);
                e.Handled = true;
                break;

            case Key.Home:
                _caret = 0;
                e.Handled = true;
                break;

            case Key.End:
                _caret = _input.Length;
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

            case Key.Tab:
                _input.Insert(_caret, "    ");
                _caret += 4;
                e.Handled = true;
                break;

            case Key.PageUp:
                _buffer.ScrollView(-_rows / 2);
                ClearSelection();
                e.Handled = true;
                break;

            case Key.PageDown:
                _buffer.ScrollView(_rows / 2);
                ClearSelection();
                e.Handled = true;
                break;

            case Key.C when control:
                if (_running)
                {
                    CancelRequested?.Invoke();
                }
                else if (shift)
                {
                    CopySelection();
                }
                else
                {
                    var selection = GetSelectionText();
                    if (selection.Length > 0)
                    {
                        CopySelection();
                    }
                    else
                    {
                        _input.Clear();
                        _caret = 0;
                    }
                }

                e.Handled = true;
                break;

            case Key.V when control:
                InsertText(GetClipboardText());
                e.Handled = true;
                break;

            case Key.L when control:
                ClearScreen();
                e.Handled = true;
                break;

            case Key.A when control:
                _selectionAnchor = new CellPos(_buffer.ViewTop, 0);
                _selectionFocus = new CellPos(_buffer.TotalLines - 1, _buffer.Cols - 1);
                e.Handled = true;
                break;

            case Key.Insert when shift:
                InsertText(GetClipboardText());
                e.Handled = true;
                break;
        }

        if (e.Handled)
        {
            InvalidateVisual();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        HandleCommandKey(e);
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (!string.IsNullOrEmpty(e.Text) && !e.Text.Contains('\u001b'))
        {
            InsertText(e.Text);
            e.Handled = true;
            InvalidateVisual();
        }
    }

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
        Focus();
        Keyboard.Focus(this);
        var position = e.GetPosition(this);
        var row = (int)(position.Y / _cellHeight);
        var col = (int)(position.X / _cellWidth);

        if (row >= _rows)
        {
            _caret = CaretFromX(position.X);
            ClearSelection();
        }
        else if (row >= 0)
        {
            _selecting = true;
            _selectionAnchor = new CellPos(_buffer.ViewTop + row, col);
            _selectionFocus = _selectionAnchor;
        }

        _caretOn = true;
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

    private int CaretFromX(double x)
    {
        var target = (int)(x / _cellWidth);
        var text = _input.ToString();
        var width = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var cellWidth = CharWidth.Of(text[i]);
            if (width + cellWidth / 2 >= target)
            {
                return i;
            }

            width += cellWidth;
        }

        return text.Length;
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

    private readonly record struct CellPos(int Row, int Col) : IComparable<CellPos>
    {
        public int CompareTo(CellPos other) => Row != other.Row ? Row.CompareTo(other.Row) : Col.CompareTo(other.Col);
    }
}
