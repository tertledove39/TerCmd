namespace TerCmd.Shell.Terminal;

/// <summary>
/// Append-only character grid with a viewport. Cursor positions are absolute line indices;
/// ViewTop tracks the first visible line.
/// </summary>
public sealed class TerminalBuffer
{
    private readonly List<TerminalCell[]> _lines = [];

    public TerminalBuffer(int cols, int rows, uint defaultFg, uint defaultBg)
    {
        Cols = Math.Max(20, cols);
        Rows = Math.Max(2, rows);
        DefaultFg = defaultFg;
        DefaultBg = defaultBg;
        Style = TerminalCell.Blank(defaultFg, defaultBg);
        EnsureLine(0);
    }

    public int Cols { get; private set; }

    public int Rows { get; private set; }

    public uint DefaultFg { get; }

    public uint DefaultBg { get; }

    public int TotalLines => _lines.Count;

    public int CursorRow { get; private set; }

    public int CursorCol { get; private set; }

    public TerminalCell Style;

    public bool AutoWrap { get; set; } = true;

    public bool CursorVisible { get; set; } = true;

    public int ViewTop { get; private set; }

    public bool FollowBottom { get; private set; } = true;

    public int ScrollTop { get; private set; }

    public int ScrollBottom { get; private set; }

    public int MaxLines { get; set; } = 20000;

    public TerminalCell[] Line(int index) => _lines[index];

    public void Resize(int cols, int rows)
    {
        cols = Math.Max(20, cols);
        rows = Math.Max(2, rows);
        if (cols == Cols && rows == Rows)
        {
            return;
        }

        for (var i = 0; i < _lines.Count; i++)
        {
            var old = _lines[i];
            if (old.Length == cols)
            {
                continue;
            }

            var resized = new TerminalCell[cols];
            for (var c = 0; c < cols; c++)
            {
                resized[c] = c < old.Length ? old[c] : TerminalCell.Blank(DefaultFg, DefaultBg);
            }

            _lines[i] = resized;
        }

        Cols = cols;
        Rows = rows;
        CursorCol = Math.Clamp(CursorCol, 0, Cols);
        ResetScrollRegion();
        UpdateView();
    }

    public void ResetScrollRegion()
    {
        ScrollTop = 0;
        ScrollBottom = Rows - 1;
    }

    public void Clear()
    {
        _lines.Clear();
        _lines.Add(NewLineArray());
        CursorRow = 0;
        CursorCol = 0;
        ViewTop = 0;
        FollowBottom = true;
        AutoWrap = true;
        CursorVisible = true;
        Style = TerminalCell.Blank(DefaultFg, DefaultBg);
        ResetScrollRegion();
    }

    public void Write(char c)
    {
        switch (c)
        {
            case '\r':
                CursorCol = 0;
                return;
            case '\n':
                NewLine();
                // Treat LF as newline+carriage-return (smart LNM); most tools here emit bare "\n".
                CursorCol = 0;
                return;
            case '\b':
                CursorCol = Math.Max(0, CursorCol - 1);
                return;
            case '\t':
                Tab();
                return;
            case '\a':
                return;
            case '\u001b':
                return;
        }

        var width = CharWidth.Of(c);
        if (width <= 0)
        {
            return;
        }

        if (CursorCol + width > Cols)
        {
            if (AutoWrap)
            {
                NewLine();
                CursorCol = 0;
            }
            else
            {
                return;
            }
        }

        var line = EnsureLine(CursorRow);
        line[CursorCol] = new TerminalCell
        {
            Char = c,
            Fg = Style.Fg,
            Bg = Style.Bg,
            Attributes = Style.Attributes,
            IsContinuation = false,
        };

        if (width == 2 && CursorCol + 1 < Cols)
        {
            line[CursorCol + 1] = new TerminalCell
            {
                Char = '\0',
                Fg = Style.Fg,
                Bg = Style.Bg,
                Attributes = Style.Attributes,
                IsContinuation = true,
            };
        }

        CursorCol += width;
        if (CursorCol >= Cols)
        {
            CursorCol = Cols;
        }

        UpdateView();
    }

    public void WriteText(string text)
    {
        foreach (var c in text)
        {
            Write(c);
        }
    }

    private void Tab()
    {
        var next = (CursorCol / 8 + 1) * 8;
        CursorCol = Math.Min(Cols, next);
    }

    public void NewLine()
    {
        CursorRow++;
        EnsureLine(CursorRow);
        UpdateView();
        TrimScrollback();
    }

    private void UpdateView()
    {
        if (FollowBottom)
        {
            ViewTop = Math.Max(0, _lines.Count - Rows);
        }
    }

    public void ScrollView(int delta)
    {
        var maxTop = Math.Max(0, _lines.Count - Rows);
        var top = Math.Clamp(ViewTop + delta, 0, maxTop);
        ViewTop = top;
        FollowBottom = top >= maxTop;
    }

    public void ScrollToBottom()
    {
        FollowBottom = true;
        ViewTop = Math.Max(0, _lines.Count - Rows);
    }

