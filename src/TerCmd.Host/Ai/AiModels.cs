using System.Text.Json.Nodes;
using TerCmd.Contracts.Config;

namespace TerCmd.Host.Ai;

public enum AiOutputMode
{
    /// <summary>Plain text answer.</summary>
    Text,

    /// <summary>JSON value (object/array/scalar) returned as PSObject(s).</summary>
    Json,

    /// <summary>JSON value deserialized into a CLR type.</summary>
    ClrType,
}

/// <summary>Describes what shape of object the caller expects from the model.</summary>
public sealed class AiOutputSpec
{
    public AiOutputMode Mode { get; init; } = AiOutputMode.Text;

    /// <summary>JSON schema (object schema) the answer must satisfy. Null for free text.</summary>
    public JsonObject? Schema { get; init; }

    /// <summary>CLR type to materialize when Mode == ClrType.</summary>
    public Type? ClrType { get; init; }

    /// <summary>Friendly description used in diagnostics.</summary>
    public string Description { get; init; } = "text";

    public bool WantsStructured => Schema is not null;

    public static AiOutputSpec Text() => new();

    public static AiOutputSpec Json(JsonObject? schema = null, string description = "json")
        => new() { Mode = AiOutputMode.Json, Schema = schema, Description = description };

    public string SchemaJson => Schema?.ToJsonString() ?? "{}";
}

public sealed record ChatMessage(string Role, string Content);

public sealed class ChatRequest
{
    public required IReadOnlyList<ChatMessage> Messages { get; init; }
    public string? Model { get; init; }
    public double Temperature { get; init; } = 0.2;
    public string? JsonSchema { get; init; }
    public string SchemaName { get; init; } = "tercmd_result";
    public bool PreferStructuredOutput { get; init; } = true;

    /// <summary>Invoked for each streamed content fragment (may be null to disable streaming).</summary>
    public Action<string>? OnDelta { get; init; }
}

public sealed record ChatResult(string Content, bool Structured, int? PromptTokens, int? CompletionTokens);

public interface IChatModel
{
    string Name { get; }

    Task<ChatResult> CompleteAsync(ChatRequest request, CancellationToken ct);
}

public sealed record AiRequest
{
    public required string Prompt { get; init; }
    public string? System { get; init; }
    public object? PipelineInput { get; init; }
    public AiOutputSpec Output { get; init; } = AiOutputSpec.Text();
    public string? Model { get; init; }
}

public sealed record AiResult(
    object? Value,
    string RawContent,
    bool IsStructured,
    int Attempts,
    string? FinalPrompt);
