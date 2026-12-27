using System.Collections.Concurrent;
using TerCmd.Contracts.Config;
using TerCmd.Contracts.Render;

namespace TerCmd.Host;

/// <summary>Per-session services visible to cmdlets running inside that session's runspace.</summary>
public sealed class TerCmdSessionContext
{
    public required string SessionId { get; init; }

    public required Action<RenderOp> Emit { get; init; }

    public required Action<string> AiDelta { get; init; }

    public Action? FlushPending { get; set; }

    public CancellationToken ExecutionCancellation { get; set; }
}

/// <summary>
/// Registry of live sessions. Cmdlets resolve their own session through the
/// <c>$__tercmd_sessionId</c> session variable, so multiple tabs (tasks) can run concurrently.
/// </summary>
public static class TerCmdRuntime
{
    public const string SessionVariableName = "__tercmd_sessionId";

    private static readonly ConcurrentDictionary<string, TerCmdSessionContext> Contexts = new(StringComparer.Ordinal);

    /// <summary>Host-wide AI service shared by all sessions.</summary>
    public static Ai.AiService? Ai { get; set; }

    /// <summary>Host-wide configuration.</summary>
    public static TerCmdConfig? Config { get; set; }

    public static void Register(TerCmdSessionContext context) => Contexts[context.SessionId] = context;

    public static void Unregister(string sessionId) => Contexts.TryRemove(sessionId, out _);

    public static TerCmdSessionContext? Get(string? sessionId)
    {
        if (sessionId is not null && Contexts.TryGetValue(sessionId, out var context))
        {
            return context;
        }

        // Headless / single-session fallback.
        return Contexts.Count == 1 ? Contexts.Values.First() : null;
    }

    public static void Clear() => Contexts.Clear();
}
