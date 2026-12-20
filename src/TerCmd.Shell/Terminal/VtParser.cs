using System.Globalization;
using System.Text;

namespace TerCmd.Shell.Terminal;

/// <summary>
/// State-machine VT/ANSI parser covering the subset needed for PowerShell and native tool output:
/// SGR colors (16/256/truecolor), cursor movement, erase, scroll regions, cursor visibility, OSC titles.
/// </summary>
public sealed class VtParser
{
    private enum State
    {
        Ground,
        Escape,
        Csi,
        Osc,
        OscEscape,
        Charset,
    }

    private readonly TerminalBuffer _buffer;
    private readonly TerminalTheme _theme;
    private readonly StringBuilder _sequence = new();
    private State _state = State.Ground;
    private int _savedRow;
    private int _savedCol;
    private TerminalCell _savedStyle;

    public VtParser(TerminalBuffer buffer, TerminalTheme theme)
    {
        _buffer = buffer;
        _theme = theme;
        ResetStyle();
        _savedStyle = _buffer.Style;
    }

    public string? Title { get; private set; }

    public void Reset()
    {
        _state = State.Ground;
        _sequence.Clear();
        ResetStyle();
    }

    public void Feed(string text)
    {
        foreach (var c in text)
        {
            Feed(c);
        }
    }

    private void Feed(char c)
    {
        switch (_state)
        {
            case State.Ground:
                if (c == '\u001b')
                {
                    _state = State.Escape;
                }
                else
                {
                    _buffer.Write(c);
                }

                break;

            case State.Escape:
                HandleEscape(c);
                break;

            case State.Csi:
                if (c is >= '@' and <= '~')
                {
                    Dispatch(c);
                    _state = State.Ground;
                }
                else if (c == '\u001b')
                {
                    _state = State.Escape;
                }
                else
                {
                    _sequence.Append(c);
                }

                break;

            case State.Osc:
                if (c == '\a')
                {
                    CompleteOsc();
                }
                else if (c == '\u001b')
                {
                    _state = State.OscEscape;
                }
                else
                {
                    _sequence.Append(c);
                }

                break;

            case State.OscEscape:
                if (c == '\\')
                {
                    CompleteOsc();
                }
                else
                {
                    _sequence.Append(c);
                    _state = State.Osc;
                }

                break;

            case State.Charset:
                _state = State.Ground;
                break;
        }
    }

    private void CompleteOsc()
    {
        var text = _sequence.ToString();
        _sequence.Clear();
        _state = State.Ground;
        var separator = text.IndexOf(';');
        if (separator > 0)
        {
            var command = text[..separator];
            if (command is "0" or "2")
            {
                Title = text[(separator + 1)..];
            }
        }
    }

    private void HandleEscape(char c)
    {
        _state = State.Ground;
        switch (c)
        {
            case '[':
                _sequence.Clear();
                _state = State.Csi;
                break;
            case ']':
                _sequence.Clear();
                _state = State.Osc;
                break;
            case '(':
            case ')':
            case '*':
            case '+':
                _state = State.Charset;
                break;
            case '7':
                SaveCursor();
                break;
            case '8':
                RestoreCursor();
                break;
            case 'D':
                _buffer.LineFeed();
                break;
            case 'E':
                _buffer.LineFeed();
                _buffer.SetCursorColumn(0);
                break;
            case 'M':
                _buffer.ReverseIndex();
                break;
            case 'c':
                _buffer.Clear();
                ResetStyle();
                break;
        }
    }

    private void SaveCursor()
    {
        _savedRow = _buffer.CursorRow;
        _savedCol = _buffer.CursorCol;
        _savedStyle = _buffer.Style;
    }

    private void RestoreCursor()
    {
        _buffer.MoveToViewport(_savedRow - _buffer.ViewTop, _savedCol);
        _buffer.Style = _savedStyle;
    }

