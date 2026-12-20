namespace TerCmd.Contracts.Config;

/// <summary>Persisted in %APPDATA%\TerCmd\config.json. Shared by shell and host.</summary>
public sealed class TerCmdConfig
{
    public ShellConfig Shell { get; set; } = new();
    public AiConfig Ai { get; set; } = new();
    public PwshConfig Pwsh { get; set; } = new();
}

public sealed class ShellConfig
{
    /// <summary>1.0 = fully opaque, 0.0 = invisible.</summary>
    public double Opacity { get; set; } = 0.93;

    /// <summary>Try the Win11 acrylic backdrop; silently degrades to plain translucency.</summary>
    public bool Acrylic { get; set; } = true;

    public string FontFamily { get; set; } = "Cascadia Mono";

    public double FontSize { get; set; } = 14;

    public double LineHeight { get; set; } = 1.25;

    /// <summary>double-tilde | double-ctrl | alt-space</summary>
    public string HotkeyMode { get; set; } = "double-tilde";

    public bool HideOnFocusLost { get; set; } = false;

    public bool StartWithWindows { get; set; } = false;

    public int HistoryLimit { get; set; } = 2000;

    public string AccentColor { get; set; } = "#4CC2FF";

    /// <summary>Exclude the overlay from screen capture tools (WDA_EXCLUDEFROMCAPTURE).</summary>
    public bool ExcludeFromCapture { get; set; } = false;
}

public sealed class AiConfig
{
    /// <summary>mock | openai-compatible</summary>
    public string Provider { get; set; } = "mock";

    public string BaseUrl { get; set; } = "https://api.deepseek.com/v1";

    public string Model { get; set; } = "deepseek-chat";

    /// <summary>Name of the environment variable that holds the API key.</summary>
    public string ApiKeyEnv { get; set; } = "TERCMD_AI_API_KEY";

    /// <summary>Inline key (discouraged; prefer ApiKeyEnv).</summary>
    public string? ApiKey { get; set; }

    public double Temperature { get; set; } = 0.2;

    public int TimeoutSeconds { get; set; } = 120;

    public int MaxRepairAttempts { get; set; } = 2;

    public bool Stream { get; set; } = true;

    /// <summary>Show the final prompt in the terminal for debugging.</summary>
    public bool ShowPrompt { get; set; } = false;
}

public sealed class PwshConfig
{
    /// <summary>Execute the user's PowerShell profile at session start.</summary>
    public bool LoadProfile { get; set; } = false;

    /// <summary>Extra directories prepended to PSModulePath (supports %VAR% expansion).</summary>
    public string[] ExtraModulePaths { get; set; } = [];

    /// <summary>Maximum number of objects rendered in one table block.</summary>
    public int MaxTableRows { get; set; } = 500;
}
