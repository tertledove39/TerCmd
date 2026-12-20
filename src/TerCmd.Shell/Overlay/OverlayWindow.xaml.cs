using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using TerCmd.Contracts.Config;
using TerCmd.Contracts.Render;
using TerCmd.Shell.Interop;
using TerCmd.Shell.Terminal;

namespace TerCmd.Shell.Overlay;

/// <summary>
/// Full-screen translucent overlay hosting one terminal per task (tab). The window is never closed
/// and never really hidden: in the background state it stays shown but is transparent,
/// click-through and non-activating so global input monitoring keeps working.
/// </summary>
public partial class OverlayWindow : Window
{
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int HotkeyId = 0x7E01;

    private readonly TerCmdConfig _config;
    private HwndSource? _windowSource;
    private TerminalControl? _terminal;
    private string _fallbackHotkey = string.Empty;
    private IntPtr _previousForeground;
    private bool _allowClose;
    private volatile bool _inBackground;

    public OverlayWindow(TerCmdConfig config)
    {
        _config = config;
        InitializeComponent();

        Opacity = 0;
        ShowActivated = false;
        PositionOnPrimaryScreen();
        SourceInitialized += OnSourceInitialized;
        Deactivated += OnDeactivated;
        Closing += OnClosing;
    }

    public event Action? HotkeyPressed;

    /// <summary>Human readable text of the registered fallback hotkey (empty when unavailable).</summary>
    public string FallbackHotkeyText => _fallbackHotkey;

    public TerminalControl? Terminal => _terminal;

    public bool IsForegroundState => !_inBackground;

    public bool IsOverlayVisible => IsVisible;

    public TerminalControl CreateTerminal() => new(_config.Shell.FontFamily, _config.Shell.FontSize);

    /// <summary>Swaps the visible terminal (task tab).</summary>
    public void AttachTerminal(TerminalControl terminal)
    {
        if (ReferenceEquals(_terminal, terminal))
        {
            return;
        }

        if (_terminal is not null)
        {
            Root.Children.Remove(_terminal);
        }

        _terminal = terminal;
        Root.Children.Add(terminal);
        if (IsVisible)
        {
            terminal.FocusInput();
        }
    }

    public void WriteOp(RenderOp operation) => _terminal?.WriteOp(operation);

    public void SetRunning(bool running) => _terminal?.SetRunning(running);

    public void SetAiStatus(string? status) => _terminal?.SetAiStatus(status);

    public void SetCwd(string cwd) => _terminal?.SetCwd(cwd);

    public void FocusInput() => _terminal?.FocusInput();

    /// <summary>Allows the window to really close (only used when the app is exiting).</summary>
    public void AllowClose() => _allowClose = true;

    /// <summary>
    /// Puts the shell into its resident background state: visible from the OS point of view but
    /// fully transparent, click-through and unable to take focus.
    /// </summary>
    public void EnterBackground()
    {
        _inBackground = true;

        if (!IsVisible)
        {
            Show();
        }

        Opacity = 0;
        IsHitTestVisible = false;
        SetAcrylic(enabled: false);
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            var style = NativeMethods.GetWindowLong(handle, NativeMethods.GWL_EXSTYLE);
            style |= WS_EX_TRANSPARENT | WS_EX_NOACTIVATE;
            NativeMethods.SetWindowLong(handle, NativeMethods.GWL_EXSTYLE, style);
        }

