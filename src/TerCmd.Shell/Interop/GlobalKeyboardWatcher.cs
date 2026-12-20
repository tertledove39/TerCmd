using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TerCmd.Shell.Interop;

/// <summary>
/// Global keyboard watcher built on Raw Input with RIDEV_INPUTSINK: receives key events even while
/// the overlay window is hidden or another application is focused. Falls back to polling if the
/// registration fails.
/// </summary>
public sealed class GlobalKeyboardWatcher : IDisposable
{
    private const int WM_INPUT = 0x00FF;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const ushort UsagePageGenericDesktop = 0x01;
    private const ushort UsageKeyboard = 0x06;

    /// <summary>Maximum interval between the two taps of the double-tap gesture.</summary>
    public const int DoubleTapWindowMs = 700;

    private readonly Window _window;
    private readonly string _mode;
    private readonly Func<bool> _isOwnWindowActive;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private HwndSource? _source;
    private double _lastTapMs = double.MinValue;
    private volatile bool _disposed;

    public GlobalKeyboardWatcher(Window window, string mode, Func<bool> isOwnWindowActive)
    {
        _window = window;
        _mode = string.IsNullOrWhiteSpace(mode) ? "double-tilde" : mode.Trim().ToLowerInvariant();
        _isOwnWindowActive = isOwnWindowActive;
    }

    public event Action? Triggered;

    /// <summary>Creates the window handle if needed and registers for background raw keyboard input.</summary>
    public bool Start()
    {
        var handle = new WindowInteropHelper(_window).EnsureHandle();
        var devices = new[]
        {
            new RawInputDevice
            {
                UsagePage = UsagePageGenericDesktop,
                Usage = UsageKeyboard,
                Flags = RIDEV_INPUTSINK,
                Target = handle,
            },
        };

        if (!RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
        {
            var error = Marshal.GetLastWin32Error();
            ShellLog.Write($"raw input registration failed (win32={error})");
            return false;
        }

        _source = HwndSource.FromHwnd(handle);
        if (_source is null)
        {
            ShellLog.Write("raw input: HwndSource unavailable");
            return false;
        }

        _source.AddHook(WndProc);
        ShellLog.Write($"raw input keyboard watcher started (mode={_mode})");
        return true;
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WM_INPUT && !_disposed)
        {
            try
            {
                ReadRawInput(lParam);
            }
            catch (Exception ex)
            {
                ShellLog.Write("raw input error: " + ex.Message);
            }
        }

        return IntPtr.Zero;
    }

    private void ReadRawInput(IntPtr rawInput)
    {
        var headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        uint size = 0;
        GetRawInputData(rawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (size == 0)
        {
            return;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            var sizeBefore = size;
            var written = GetRawInputData(rawInput, RID_INPUT, buffer, ref size, headerSize);
            if (written != sizeBefore)
            {
                ShellLog.Write($"raw input read mismatch: written={written} expected={sizeBefore} size={size}");
                return;
            }

            var header = Marshal.PtrToStructure<RawInputHeader>(buffer);
            if (header.Type != RIM_TYPEKEYBOARD)
            {
                return;
            }

            var keyboard = Marshal.PtrToStructure<RawKeyboard>(buffer + (int)headerSize);
            if (keyboard.VirtualKey == 0xFF || keyboard.VirtualKey == 0x00)
            {
                return; // fake key used to wake the system
            }

            var isDown = keyboard.Message is WM_KEYDOWN or WM_SYSKEYDOWN;
            if (isDown)
            {
                HandleKeyDown(keyboard.VirtualKey);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void HandleKeyDown(ushort virtualKey)
    {
        if (_isOwnWindowActive())
        {
            return;
        }

        if (_mode == "alt-space")
        {
            var altDown = (GetAsyncKeyState(0x12) & 0x8000) != 0;
            if (altDown && virtualKey == 0x20)
            {
                ShellLog.Write("hotkey: alt-space");
                Triggered?.Invoke();
            }

            return;
        }

        var target = _mode == "double-ctrl" ? 0x11 : 0xC0;
        if (virtualKey != target)
        {
            return;
        }

        var now = _clock.Elapsed.TotalMilliseconds;
        if (now - _lastTapMs <= DoubleTapWindowMs)
        {
            _lastTapMs = double.MinValue;
            ShellLog.Write("hotkey: double tap detected");
            Triggered?.Invoke();
        }
        else
        {
            _lastTapMs = now;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        try
        {
            _source?.RemoveHook(WndProc);
            var devices = new[]
            {
                new RawInputDevice
                {
                    UsagePage = UsagePageGenericDesktop,
                    Usage = UsageKeyboard,
                    Flags = 0x00000001, // RIDEV_REMOVE
                    Target = IntPtr.Zero,
                },
            };
            RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RawInputDevice>());
        }
        catch
        {
            // ignore
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public IntPtr Device;
        public IntPtr WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawKeyboard
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VirtualKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);
}
