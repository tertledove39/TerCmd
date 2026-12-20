using System.Globalization;

namespace TerCmd.Shell.Terminal;

public struct TerminalCell
{
    public char Char;
    public uint Fg;
    public uint Bg;
    public CellAttributes Attributes;

    /// <summary>Second cell of a double-width (CJK) character.</summary>
    public bool IsContinuation;

    public static TerminalCell Blank(uint fg, uint bg) => new()
    {
        Char = ' ',
        Fg = fg,
        Bg = bg,
        Attributes = CellAttributes.None,
        IsContinuation = false,
    };
}

[Flags]
public enum CellAttributes : byte
{
    None = 0,
    Bold = 1,
    Dim = 2,
    Italic = 4,
    Underline = 8,
    Reverse = 16,
}

/// <summary>Terminal display width (East Asian wide characters occupy two cells).</summary>
public static class CharWidth
{
    public static int Of(char c)
    {
        if (c == '\0')
        {
            return 0;
        }

        if (char.IsControl(c))
        {
            return 0;
        }

        if (char.IsLowSurrogate(c) || char.IsHighSurrogate(c))
        {
            return 1;
        }

        var category = CharUnicodeInfo.GetUnicodeCategory(c);
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
        {
            return 0;
        }

        return IsWide(c) ? 2 : 1;
    }

    public static bool IsWide(char c) =>
        c is >= (char)0x1100 and <= (char)0x115F
        || c is >= (char)0x2E80 and <= (char)0x303E
        || c is >= (char)0x3041 and <= (char)0x33FF
        || c is >= (char)0x3400 and <= (char)0x4DBF
        || c is >= (char)0x4E00 and <= (char)0x9FFF
        || c is >= (char)0xA000 and <= (char)0xA4CF
        || c is >= (char)0xAC00 and <= (char)0xD7A3
        || c is >= (char)0xF900 and <= (char)0xFAFF
        || c is >= (char)0xFE30 and <= (char)0xFE4F
        || c is >= (char)0xFF00 and <= (char)0xFF60
        || c is >= (char)0xFFE0 and <= (char)0xFFE6;

    public static int StringWidth(string text)
    {
        var width = 0;
        foreach (var c in text)
        {
            width += Of(c);
        }

        return width;
    }
}
