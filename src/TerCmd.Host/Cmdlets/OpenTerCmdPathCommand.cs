using System.Diagnostics;
using System.Management.Automation;
using System.Runtime.InteropServices;

namespace TerCmd.Host.Cmdlets;

/// <summary>
/// Opens a path: files start with their default application, directories are entered in the terminal
/// (Set-Location). With -Reveal, selects the item in File Explorer through the shell; when the shell UI
/// is unavailable the containing directory is entered instead.
/// </summary>
[Cmdlet(VerbsCommon.Open, "TerCmdPath")]
public sealed class OpenTerCmdPathCommand : PSCmdlet
{
    [Parameter(Mandatory = true, Position = 0, ValueFromPipeline = true, ValueFromPipelineByPropertyName = true)]
    [Alias("FullName", "PSPath")]
    public string Path { get; set; } = string.Empty;

    [Parameter]
    public SwitchParameter Reveal { get; set; }

    protected override void ProcessRecord()
    {
        var target = ResolveTarget(Path);
        try
        {
            if (Reveal.IsPresent)
            {
                if (TerCmdShell.TryRevealInExplorer(target))
                {
                    WriteObject($"\u001b[36m已在资源管理器中定位：\u001b[0m{target}");
                    return;
                }

                // Shell UI unavailable (e.g. explorer.exe cannot start in this host): enter the folder instead.
                var directory = Directory.Exists(target) ? target : System.IO.Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    SessionState.Path.SetLocation(directory);
                    WriteWarning($"无法在资源管理器中显示，已进入目录：{directory}");
                    return;
                }

                throw new InvalidOperationException($"无法在资源管理器中定位：{target}");
            }

            if (Directory.Exists(target))
            {
                // A directory opens by entering it in the terminal (no Explorer launch needed).
                SessionState.Path.SetLocation(target);
                WriteObject($"\u001b[36m已进入目录：\u001b[0m{target}");
                return;
            }

            if (!File.Exists(target))
            {
                throw new FileNotFoundException($"找不到路径：{target}", target);
            }

            TerCmdShell.OpenFile(target);
        }
        catch (Exception ex)
        {
            WriteError(new ErrorRecord(ex, "OpenFailed", ErrorCategory.NotSpecified, target));
        }
    }

    private string ResolveTarget(string path)
    {
        var candidate = path.Trim();
        const string providerPrefix = "Microsoft.PowerShell.Core\\FileSystem::";
        if (candidate.StartsWith(providerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            candidate = candidate[providerPrefix.Length..];
        }

        if (File.Exists(candidate) || Directory.Exists(candidate))
        {
            return System.IO.Path.GetFullPath(candidate);
        }

        try
        {
            var resolved = SessionState.Path.GetResolvedProviderPathFromPSPath(candidate, out _);
            if (resolved.Count > 0)
            {
                return resolved[0];
            }
        }
        catch
        {
            // fall through and report the original value
        }

        return candidate;
    }
}

internal static class TerCmdShell
{
    public static void OpenFile(string path)
    {
        string? error = null;
        // ShellExecute (default application activation) must run from an STA thread with COM initialized;
        // the PowerShell runspace is MTA, where opening AppX-based handlers (PDF/Notepad/...) fails.
        var started = RunOnSta(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        });
        if (!started)
        {
            throw new InvalidOperationException(
                $"无法打开文件：{path}" + (string.IsNullOrEmpty(error) ? string.Empty : $"（{error}）") + IntegrityHint());
        }
    }

    public static void OpenUri(string uri)
    {
        string? error = null;
        var started = RunOnSta(() =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        });
        if (!started)
        {
            throw new InvalidOperationException(
                $"无法打开链接：{uri}" + (string.IsNullOrEmpty(error) ? string.Empty : $"（{error}）") + IntegrityHint());
        }
    }

    /// <summary>True when this process runs at Low/Untrusted integrity (e.g. started from a sandboxed host).</summary>
    public static bool IsLowIntegrity()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        IntPtr token = IntPtr.Zero;
        IntPtr buffer = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), 0x0008 /* TOKEN_QUERY */, out token))
            {
                return false;
            }

            GetTokenInformation(token, 25 /* TokenIntegrityLevel */, IntPtr.Zero, 0, out var size);
            if (size <= 0)
            {
                return false;
            }

            buffer = Marshal.AllocHGlobal(size);
            if (!GetTokenInformation(token, 25, buffer, size, out _))
            {
                return false;
            }

            var sid = Marshal.ReadIntPtr(buffer);
            var count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
            if (count == 0)
            {
                return false;
            }

            var rid = Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
            return rid <= 0x1000;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }

            if (token != IntPtr.Zero)
            {
                CloseHandle(token);
            }
        }
    }

    private static string IntegrityHint()
    {
        return IsLowIntegrity()
            ? " 当前 TerCmd 以低完整性级别运行（例如由沙箱/受限环境启动），无法调起 Word、PDF 等程序；请从桌面快捷方式或资源管理器正常启动 TerCmd。"
            : string.Empty;
    }

    /// <summary>Selects a file or folder in File Explorer using the shell API (no new explorer.exe process).</summary>
    public static bool TryRevealInExplorer(string path)
    {
        return RunOnSta(() =>
        {
            try
            {
                var full = System.IO.Path.GetFullPath(path);
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    return false;
                }

                var parent = System.IO.Path.GetDirectoryName(full);
                if (string.IsNullOrEmpty(parent))
                {
                    return false;
                }

                if (SHParseDisplayName(parent, IntPtr.Zero, out var pidlParent, 0, out _) != 0)
                {
                    return false;
                }

                IntPtr pidlItem = IntPtr.Zero;
                try
                {
                    if (SHParseDisplayName(full, IntPtr.Zero, out pidlItem, 0, out _) != 0)
                    {
                        return false;
                    }

                    try
                    {
                        return SHOpenFolderAndSelectItems(pidlParent, 1, new[] { pidlItem }, 0) == 0;
                    }
                    finally
                    {
                        ILFree(pidlItem);
                    }
                }
                finally
                {
                    ILFree(pidlParent);
                }
            }
            catch
            {
                return false;
            }
        });
    }

    private static bool RunOnSta(Func<bool> action)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            try
            {
                return action();
            }
            catch
            {
                return false;
            }
        }

        var result = false;
        var thread = new Thread(() =>
        {
            var initialized = CoInitializeEx(IntPtr.Zero, 0x2 /* COINIT_APARTMENTTHREADED */) >= 0;
            try
            {
                result = action();
            }
            catch
            {
                result = false;
            }
            finally
            {
                if (initialized)
                {
                    CoUninitialize();
                }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join(5000);
        return result;
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr buffer, int length, out int returned);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindCtx, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, [In] IntPtr[]? apidl, uint dwFlags);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);
}
