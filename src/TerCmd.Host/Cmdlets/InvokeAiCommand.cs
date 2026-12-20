using System.Collections;
using System.Management.Automation;
using System.Text.Json;
using System.Text.Json.Nodes;
using TerCmd.Contracts.Render;
using TerCmd.Host.Ai;

namespace TerCmd.Host.Cmdlets;

/// <summary>
/// ai "prompt" [-As shape|json|text|type] [-Input input] [-System sys] [-Model m]
/// Calls the configured chat model and returns a typed object into the PowerShell pipeline.
/// </summary>
[Cmdlet(VerbsLifecycle.Invoke, "Ai")]
[OutputType(typeof(object))]
[Alias("ai")]
public sealed class InvokeAiCommand : PSCmdlet
{
    [Parameter(Mandatory = true, Position = 0, HelpMessage = "自然语言提示词")]
    [AllowEmptyString]
    public string Prompt { get; set; } = string.Empty;

    /// <summary>Output type: 'json' | 'text' | shape hashtable | [Type] | 'string[]' etc.</summary>
    [Parameter]
    [Alias("OutputType")]
    public object? As { get; set; }

    /// <summary>Path to a raw JSON Schema file.</summary>
    [Parameter]
    public string? Schema { get; set; }

    [Parameter]
    public string? System { get; set; }

    [Parameter]
    public string? Model { get; set; }

    /// <summary>Explicit input object (alternative to pipeline input).</summary>
    [Parameter]
    public object? Input { get; set; }

    [Parameter(ValueFromPipeline = true)]
    public PSObject? InputObject { get; set; }

    /// <summary>Print the final prompt to the terminal for debugging.</summary>
    [Parameter]
    public SwitchParameter Explain { get; set; }

    [Parameter]
    public SwitchParameter NoStream { get; set; }

    protected override void ProcessRecord()
    {
        object? input = InputObject is not null ? InputObject : Input;
        if (InputObject is null && Input is null)
        {
            input = null;
        }

        ProcessOne(input);
    }

    private void ProcessOne(object? input)
    {
        var ai = TerCmdRuntime.Ai;
        if (ai is null)
        {
            WriteError(new ErrorRecord(
                new InvalidOperationException("AI 服务未初始化，请通过 TerCmd 后端运行。"),
                "AiNotReady", ErrorCategory.NotSpecified, null));
            return;
        }

        var sessionId = SessionState.PSVariable.GetValue(TerCmdRuntime.SessionVariableName) as string;
        var context = TerCmdRuntime.Get(sessionId);

        AiOutputSpec outputSpec;
        try
        {
            outputSpec = SchemaBuilder.FromAs(As, Schema);
        }
        catch (Exception ex)
        {
            ThrowTerminatingError(new ErrorRecord(ex, "AiInvalidOutputSpec", ErrorCategory.InvalidArgument, As));
            return;
        }

        var inputJson = SerializeInput(input);
        var request = new AiRequest
        {
            Prompt = Prompt,
            System = System,
            PipelineInput = inputJson,
            Output = outputSpec,
            Model = Model,
        };

        if ((TerCmdRuntime.Config?.Ai.ShowPrompt ?? false) || Explain.IsPresent)
        {
            context?.Emit(new NoticeOp($"AI 提示词（{outputSpec.Description}）：{Truncate(Prompt, 400)}", "info"));
        }

        var onDelta = NoStream.IsPresent ? null : context?.AiDelta;
        var cancellationToken = context?.ExecutionCancellation ?? CancellationToken.None;

        try
        {
            var result = ai.InvokeAsync(request, onDelta, cancellationToken)
                .GetAwaiter()
                .GetResult();

            if (Explain.IsPresent && result.FinalPrompt is { Length: > 0 } prompt)
            {
                context?.Emit(new NoticeOp($"完整用户消息：{Truncate(prompt, 800)}", "info"));
            }

            EmitResult(result, outputSpec);
        }
        catch (OperationCanceledException)
        {
            WriteError(new ErrorRecord(new OperationCanceledException("AI 请求已取消。"), "AiCancelled",
                ErrorCategory.OperationStopped, null));
        }
        catch (Exception ex)
        {
            ThrowTerminatingError(new ErrorRecord(ex, "AiInvokeFailed", ErrorCategory.NotSpecified, Prompt));
        }
    }

    private void EmitResult(AiResult result, AiOutputSpec spec)
    {
        if (!result.IsStructured || result.Value is not JsonNode node)
        {
            WriteObject(result.Value as string ?? result.RawContent);
            return;
        }

        if (spec.Mode == AiOutputMode.ClrType && spec.ClrType is { } clrType)
        {
            try
            {
                var deserialized = JsonSerializer.Deserialize(node.ToJsonString(), clrType);
                if (deserialized is not null)
                {
                    WriteObject(deserialized);
                    return;
                }
            }
            catch
            {
                // fall back to a PSCustomObject below
            }
        }

        var value = JsonToPowerShell(node);
        if (value is object[] array)
        {
            WriteObject(array, enumerateCollection: true);
        }
        else
        {
            WriteObject(value);
        }
    }

    private string? SerializeInput(object? input)
    {
        switch (input)
        {
            case null:
                return null;
            case PSObject { BaseObject: var baseObject } when baseObject is string text:
                return text;
            case string text:
                return text;
        }

        try
        {
            var converted = SessionState.InvokeCommand.InvokeScript(
                "param($value) $value | ConvertTo-Json -Depth 6 -Compress", input);
            if (converted.FirstOrDefault()?.BaseObject is string json && !string.IsNullOrWhiteSpace(json))
            {
                return json.Length > 12_000 ? json[..12_000] + "…" : json;
            }
        }
        catch
        {
            // ignore and fall back to ToString
        }

        return input.ToString();
    }

    private static object? JsonToPowerShell(JsonNode? node) => node switch
    {
        null => null,
        JsonObject obj => JsonObjectToPSObject(obj),
        JsonArray array => array.Select(JsonToPowerShell).ToArray(),
        JsonValue value => JsonValueToClr(value),
        _ => node.ToString(),
    };

    private static PSObject JsonObjectToPSObject(JsonObject obj)
    {
        var result = new PSObject();
        foreach (var (key, value) in obj)
        {
            result.Properties.Add(new PSNoteProperty(key, JsonToPowerShell(value)));
        }

        result.TypeNames.Insert(0, "TerCmd.AiObject");
        return result;
    }

    private static object? JsonValueToClr(JsonValue value)
    {
        if (value.TryGetValue<bool>(out var boolean))
        {
            return boolean;
        }

        if (value.TryGetValue<long>(out var integer))
        {
            return integer;
        }

        if (value.TryGetValue<double>(out var number))
        {
            return number;
        }

        if (value.TryGetValue<string>(out var text))
        {
            return text;
        }

        return value.ToJsonString();
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
