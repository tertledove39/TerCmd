using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using TerCmd.Contracts.Config;

namespace TerCmd.Host.Ai;

/// <summary>
/// Chat model speaking the OpenAI /chat/completions wire format.
/// Works with OpenAI, DeepSeek, Moonshot, Ollama (/v1) and any compatible gateway.
/// </summary>
public sealed class OpenAiCompatibleChatModel : IChatModel, IDisposable
{
    private readonly AiConfig _config;
    private readonly HttpClient _http;
    private readonly string? _apiKey;

    public OpenAiCompatibleChatModel(AiConfig config, HttpMessageHandler? handler = null)
    {
        _config = config;
        _apiKey = string.IsNullOrWhiteSpace(config.ApiKey)
            ? Environment.GetEnvironmentVariable(config.ApiKeyEnv)
            : config.ApiKey;
        _http = handler is null
            ? new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(10, config.TimeoutSeconds)) }
            : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Max(10, config.TimeoutSeconds)) };
    }

    public string Name => "openai-compatible";

    public async Task<ChatResult> CompleteAsync(ChatRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_apiKey) && !IsLocalEndpoint())
        {
            throw new InvalidOperationException(
                $"未配置 AI API Key。请设置环境变量 {_config.ApiKeyEnv}，或在 {ConfigFile.FilePath} 的 ai.apiKey 中填写。");
        }

        var useStructured = request.JsonSchema is not null && request.PreferStructuredOutput;
        var response = await SendAsync(BuildBody(request, useStructured), ct).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity && useStructured)
        {
            // Provider without json_schema support: degrade to json_object + schema in prompt.
            response.Dispose();
            response = await SendAsync(BuildBody(request, structured: false), ct).ConfigureAwait(false);
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            response.Dispose();
            throw new InvalidOperationException(
                $"AI 请求失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}。{Truncate(body, 800)}");
        }

        if (request.OnDelta is null)
        {
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            response.Dispose();
            return ParseCompletion(json);
        }

        using (response)
        {
            return await ParseStreamAsync(response, request.OnDelta, ct).ConfigureAwait(false);
        }
    }

    private bool IsLocalEndpoint() =>
        Uri.TryCreate(_config.BaseUrl, UriKind.Absolute, out var uri) &&
        (uri.Host is "localhost" or "127.0.0.1" or "::1");

    private async Task<HttpResponseMessage> SendAsync(JsonObject body, CancellationToken ct)
    {
        var url = _config.BaseUrl.TrimEnd('/') + "/chat/completions";
        using var message = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(_apiKey))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        }

        return await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
    }

    private JsonObject BuildBody(ChatRequest request, bool structured)
    {
        var messages = new JsonArray();
        foreach (var m in request.Messages)
        {
            messages.Add(new JsonObject { ["role"] = m.Role, ["content"] = m.Content });
        }

        var body = new JsonObject
        {
            ["model"] = request.Model ?? _config.Model,
            ["temperature"] = request.Temperature,
            ["messages"] = messages,
            ["stream"] = request.OnDelta is not null,
        };

        if (request.JsonSchema is not null)
        {
            if (structured)
            {
                JsonNode? schemaNode;
                try
                {
                    schemaNode = JsonNode.Parse(request.JsonSchema);
                }
                catch
                {
                    schemaNode = new JsonObject();
                }

                body["response_format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JsonObject
                    {
                        ["name"] = request.SchemaName,
                        ["strict"] = true,
                        ["schema"] = schemaNode,
                    },
                };
            }
            else
            {
                body["response_format"] = new JsonObject { ["type"] = "json_object" };
            }
        }

        return body;
    }

    private static ChatResult ParseCompletion(string json)
    {
        var node = JsonNode.Parse(json) as JsonObject
                   ?? throw new InvalidOperationException("AI 返回了无法解析的响应。");
        var content = node["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? string.Empty;
        var usage = node["usage"];
        return new ChatResult(
            content,
            Structured: false,
            usage?["prompt_tokens"]?.GetValue<int>(),
            usage?["completion_tokens"]?.GetValue<int>());
    }

    private static async Task<ChatResult> ParseStreamAsync(
        HttpResponseMessage response,
        Action<string> onDelta,
        CancellationToken ct)
    {
        var builder = new StringBuilder();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var payload = line[5..].Trim();
            if (payload.Length == 0)
            {
                continue;
            }

            if (payload == "[DONE]")
            {
                break;
            }

            JsonObject? chunk;
            try
            {
                chunk = JsonNode.Parse(payload) as JsonObject;
            }
            catch
            {
                continue;
            }

            var delta = chunk?["choices"]?[0]?["delta"]?["content"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(delta))
            {
                builder.Append(delta);
                onDelta(delta);
            }
        }

        return new ChatResult(builder.ToString(), false, null, null);
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + "…";

    public void Dispose() => _http.Dispose();
}