        ShellLog.Write("overlay entered background (resident)");
    }

    /// <summary>Shows the overlay instantly and takes keyboard focus.</summary>
    public void ShowOverlay()
    {
        _previousForeground = NativeMethods.GetForegroundWindow();
        _inBackground = false;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            var style = NativeMethods.GetWindowLong(handle, NativeMethods.GWL_EXSTYLE);
            style &= ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
            NativeMethods.SetWindowLong(handle, NativeMethods.GWL_EXSTYLE, style);
        }

        IsHitTestVisible = true;
        Opacity = 1;
        SetAcrylic(_config.Shell.Acrylic);
        if (!IsVisible)
        {
            Show();
        }

        Topmost = false;
        Topmost = true;
        ForceForeground();
        Activate();
        _terminal?.FocusInput();
        ShellLog.Write("overlay shown");
    }

    public void HideOverlay()
    {
        if (_inBackground)
        {
            return;
        }

        EnterBackground();
        var restore = _previousForeground;
        _previousForeground = IntPtr.Zero;
        var ownHandle = new WindowInteropHelper(this).Handle;
        if (restore != IntPtr.Zero && restore != ownHandle)
        {
            NativeMethods.SetForegroundWindow(restore);
        }

        ShellLog.Write("overlay hidden (background)");
    }

    private void ForceForeground()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == handle)
        {
            return;
        }

        var foregroundThread = foreground == IntPtr.Zero ? 0 : NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var currentThread = NativeMethods.GetCurrentThreadId();
        var attached = false;
        if (foregroundThread != 0 && foregroundThread != currentThread)
        {
            attached = NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
        }

        try
        {
            NativeMethods.ShowWindow(handle, NativeMethods.SW_SHOW);
            NativeMethods.BringWindowToTop(handle);
            NativeMethods.SetForegroundWindow(handle);
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    private void RegisterFallbackHotkey(IntPtr handle)
    {
        (uint Modifiers, uint Key, string Text)[] candidates =
        [
            (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x20, "Ctrl+Alt+Space"),
            (NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, 0x20, "Ctrl+Shift+Space"),
            (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x54, "Ctrl+Alt+T"),
            (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0x51, "Ctrl+Alt+Q"),
            (NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, 0xC0, "Ctrl+Alt+`"),
        ];

        foreach (var (modifiers, key, text) in candidates)
        {
            if (NativeMethods.RegisterHotKey(handle, HotkeyId, modifiers | NativeMethods.MOD_NOREPEAT, key))
            {
                _fallbackHotkey = text;
                ShellLog.Write($"fallback hotkey registered: {text}");
                return;
            }
        }

        ShellLog.Write($"fallback hotkey registration failed (win32={Marshal.GetLastWin32Error()})");
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            EnterBackground();
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(handle, HotkeyId);
        }

        _windowSource?.RemoveHook(HotkeyWndProc);
    }

    private IntPtr HotkeyWndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            ShellLog.Write($"hotkey: {_fallbackHotkey}");
            HotkeyPressed?.Invoke();
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void PositionOnPrimaryScreen()
    {
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (_config.Shell.HideOnFocusLost && IsVisible && !_inBackground)
        {
            HideOverlay();
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var extendedStyle = NativeMethods.GetWindowLong(handle, NativeMethods.GWL_EXSTYLE);
        extendedStyle = (extendedStyle | NativeMethods.WS_EX_TOOLWINDOW) & ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLong(handle, NativeMethods.GWL_EXSTYLE, extendedStyle);

        _windowSource = HwndSource.FromHwnd(handle);
        _windowSource?.AddHook(HotkeyWndProc);
        RegisterFallbackHotkey(handle);

        if (_config.Shell.ExcludeFromCapture)
        {
            NativeMethods.SetWindowDisplayAffinity(handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        }

        if (_config.Shell.Acrylic && TrySetAcrylic(handle, enabled: true))
        {
            Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x0A, 0x0E, 0x14));
            ShellLog.Write("acrylic backdrop enabled");
        }
        else
        {
            ShellLog.Write("acrylic backdrop unavailable, using plain translucency");
        }
    }

    private void SetAcrylic(bool enabled)
    {
        if (!_config.Shell.Acrylic)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            TrySetAcrylic(handle, enabled);
        }
    }

    private static bool TrySetAcrylic(IntPtr handle, bool enabled)
    {
        try
        {
            var accent = new NativeMethods.AccentPolicy
            {
                AccentState = enabled
                    ? NativeMethods.ACCENT_ENABLE_ACRYLICBLURBEHIND
                    : NativeMethods.ACCENT_DISABLED,
                AccentFlags = 0,
                GradientColor = unchecked((int)0x99000000),
                AnimationId = 0,
            };

            var size = Marshal.SizeOf<NativeMethods.AccentPolicy>();
            var pointer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, pointer, false);
                var data = new NativeMethods.WindowCompositionAttributeData
                {
                    Attribute = NativeMethods.WCA_ACCENT_POLICY,
                    Data = pointer,
                    SizeOfData = size,
                };
                return NativeMethods.SetWindowCompositionAttribute(handle, ref data) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }
        catch
        {
            return false;
        }
    }
}
