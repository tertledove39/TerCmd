using System.Text;
using System.Text.RegularExpressions;
using TerCmd.Contracts.Config;
using TerCmd.Contracts.Render;

namespace TerCmd.Shell;

/// <summary>
/// Archives the full terminal transcript of one session to
/// %APPDATA%\TerCmd\archive\&lt;terminalId&gt;_&lt;timestamp&gt;.log.
/// Clearing the screen only clears the view; the archive keeps the history.
/// </summary>
public sealed partial class ShellArchive : IDisposable
{
    private readonly object _gate = new();
    private readonly StreamWriter? _writer;

    public ShellArchive(string terminalId, string version)
    {
        // Archives live inside the software directory (never in %APPDATA%).
        var candidate = Path.Combine(AppContext.BaseDirectory, "archive");
        var errors = new List<string>();
        try
        {
            Directory.CreateDirectory(candidate);
            var probe = Path.Combine(candidate, ".write-probe");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);

            DirectoryPath = candidate;
            FilePath = Path.Combine(candidate, $"{terminalId}_{DateTime.Now:yyyyMMdd_HHmmss}.log");
            _writer = new StreamWriter(FilePath, append: true, new UTF8Encoding(false)) { AutoFlush = true };
            _writer.WriteLine($"# ===== TerCmd {version} · 终端 {terminalId} · {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====");
            return;
        }
        catch (Exception ex)
        {
            errors.Add($"{candidate}: {ex.Message}");
        }

        DirectoryPath = string.Empty;
        FilePath = string.Empty;
        ShellLog.Write("archive init failed: " + string.Join(" | ", errors));
    }

    public string DirectoryPath { get; private set; } = string.Empty;

    public string FilePath { get; private set; } = string.Empty;

    public bool IsAvailable => _writer is not null;

    public void Header(string text) => Write("# " + text);

    public void Command(string command) => Write($">>> {command}");

    public void ClearMarker() => Write("--- 清屏 ---");

    public void Render(RenderOp operation)
    {
        switch (operation)
        {
            case TextOp text:
                Write(StripAnsi(text.Text).TrimEnd('\n'));
                break;

            case TableOp table:
                Write(FormatTable(table));
                break;

            case NoticeOp notice:
                Write($"[{notice.Level}] {notice.Text}");
                break;

            case ClearOp:
                ClearMarker();
                break;
        }
    }

    private void Write(string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        lock (_gate)
        {
            try
            {
                _writer?.WriteLine(text);
            }
            catch
            {
                // archiving must never break the terminal
            }
        }
    }

    private static string FormatTable(TableOp table)
    {
        var columns = table.Columns.Count;
        if (columns == 0)
        {
            return string.Empty;
        }

        var widths = new int[columns];
        for (var i = 0; i < columns; i++)
        {
            widths[i] = table.Columns[i].Length;
        }

        foreach (var row in table.Rows)
        {
            for (var i = 0; i < columns && i < row.Count; i++)
            {
                widths[i] = Math.Max(widths[i], DisplayWidth(row[i] ?? string.Empty));
            }
        }

        var builder = new StringBuilder();
        builder.AppendLine(TableRow(table.Columns, widths));
        builder.AppendLine(string.Join("  ", widths.Select(width => new string('-', width))));
        foreach (var row in table.Rows)
        {
            builder.AppendLine(TableRow(row, widths));
        }

        return builder.ToString().TrimEnd('\n');
    }

    private static string TableRow(IReadOnlyList<string> cells, int[] widths)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < widths.Length; i++)
        {
            var cell = i < cells.Count ? cells[i] ?? string.Empty : string.Empty;
            builder.Append(cell);
            var padding = widths[i] - DisplayWidth(cell);
            if (padding > 0)
            {
                builder.Append(' ', padding);
            }

            if (i < widths.Length - 1)
            {
                builder.Append("  ");
            }
        }

        return builder.ToString();
    }

    private static int DisplayWidth(string text)
    {
        var width = 0;
        foreach (var c in text)
        {
            width += TerCmd.Shell.Terminal.CharWidth.Of(c);
        }

        return width;
    }

    private static string StripAnsi(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        return AnsiEscape().Replace(text, string.Empty);
    }

    [GeneratedRegex("\u001b\\[[0-9;?]*[ -/]*[@-~]")]
    private static partial Regex AnsiEscape();

    public void Dispose()
    {
        lock (_gate)
        {
            try
            {
                _writer?.Dispose();
            }
            catch
            {
                // ignore
            }
        }
    }
}
