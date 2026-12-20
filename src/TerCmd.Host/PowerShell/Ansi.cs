using System.Globalization;

namespace TerCmd.Host.Pwsh;

/// <summary>ANSI SGR helpers used when emitting text render ops.</summary>
public static class Ansi
{
    public const string Reset = "\u001b[0m";

    public static string Red(string text) => Wrap("31", text);

    public static string Green(string text) => Wrap("32", text);

    public static string Yellow(string text) => Wrap("33", text);

    public static string Cyan(string text) => Wrap("36", text);

    public static string Gray(string text) => Wrap("90", text);

    public static string Dim(string text) => Wrap("2;90", text);

    public static string Bold(string text) => Wrap("1", text);

    public static string Wrap(string code, string text) => $"\u001b[{code}m{text}{Reset}";

    public static string Colorize(string? text, ConsoleColor foreground, ConsoleColor background)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return $"\u001b[{ToAnsi(foreground, background: false)};{ToAnsi(background, background: true)}m{text}{Reset}";
    }

    public static int ToAnsi(ConsoleColor color, bool background)
    {
        var index = (int)color;
        var (dark, bright) = index switch
        {
            0 => (30, 90),
            1 => (34, 94),
            2 => (32, 92),
            3 => (36, 96),
            4 => (31, 91),
            5 => (35, 95),
            6 => (33, 93),
            7 => (37, 97),
            8 => (90, 90),
            9 => (94, 94),
            10 => (92, 92),
            11 => (96, 96),
            12 => (91, 91),
            13 => (95, 95),
            14 => (93, 93),
            15 => (97, 97),
            _ => (37, 97),
        };

        var code = index >= 8 ? bright : dark;
        return background ? code + 10 : code;
    }

    public static string FormatNumber(IFormattable value) => value.ToString(null, CultureInfo.CurrentCulture);
}
