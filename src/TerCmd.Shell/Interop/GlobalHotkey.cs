using System.Diagnostics;

namespace TerCmd.Shell.Interop;

/// <summary>
/// Global double-tap detector for the overlay hotkey.
///
/// Implementation note: a WH_KEYBOARD_LL hook was the first approach, but the callback was not
/// delivered reliably in this environment (and cross-process low-level hooks are fragile across
/// desktops / integrity levels). A 12ms GetAsyncKeyState poll is tiny in CPU cost, needs no
/// privileges, works from any foreground app and reacts to both physical and injected input.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    private readonly string _mode;
    private readonly Func<bool> _isOwnWindowActive;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Thread? _thread;
    private double _lastTapMs = double.MinValue;
    private volatile bool _disposed;

    public GlobalHotkey(string mode, Func<bool> isOwnWindowActive)
    {
        _mode = string.IsNullOrWhiteSpace(mode) ? "double-tilde" : mode.Trim().ToLowerInvariant();
        _isOwnWindowActive = isOwnWindowActive;
    }

    public event Action? Triggered;

    public void Start()
    {
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "TerCmd.Hotkey",
        };
        _thread.Start();
    }

    private void Loop()
    {
        ShellLog.Write($"hotkey polling started (mode={_mode})");
        var wasDown = false;
        while (!_disposed)
        {
            try
            {
                var (virtualKey, requiresAlt) = _mode switch
                {
                    "double-ctrl" => (NativeMethods.VK_CONTROL, false),
                    "alt-space" => (NativeMethods.VK_SPACE, true),
                    _ => (NativeMethods.VK_OEM_3, false),
                };

                var isDown = (NativeMethods.GetAsyncKeyState((int)virtualKey) & 0x8000) != 0;
                if (isDown && !wasDown)
                {
                    var altDown = (NativeMethods.GetAsyncKeyState((int)NativeMethods.VK_MENU) & 0x8000) != 0;
                    if (!requiresAlt || altDown)
                    {
                        HandlePress();
                    }
                }

                wasDown = isDown;
            }
            catch (Exception ex)
            {
                ShellLog.Write("hotkey poll error: " + ex.Message);
            }

            Thread.Sleep(12);
        }
    }

    private void HandlePress()
    {
        if (_isOwnWindowActive())
        {
            return;
        }

        if (_mode == "alt-space")
        {
            ShellLog.Write("hotkey: alt-space");
            Triggered?.Invoke();
            return;
        }

        var now = _clock.Elapsed.TotalMilliseconds;
        if (now - _lastTapMs <= GlobalKeyboardWatcher.DoubleTapWindowMs)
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
        _thread?.Join(500);
    }
}
