using System.Diagnostics;

namespace TerCmd.Shell;

/// <summary>Very small file logger so the GUI-only app leaves a diagnosable trace.</summary>
internal static class ShellLog
{
    private static readonly object Gate = new();

    /// <summary>Writable locations, tried in order (next to the exe first, then the user profile).</summary>
    private static readonly string[] Paths =
    [
        Path.Combine(AppContext.BaseDirectory, "shell.log"),
        Path.Combine(TerCmd.Contracts.Config.ConfigFile.DirectoryPath, "shell.log"),
    ];

    public static string FilePath => Paths[0];

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}";
        lock (Gate)
        {
            foreach (var path in Paths)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.AppendAllText(path, line);
                    break;
                }
                catch
                {
                    // try the next location
                }
            }
        }

        Debug.WriteLine("[tercmd] " + message);
    }

    public static void Error(string message, Exception? exception = null)
        => Write(exception is null ? message : $"{message}: {exception}");
}
