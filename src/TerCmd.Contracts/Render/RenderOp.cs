using System.Text.Json.Serialization;

namespace TerCmd.Contracts.Render;

/// <summary>
/// A render instruction produced by the backend and consumed by the shell terminal.
/// Polymorphic wire format: {"kind":"text", ...}.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(TextOp), "text")]
[JsonDerivedType(typeof(TableOp), "table")]
[JsonDerivedType(typeof(ClearOp), "clear")]
[JsonDerivedType(typeof(NoticeOp), "notice")]
public abstract record RenderOp;

/// <summary>Raw text, may contain ANSI SGR color sequences. Emitted into the character grid.</summary>
public sealed record TextOp(string Text) : RenderOp;

/// <summary>Structured tabular data; the shell formats it to fit the current terminal width.</summary>
public sealed record TableOp(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    string? Title = null) : RenderOp;

/// <summary>Clear the screen and scrollback.</summary>
public sealed record ClearOp() : RenderOp;

/// <summary>A short status line rendered with theme colors (level: info, success, warn, error).</summary>
public sealed record NoticeOp(string Text, string Level = "info") : RenderOp;
