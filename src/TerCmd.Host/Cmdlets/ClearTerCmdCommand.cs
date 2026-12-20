using System.Management.Automation;
using TerCmd.Contracts.Render;

namespace TerCmd.Host.Cmdlets;

/// <summary>
/// Clears the TerCmd terminal output (scrollback) while keeping the input line.
/// Backed by Clear-Host / clear / cls / clr inside the TerCmd session.
/// </summary>
[Cmdlet(VerbsCommon.Clear, "TerCmd")]
[OutputType(typeof(void))]
public sealed class ClearTerCmdCommand : PSCmdlet
{
    protected override void EndProcessing()
    {
        var sessionId = SessionState.PSVariable.GetValue(TerCmdRuntime.SessionVariableName) as string;
        TerCmdRuntime.Get(sessionId)?.Emit(new ClearOp());
    }
}
