using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TerCmd.Contracts.Protocol;

/// <summary>IPC method names shared by Shell (client) and Host (server).</summary>
public static class RpcMethods
{
    // requests: client -> host
    public const string Hello = "host.hello";
    public const string SessionExecute = "session.execute";
    public const string SessionCancel = "session.cancel";
    public const string SessionComplete = "session.complete";
    public const string UiResize = "ui.resize";
    public const string SessionReset = "session.reset";

    // notifications: host -> client
    public const string ExecRender = "exec.render";
    public const string ExecState = "exec.state";
    public const string ExecPrompt = "exec.prompt";
    public const string AiDelta = "ai.delta";
    public const string HostError = "host.error";
    public const string HostLog = "host.log";
}

public sealed class RpcEnvelope
{
    public string JsonRpc { get; set; } = "2.0";
    public long? Id { get; set; }
    public string? Method { get; set; }
    public JsonElement? Params { get; set; }
    public JsonElement? Result { get; set; }
    public RpcError? Error { get; set; }

    [JsonIgnore]
    public bool IsNotification => Id is null && Method is not null;

    [JsonIgnore]
    public bool IsRequest => Id is not null && Method is not null;

    [JsonIgnore]
    public bool IsResponse => Id is not null && Method is null;
}

public sealed record RpcError(int Code, string Message);

public static class RpcJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Deserialize<T>(JsonElement element) => element.Deserialize<T>(Options);

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

    public static JsonElement ToElement(object value) => JsonSerializer.SerializeToElement(value, Options);

    public static RpcEnvelope Request(long id, string method, object? parameters) => new()
    {
        Id = id,
        Method = method,
        Params = parameters is null ? null : ToElement(parameters),
    };

    public static RpcEnvelope Success(long id, object? result) => new()
    {
        Id = id,
        Result = result is null ? null : ToElement(result),
    };

    public static RpcEnvelope Failure(long id, int code, string message) => new()
    {
        Id = id,
        Error = new RpcError(code, message),
    };

    public static RpcEnvelope Notification(string method, object? parameters) => new()
    {
        Method = method,
        Params = parameters is null ? null : ToElement(parameters),
    };
}
