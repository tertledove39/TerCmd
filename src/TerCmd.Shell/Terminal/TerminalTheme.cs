using System.Globalization;

namespace TerCmd.Shell.Terminal;

/// <summary>Color theme plus the xterm 256-color palette.</summary>
public sealed class TerminalTheme
{
    public static TerminalTheme Dark { get; } = new();

    public uint Background { get; init; } = 0x0B0F17;

    public uint Foreground { get; init; } = 0xD7E0F0;

    public uint InputBarBackground { get; init; } = 0x121A26;

    public uint Accent { get; init; } = 0x4CC2FF;

    public uint Selection { get; init; } = 0x2C4B6B;

    public uint Dim { get; init; } = 0x6E7A8F;

    public uint Error { get; init; } = 0xF07070;

    public uint Warning { get; init; } = 0xE5C07B;

    public uint Success { get; init; } = 0x7EC699;

    public uint[] Palette { get; }

    public TerminalTheme()
    {
        Palette = new uint[256];
        uint[] baseColors =
        [
            0x1B1F27, // black
            0xE06C75, // red
            0x98C379, // green
            0xE5C07B, // yellow
            0x61AFEF, // blue
            0xC678DD, // magenta
            0x56B6C2, // cyan
            0xD7DAE0, // white
            0x5C6370, // bright black
            0xE88C94, // bright red
            0xB4D68C, // bright green
            0xF0D49B, // bright yellow
            0x8CC4F5, // bright blue
            0xD9A0EA, // bright magenta
            0x7FD1DB, // bright cyan
            0xFFFFFF, // bright white
        ];

        for (var i = 0; i < 16; i++)
        {
            Palette[i] = baseColors[i];
        }

        var levels = new[] { 0, 95, 135, 175, 215, 255 };
        for (var i = 0; i < 216; i++)
        {
            var r = levels[i / 36 % 6];
            var g = levels[i / 6 % 6];
            var b = levels[i % 6];
            Palette[16 + i] = (uint)((r << 16) | (g << 8) | b);
        }

        for (var i = 0; i < 24; i++)
        {
            var level = 8 + i * 10;
            Palette[232 + i] = (uint)((level << 16) | (level << 8) | level);
        }
    }

    public uint Color256(int index)
    {
        if (index < 0)
        {
            index = 0;
        }

        return Palette[index % 256];
    }

    public int ConsoleColorToRgb(ConsoleColor color, bool background) => color switch
    {
        ConsoleColor.Black => background ? 0x000000 : 0x1B1F27,
        ConsoleColor.DarkBlue => 0x2E4C7E,
        ConsoleColor.DarkGreen => 0x3E6B47,
        ConsoleColor.DarkCyan => 0x33635F,
        ConsoleColor.DarkRed => 0x7E3B3B,
        ConsoleColor.DarkMagenta => 0x6B3E7E,
        ConsoleColor.DarkYellow => 0x7E6B3B,
        ConsoleColor.Gray => 0xC0C8D8,
        ConsoleColor.DarkGray => 0x6E7A8F,
        ConsoleColor.Blue => 0x61AFEF,
        ConsoleColor.Green => 0x98C379,
        ConsoleColor.Cyan => 0x56B6C2,
        ConsoleColor.Red => 0xE06C75,
        ConsoleColor.Magenta => 0xC678DD,
        ConsoleColor.Yellow => 0xE5C07B,
        ConsoleColor.White => 0xFFFFFF,
        _ => 0xFFFFFF,
    };

    public static uint FromRgb(byte r, byte g, byte b) => (uint)((r << 16) | (g << 8) | b);

    public static string ToHex(uint color) => $"#{color:X6}";
}
