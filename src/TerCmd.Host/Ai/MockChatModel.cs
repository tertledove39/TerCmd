using System.Text.Json.Nodes;
using TerCmd.Host.Ai;

namespace TerCmd.Host.Ai;

/// <summary>
/// Offline deterministic model used when no provider/API key is configured.
/// Generates schema-conforming sample data so the whole pipeline can be tested without network.
/// </summary>
public sealed class MockChatModel : IChatModel
{
    public string Name => "mock";

    public async Task<ChatResult> CompleteAsync(ChatRequest request, CancellationToken ct)
    {
        var schema = request.JsonSchema is { Length: > 0 } json ? JsonNode.Parse(json) as JsonObject : null;
        string content;
        if (schema is not null)
        {
            content = SampleFor(schema, 0)?.ToJsonString() ?? "{}";
        }
        else
        {
            var lastUser = request.Messages.LastOrDefault(m => m.Role == "user")?.Content ?? "";
            var trimmed = lastUser.Length > 120 ? lastUser[..120] + "…" : lastUser;
            content = $"[mock 模型] 收到提示：{trimmed}\n（配置 ai.provider=openai-compatible 并设置 API Key 后可获得真实结果）";
        }

        if (request.OnDelta is { } onDelta)
        {
            const int chunk = 12;
            for (var i = 0; i < content.Length; i += chunk)
            {
                ct.ThrowIfCancellationRequested();
                onDelta(content.Substring(i, Math.Min(chunk, content.Length - i)));
                await Task.Delay(4, ct).ConfigureAwait(false);
            }
        }

        return new ChatResult(content, schema is not null, null, null);
    }

    private static JsonNode? SampleFor(JsonNode? schema, int depth)
    {
        if (depth > 6 || schema is not JsonObject obj)
        {
            return JsonValue.Create("示例");
        }

        if (obj["enum"] is JsonArray enumValues && enumValues.Count > 0)
        {
            return enumValues[0]?.DeepClone();
        }

        var type = (obj["type"] as JsonValue)?.GetValue<string>() ?? "string";
        switch (type)
        {
            case "object":
            {
                var result = new JsonObject();
                if (obj["properties"] is JsonObject properties)
                {
                    foreach (var (key, child) in properties)
                    {
                        result[key] = SampleFor(child, depth + 1);
                    }
                }

                return result;
            }

            case "array":
                return new JsonArray(SampleFor(obj["items"], depth + 1));

            case "integer":
                return JsonValue.Create(42);

            case "number":
                return JsonValue.Create(3.14);

            case "boolean":
                return JsonValue.Create(true);

            case "null":
                return null;

            default:
                return JsonValue.Create("示例文本");
        }
    }
}
