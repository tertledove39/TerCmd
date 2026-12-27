namespace TerCmd.Contracts.Protocol;

public sealed record HelloParams(string SessionId, int Cols, int Rows);

public sealed record HelloResult(string HostVersion, string PsVersion, string Cwd, string UserName);

public sealed record ExecuteParams(string SessionId, string Script);

public sealed record ExecuteResult(bool Success, double DurationMs, int ObjectCount, int? ExitCode);

public sealed record CancelParams(string SessionId);

/// <summary>Tab-completion request: the current input line and caret (character) position.</summary>
public sealed record CompleteParams(string SessionId, string Input, int CursorPosition);

/// <summary>Tab-completion result: candidate texts and the token range they replace.</summary>
public sealed record CompleteResult(string[] Completions, int ReplacementStart, int ReplacementLength);

public sealed record ResizeParams(string SessionId, int Cols, int Rows);

public sealed record SessionResetParams(string SessionId);

/// <summary>Render instruction tagged with the session (task) it belongs to.</summary>
public sealed record RenderParams(string SessionId, TerCmd.Contracts.Render.RenderOp Op);

public sealed record AiDeltaParams(string SessionId, string Text);

public sealed record StateParams(string SessionId, bool Running);

public sealed record PromptParams(string SessionId, string Cwd, bool Success, int? ExitCode, double DurationMs);

public sealed record ErrorParams(string Message, string? Detail = null);
