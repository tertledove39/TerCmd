using System.Collections.ObjectModel;
using System.Globalization;
using System.Management.Automation;
using System.Management.Automation.Host;
using System.Security;
using TerCmd.Contracts.Render;

namespace TerCmd.Host.Pwsh;

/// <summary>Minimal PSHost implementation that forwards host output to the TerCmd terminal.</summary>
public sealed class TerCmdPSHost : PSHost
{
    private readonly Guid _instanceId = Guid.NewGuid();
    private readonly PSObject _privateData = new();

    public TerCmdPSHost(Action<RenderOp> emit)
    {
        TerminalUI = new TerCmdPSHostUserInterface(emit);
    }

    public TerCmdPSHostUserInterface TerminalUI { get; }

    public override string Name => "TerCmd";

    public override Version Version { get; } = new(0, 1, 0);

    public override Guid InstanceId => _instanceId;

    public override PSHostUserInterface UI => TerminalUI;

    public override CultureInfo CurrentCulture => CultureInfo.CurrentCulture;

    public override CultureInfo CurrentUICulture => CultureInfo.CurrentUICulture;

    public override PSObject PrivateData => _privateData;

    public override void EnterNestedPrompt()
    {
    }

    public override void ExitNestedPrompt()
    {
    }

    public override void NotifyBeginApplication()
    {
    }

    public override void NotifyEndApplication()
    {
    }

    public override void SetShouldExit(int exitCode) => ShouldExit = true;

    public bool ShouldExit { get; private set; }
}

public sealed class TerCmdPSHostUserInterface : PSHostUserInterface
{
    private readonly Action<RenderOp> _emit;
    private readonly TerCmdRawUserInterface _rawUI = new();

    public TerCmdPSHostUserInterface(Action<RenderOp> emit) => _emit = emit;

    public override PSHostRawUserInterface RawUI => _rawUI;

    public override bool SupportsVirtualTerminal => true;

    // Host UI writes are intentionally ignored: Write-Host / Write-Warning / Write-Verbose are
    // surfaced through the PS streams by the session, so writing here would duplicate output.
    public void SetSize(int cols, int rows) => _rawUI.Set(cols, rows);

    public override string ReadLine() => string.Empty;

    public override SecureString ReadLineAsSecureString() => new();

    public override void Write(string value)
    {
    }

    public override void Write(ConsoleColor foregroundColor, ConsoleColor backgroundColor, string value)
    {
    }

    public override void WriteLine()
    {
    }

    public override void WriteLine(string value)
    {
    }

    public override void WriteLine(ConsoleColor foregroundColor, ConsoleColor backgroundColor, string value)
    {
    }

    public override void WriteErrorLine(string value)
    {
    }

    public override void WriteDebugLine(string message)
    {
    }

    public override void WriteVerboseLine(string message)
    {
    }

    public override void WriteWarningLine(string message)
    {
    }

    public override void WriteProgress(long sourceId, ProgressRecord record)
    {
        // Progress is surfaced through a notice line when a command finishes; not yet rendered live.
    }

    public override Dictionary<string, PSObject> Prompt(string caption, string message, Collection<FieldDescription> descriptions)
        => new();

    public override PSCredential PromptForCredential(string caption, string message, string userName, string targetName)
        => new(userName, new System.Security.SecureString());

    public override PSCredential PromptForCredential(
        string caption,
        string message,
        string userName,
        string targetName,
        PSCredentialTypes allowedCredentialTypes,
        PSCredentialUIOptions options)
        => new(userName, new System.Security.SecureString());

    public override int PromptForChoice(string caption, string message, Collection<ChoiceDescription> choices, int defaultChoice)
        => defaultChoice;
}

public sealed class TerCmdRawUserInterface : PSHostRawUserInterface
{
    private ConsoleColor _foreground = ConsoleColor.Gray;
    private ConsoleColor _background = ConsoleColor.Black;
    private Coordinates _cursorPosition;
    private Size _size = new(120, 30);

    internal void Set(int cols, int rows) => _size = new Size(Math.Max(20, cols), Math.Max(5, rows));

    public override ConsoleColor BackgroundColor
    {
        get => _background;
        set => _background = value;
    }

    public override Size BufferSize
    {
        get => _size;
        set => _size = value;
    }

    public override ConsoleColor ForegroundColor
    {
        get => _foreground;
        set => _foreground = value;
    }

    public override Coordinates CursorPosition
    {
        get => _cursorPosition;
        set => _cursorPosition = value;
    }

    public override int CursorSize { get; set; } = 25;

    public override Size MaxPhysicalWindowSize => new(500, 200);

    public override Size MaxWindowSize => new(500, 200);

    public override Size WindowSize
    {
        get => _size;
        set => _size = value;
    }

    public override Coordinates WindowPosition { get; set; }

    public override string WindowTitle { get; set; } = "TerCmd";

    public override bool KeyAvailable => false;

    public override void FlushInputBuffer()
    {
    }

    public override BufferCell[,] GetBufferContents(Rectangle rectangle)
        => new BufferCell[Math.Max(0, rectangle.Right - rectangle.Left), Math.Max(0, rectangle.Bottom - rectangle.Top)];

    public override KeyInfo ReadKey(ReadKeyOptions options) => new();

    public override void ScrollBufferContents(Rectangle source, Coordinates destination, Rectangle clip, BufferCell fill)
    {
    }

    public override void SetBufferContents(Coordinates origin, BufferCell[,] contents)
    {
    }

    public override void SetBufferContents(Rectangle rectangle, BufferCell fill)
    {
    }
}
