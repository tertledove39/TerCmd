using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TerCmd.Contracts.Config;

namespace TerCmd.Host.Ai;

/// <summary>Orchestrates prompt building, structured output, validation and repair retries.</summary>
public sealed class AiService
{
    private readonly AiConfig _config;
    private readonly IChatModel _model;

    public AiService(AiConfig config, IChatModel? model = null)
    {
        _config = config;
        _model = model ?? CreateModel(config);
    }

    public string ProviderName => _model.Name;

    public static IChatModel CreateModel(AiConfig config) => config.Provider.ToLowerInvariant() switch
    {
        "mock" => new MockChatModel(),
        _ => new OpenAiCompatibleChatModel(config),
    };

    public async Task<AiResult> InvokeAsync(AiRequest request, Action<string>? onDelta, CancellationToken ct)
    {
        var spec = request.Output;
        var system = BuildSystemPrompt(request, spec);
        var user = BuildUserMessage(request);
        var messages = new List<ChatMessage>
        {
            new("system", system),
            new("user", user),
        };

        var schemaJson = spec.WantsStructured ? spec.SchemaJson : null;
        var attempts = Math.Max(1, _config.MaxRepairAttempts + 1);
        var lastError = "未知错误";

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var chat = new ChatRequest
            {
                Messages = messages,
                Model = request.Model,
                Temperature = _config.Temperature,
                JsonSchema = schemaJson,
                SchemaName = "tercmd_result",
                PreferStructuredOutput = true,
                OnDelta = attempt == 1 ? onDelta : null,
            };

            var response = await _model.CompleteAsync(chat, ct).ConfigureAwait(false);

            if (!spec.WantsStructured)
            {
                return new AiResult(NormalizeText(response.Content), response.Content, false, attempt, user);
            }

            var content = StripCodeFence(response.Content);
            if (TryParse(content, out var node, out var parseError))
            {
                var validationErrors = SchemaValidator.Validate(node, spec.Schema);
                if (validationErrors.Count == 0)
                {
                    return new AiResult(node, content, true, attempt, user);
                }

                lastError = string.Join("；", validationErrors.Take(5));
            }
            else
            {
                lastError = parseError ?? "解析失败";
            }

            messages.Add(new ChatMessage("assistant", content));
            messages.Add(new ChatMessage("user",
                $"你上一次的输出不符合要求：{lastError}。请严格按照给定的 JSON Schema 重新输出，只输出 JSON，不要代码块，不要解释。"));

            onDelta?.Invoke("\n（输出不合规，正在重试…）\n");
        }

        throw new InvalidOperationException($"AI 输出在 {attempts} 次尝试后仍不符合要求的 {spec.Description} 结构：{lastError}");
    }

    private static string BuildSystemPrompt(AiRequest request, AiOutputSpec spec)
    {
        var builder = new StringBuilder();
        builder.AppendLine("你是 TerCmd 的命令行 AI 助手，输出将直接进入命令行管道。");
        builder.AppendLine("始终使用简体中文回答，保持简洁、准确、可执行。");
        if (spec.WantsStructured)
        {
            builder.AppendLine("只输出一个符合所给 JSON Schema 的 JSON 值；不要输出 Markdown 代码块、解释或前后缀文本。");
        }

        if (!string.IsNullOrWhiteSpace(request.System))
        {
            builder.AppendLine();
            builder.AppendLine(request.System);
        }

        return builder.ToString();
    }

    private static string BuildUserMessage(AiRequest request)
    {
        var builder = new StringBuilder();
        builder.AppendLine(request.Prompt.Trim());
        if (request.PipelineInput is { } input)
        {
            var text = input as string ?? JsonSerializer.Serialize(input);
            builder.AppendLine();
            builder.AppendLine("输入数据（JSON，供你分析）：");
            builder.AppendLine(text.Length > 12_000 ? text[..12_000] + "…（已截断）" : text);
        }

        return builder.ToString();
    }

    private static bool TryParse(string content, out JsonNode? node, out string? error)
    {
        try
        {
            node = JsonNode.Parse(content);
            error = null;
            return node is not null;
        }
        catch (JsonException ex)
        {
            node = null;
            error = $"不是合法 JSON：{ex.Message}";
            return false;
        }
    }

    internal static string StripCodeFence(string content)
    {
        var trimmed = content.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var firstNewline = trimmed.IndexOf('\n');
        if (firstNewline < 0)
        {
            return trimmed;
        }

        var body = trimmed[(firstNewline + 1)..];
        var fence = body.LastIndexOf("```", StringComparison.Ordinal);
        return (fence >= 0 ? body[..fence] : body).Trim();
    }

    private static string NormalizeText(string content) => content.Trim();
}
