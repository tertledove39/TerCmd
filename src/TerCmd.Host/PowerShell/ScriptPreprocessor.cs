using System.Management.Automation.Language;

namespace TerCmd.Host.Pwsh;

/// <summary>
/// Rewrites user scripts that end in a formatting command so the result becomes plain text
/// (TerCmd renders raw objects itself, and format data objects are not serializable views).
/// </summary>
public static class ScriptPreprocessor
{
    private static readonly HashSet<string> FormatCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "format-table",
        "format-list",
        "format-wide",
        "format-custom",
        "out-gridview",
    };

    public static string Prepare(string script, int cols)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return script;
        }

        try
        {
            var ast = Parser.ParseInput(script, out _, out var errors);
            if (errors.Length > 0)
            {
                return script;
            }

            if (ast.EndBlock?.Statements is not { Count: 1 } statements)
            {
                return script;
            }

            if (statements[0] is not PipelineAst { PipelineElements.Count: > 0 } pipeline)
            {
                return script;
            }

            if (pipeline.PipelineElements[^1] is not CommandAst command)
            {
                return script;
            }

            var name = command.GetCommandName();
            if (name is null)
            {
                return script;
            }

            if (name.Equals("out-string", StringComparison.OrdinalIgnoreCase))
            {
                return script;
            }

            if (!FormatCommands.Contains(name))
            {
                return script;
            }

            var width = Math.Max(40, cols);
            var rewritten = script + $" | Out-String -Width {width}";
            var check = Parser.ParseInput(rewritten, out _, out var checkErrors);
            return checkErrors.Length == 0 ? rewritten : script;
        }
        catch
        {
            return script;
        }
    }
}
