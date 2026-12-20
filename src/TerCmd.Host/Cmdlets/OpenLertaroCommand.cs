using System.Diagnostics;
using System.Management.Automation;

namespace TerCmd.Host.Cmdlets;

/// <summary>Hands a query over to Lertaro's quick search window via its URI protocol.</summary>
[Cmdlet(VerbsCommon.Open, "Lertaro")]
[Alias("lertaro")]
[OutputType(typeof(string))]
public sealed class OpenLertaroCommand : PSCmdlet
{
    [Parameter(Position = 0, ValueFromRemainingArguments = true, HelpMessage = "要搜索的关键字")]
    public string[] Query { get; set; } = [];

    protected override void EndProcessing()
    {
        var query = string.Join(' ', Query).Trim();
        if (query.Length == 0)
        {
            WriteError(new ErrorRecord(new ArgumentException("用法：lertaro <关键字>"), "EmptyQuery",
                ErrorCategory.InvalidArgument, null));
            return;
        }

        var uri = "lertaro://search/" + Uri.EscapeDataString(query);
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            WriteObject($"已在 Lertaro 中搜索：{query}");
        }
        catch (Exception ex)
        {
            WriteError(new ErrorRecord(
                new InvalidOperationException($"无法调起 Lertaro（{uri}）：{ex.Message}", ex),
                "LertaroLaunchFailed", ErrorCategory.NotSpecified, query));
        }
    }
}