    public void MoveToViewport(int row, int col)
    {
        var absoluteRow = ViewTop + row;
        CursorRow = Math.Clamp(absoluteRow, 0, Math.Max(0, _lines.Count - 1));
        CursorCol = Math.Clamp(col, 0, Cols);
        EnsureLine(CursorRow);
    }

    public void MoveCursor(int deltaRow, int deltaCol)
    {
        CursorRow = Math.Clamp(CursorRow + deltaRow, 0, Math.Max(0, _lines.Count - 1));
        CursorCol = Math.Clamp(CursorCol + deltaCol, 0, Cols);
        EnsureLine(CursorRow);
    }

    public void SetCursorColumn(int col) => CursorCol = Math.Clamp(col, 0, Cols);

    public void LineFeed()
    {
        if (CursorRow >= ViewTop + ScrollTop + ScrollBottom)
        {
            ScrollUp(1);
        }
        else
        {
            CursorRow++;
            EnsureLine(CursorRow);
            UpdateView();
        }
    }

    public void ReverseIndex()
    {
        if (CursorRow == ViewTop + ScrollTop)
        {
            ScrollDown(1);
        }
        else
        {
            CursorRow = Math.Max(0, CursorRow - 1);
        }
    }

    public void ScrollUp(int lines)
    {
        lines = Math.Max(0, Math.Min(lines, Rows));
        var regionTop = Math.Clamp(ViewTop + ScrollTop, 0, Math.Max(0, _lines.Count - 1));
        var regionBottom = Math.Clamp(ViewTop + ScrollBottom, regionTop, Math.Max(0, _lines.Count - 1));
        for (var i = 0; i < lines; i++)
        {
            if (_lines.Count == 0)
            {
                break;
            }

            if (regionTop < _lines.Count)
            {
                _lines.RemoveAt(regionTop);
            }

            _lines.Insert(Math.Min(regionBottom, _lines.Count), NewLineArray());
        }

        UpdateView();
    }

    public void ScrollDown(int lines)
    {
        lines = Math.Max(0, Math.Min(lines, Rows));
        var regionTop = Math.Clamp(ViewTop + ScrollTop, 0, Math.Max(0, _lines.Count - 1));
        var regionBottom = Math.Clamp(ViewTop + ScrollBottom, regionTop, Math.Max(0, _lines.Count - 1));
        for (var i = 0; i < lines; i++)
        {
            _lines.Insert(regionTop, NewLineArray());
            if (regionBottom + 1 < _lines.Count)
            {
                _lines.RemoveAt(regionBottom + 1);
            }
        }

        UpdateView();
    }

    public void EraseInLine(int mode)
    {
        var line = EnsureLine(CursorRow);
        switch (mode)
        {
            case 0:
                for (var c = CursorCol; c < Cols; c++)
                {
                    line[c] = BlankCell();
                }

                break;
            case 1:
                for (var c = 0; c <= Math.Min(CursorCol, Cols - 1); c++)
                {
                    line[c] = BlankCell();
                }

                break;
            case 2:
                for (var c = 0; c < Cols; c++)
                {
                    line[c] = BlankCell();
                }

                break;
        }
    }

    public void EraseInDisplay(int mode)
    {
        switch (mode)
        {
            case 0:
                EraseInLine(0);
                if (CursorRow + 1 < _lines.Count)
                {
                    _lines.RemoveRange(CursorRow + 1, _lines.Count - CursorRow - 1);
                }

                break;
            case 1:
                for (var row = 0; row < CursorRow && row < _lines.Count; row++)
                {
                    var line = _lines[row];
                    for (var c = 0; c < Cols; c++)
                    {
                        line[c] = BlankCell();
                    }
                }

                EraseInLine(1);
                break;
            case 2:
                Clear();
                break;
        }

        UpdateView();
    }

    private TerminalCell BlankCell() => TerminalCell.Blank(Style.Bg == DefaultBg ? DefaultFg : Style.Fg, Style.Bg);

    private TerminalCell[] NewLineArray()
    {
        var line = new TerminalCell[Cols];
        for (var i = 0; i < Cols; i++)
        {
            line[i] = TerminalCell.Blank(DefaultFg, DefaultBg);
        }

        return line;
    }

    private TerminalCell[] EnsureLine(int index)
    {
        while (_lines.Count <= index)
        {
            _lines.Add(NewLineArray());
        }

        return _lines[index];
    }

    private void TrimScrollback()
    {
        while (_lines.Count > MaxLines)
        {
            _lines.RemoveAt(0);
            CursorRow = Math.Max(0, CursorRow - 1);
            ViewTop = Math.Max(0, ViewTop - 1);
        }
    }

    /// <summary>Used by the table renderer to append a full styled line of text.</summary>
    public void WriteStyledLine(string text, uint fg, uint bg, CellAttributes attributes)
    {
        var saved = Style;
        Style = new TerminalCell { Fg = fg, Bg = bg, Attributes = attributes };
        WriteText(text);
        Style = saved;
        NewLine();
        CursorCol = 0;
    }
}