    private void Dispatch(char final)
    {
        var raw = _sequence.ToString();
        _sequence.Clear();
        var isPrivate = raw.StartsWith('?');
        if (isPrivate)
        {
            raw = raw[1..];
        }

        var parts = raw.Length == 0 ? [""] : raw.Split(';');
        var first = Param(parts, 0, 1);
        var second = Param(parts, 1, 1);

        switch (final)
        {
            case 'm':
                ApplySgr(parts);
                break;

            case 'H':
            case 'f':
                _buffer.MoveToViewport(first - 1, second - 1);
                break;

            case 'A':
                _buffer.MoveCursor(-Math.Max(1, first), 0);
                break;

            case 'B':
            case 'e':
                _buffer.MoveCursor(Math.Max(1, first), 0);
                break;

            case 'C':
            case 'a':
                _buffer.MoveCursor(0, Math.Max(1, first));
                break;

            case 'D':
                _buffer.MoveCursor(0, -Math.Max(1, first));
                break;

            case 'E':
                _buffer.MoveCursor(Math.Max(1, first), 0);
                _buffer.SetCursorColumn(0);
                break;

            case 'F':
                _buffer.MoveCursor(-Math.Max(1, first), 0);
                _buffer.SetCursorColumn(0);
                break;

            case 'G':
            case '`':
                _buffer.SetCursorColumn(first - 1);
                break;

            case 'd':
                _buffer.MoveToViewport(first - 1, _buffer.CursorCol);
                break;

            case 'J':
                _buffer.EraseInDisplay(Param(parts, 0, 0));
                break;

            case 'K':
                _buffer.EraseInLine(Param(parts, 0, 0));
                break;

            case 'h':
                ApplyMode(parts, enable: true, isPrivate);
                break;

            case 'l':
                ApplyMode(parts, enable: false, isPrivate);
                break;

            case 'r':
                _buffer.ResetScrollRegion();
                break;

            case 'S':
                _buffer.ScrollUp(Math.Max(1, first));
                break;

            case 'T':
                _buffer.ScrollDown(Math.Max(1, first));
                break;

            case 's':
                SaveCursor();
                break;

            case 'u':
                RestoreCursor();
                break;

            case 'L':
                _buffer.ScrollDown(Math.Max(1, first));
                break;

            case 'M':
                _buffer.ScrollUp(Math.Max(1, first));
                break;

            case 'X':
                _buffer.EraseInLine(0);
                break;
        }
    }

    private void ApplyMode(string[] parts, bool enable, bool isPrivate)
    {
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mode))
            {
                continue;
            }

            switch (mode)
            {
                case 7:
                    _buffer.AutoWrap = enable;
                    break;
                case 25:
                    _buffer.CursorVisible = enable;
                    break;
            }
        }
    }

    private static int Param(string[] parts, int index, int fallback)
    {
        if (index >= parts.Length)
        {
            return fallback;
        }

        return int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    private void ApplySgr(string[] parts)
    {
        var style = _buffer.Style;
        var foreground = style.Fg;
        var background = style.Bg;
        var attributes = style.Attributes;

        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Length == 0)
            {
                part = "0";
            }

            if (part.Contains(':', StringComparison.Ordinal))
            {
                part = part.Replace(':', ';');
            }

            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
            {
                continue;
            }

            switch (code)
            {
                case 0:
                    foreground = _theme.Foreground;
                    background = _theme.Background;
                    attributes = CellAttributes.None;
                    break;
                case 1:
                    attributes |= CellAttributes.Bold;
                    break;
                case 2:
                    attributes |= CellAttributes.Dim;
                    break;
                case 3:
                    attributes |= CellAttributes.Italic;
                    break;
                case 4:
                    attributes |= CellAttributes.Underline;
                    break;
                case 7:
                    attributes |= CellAttributes.Reverse;
                    break;
                case 22:
                    attributes &= ~(CellAttributes.Bold | CellAttributes.Dim);
                    break;
                case 23:
                    attributes &= ~CellAttributes.Italic;
                    break;
                case 24:
                    attributes &= ~CellAttributes.Underline;
                    break;
                case 27:
                    attributes &= ~CellAttributes.Reverse;
                    break;
                case >= 30 and <= 37:
                    foreground = _theme.Color256(code - 30);
                    break;
                case 39:
                    foreground = _theme.Foreground;
                    break;
                case >= 40 and <= 47:
                    background = _theme.Color256(code - 40);
                    break;
                case 49:
                    background = _theme.Background;
                    break;
                case >= 90 and <= 97:
                    foreground = _theme.Color256(code - 90 + 8);
                    break;
                case >= 100 and <= 107:
                    background = _theme.Color256(code - 100 + 8);
                    break;
                case 38:
                case 48:
                {
                    var isForeground = code == 38;
                    if (i + 1 < parts.Length && parts[i + 1] == "5" && i + 2 < parts.Length &&
                        int.TryParse(parts[i + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                    {
                        var color = _theme.Color256(index);
                        if (isForeground)
                        {
                            foreground = color;
                        }
                        else
                        {
                            background = color;
                        }

                        i += 2;
                    }
                    else if (i + 1 < parts.Length && parts[i + 1] == "2" && i + 4 < parts.Length)
                    {
                        if (int.TryParse(parts[i + 2], out var r) && int.TryParse(parts[i + 3], out var g) &&
                            int.TryParse(parts[i + 4], out var b))
                        {
                            var color = TerminalTheme.FromRgb((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255));
                            if (isForeground)
                            {
                                foreground = color;
                            }
                            else
                            {
                                background = color;
                            }
                        }

                        i += 4;
                    }

                    break;
                }
            }
        }

        _buffer.Style = new TerminalCell
        {
            Char = ' ',
            Fg = foreground,
            Bg = background,
            Attributes = attributes,
        };
    }

    private void ResetStyle()
    {
        _buffer.Style = TerminalCell.Blank(_theme.Foreground, _theme.Background);
    }
}
