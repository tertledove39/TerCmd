using System.IO.Pipes;
using System.Text;
using System.Text.RegularExpressions;
using TerCmd.Contracts.Config;
using TerCmd.Contracts.Protocol;
using TerCmd.Contracts.Render;
using TerCmd.Host.Pwsh;
using TerCmd.Host.Sessions;

namespace TerCmd.Host;

internal static partial class Program
{
    public static async Task<int> Main(string[] args)
    {
        var config = ConfigFile.Load();

        if (args.Length > 0 && args[0] is "run" or "--run")
        {
            return await RunHeadlessAsync(config, args).ConfigureAwait(false);
        }

        if (args.Length > 0 && args[0] is "version" or "--version")
        {
            Console.WriteLine("TerCmd.Host 0.1.0 (PowerShell SDK 7.6)");
            return 0;
        }

        if (args.Length > 0 && args[0] is "complete" or "--complete")
        {
            return RunComplete(config, args);
        }

        var pipeName = GetOption(args, "--pipe") ?? "tercmd-default";
        return await ServeAsync(config, pipeName).ConfigureAwait(false);
    }

    private static async Task<int> ServeAsync(TerCmdConfig config, string pipeName)
    {
        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

        Console.WriteLine($"TerCmd.Host ready pipe={pipeName}");
        Console.Out.Flush();

        await server.WaitForConnectionAsync().ConfigureAwait(false);
        await using var connection = new RpcConnection(server);
        await using var sessions = new SessionManager(config, connection);
        connection.RequestHandler = sessions.HandleAsync;
        await connection.RunAsync().ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> RunHeadlessAsync(TerCmdConfig config, string[] args)
    {
        var script = string.Join(' ', args.Skip(1)).Trim();
        if (script.StartsWith("--", StringComparison.Ordinal))
        {
            script = script[2..].Trim();
        }

        if (script.Length == 0)
        {
            Console.Error.WriteLine("用法: TerCmd.Host run \"<script>\"");
            return 2;
        }

        TerCmdRuntime.Config = config;
        TerCmdRuntime.Ai = new TerCmd.Host.Ai.AiService(config.Ai);
        using var session = new PwshSession("headless", config, WriteConsole, _ => { });
        var result = await session.ExecuteAsync(script).ConfigureAwait(false);
        return result.Success ? 0 : 1;
    }

    private static int RunComplete(TerCmdConfig config, string[] args)
    {
        var input = args.Length > 1 ? args[1] : string.Empty;
        var cursor = args.Length > 2 && int.TryParse(args[2], out var parsed) ? parsed : input.Length;
        TerCmdRuntime.Config = config;
        using var session = new PwshSession("complete", config, _ => { }, _ => { });
        var result = session.Complete(input, cursor);
        Console.WriteLine(RpcJson.Serialize(result));
        return 0;
    }

    private static void WriteConsole(RenderOp operation)
    {
        switch (operation)
        {
            case TextOp text:
                Console.Write(AnsiEscape().Replace(text.Text, string.Empty));
                break;

            case TableOp table:
                WriteTable(table);
                break;

            case NoticeOp notice:
                Console.WriteLine($"[{notice.Level}] {notice.Text}");
                break;

            case ClearOp:
                break;
        }
    }

    private static void WriteTable(TableOp table)
    {
        var columns = table.Columns.Count;
        var widths = new int[columns];
        for (var i = 0; i < columns; i++)
        {
            widths[i] = table.Columns[i].Length;
        }

        foreach (var row in table.Rows)
        {
            for (var i = 0; i < columns && i < row.Count; i++)
            {
                widths[i] = Math.Max(widths[i], row[i]?.Length ?? 0);
            }
        }

        var builder = new StringBuilder();
        builder.AppendLine(Row(table.Columns, widths));
        builder.AppendLine(string.Join("  ", widths.Select(w => new string('-', w))));
        foreach (var row in table.Rows)
        {
            builder.AppendLine(Row(row, widths));
        }

        Console.Write(builder.ToString());
    }

    private static string Row(IReadOnlyList<string> cells, int[] widths)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < widths.Length; i++)
        {
            var cell = i < cells.Count ? cells[i] ?? string.Empty : string.Empty;
            if (cell.Length > widths[i])
            {
                cell = cell[..Math.Max(0, widths[i] - 1)] + "…";
            }

            builder.Append(cell.PadRight(widths[i]));
            if (i < widths.Length - 1)
            {
                builder.Append("  ");
            }
        }

        return builder.ToString();
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    [GeneratedRegex("\u001b\\[[0-9;?]*[ -/]*[@-~]")]
    private static partial Regex AnsiEscape();
}
