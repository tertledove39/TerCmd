using System.Diagnostics;
using System.Management.Automation;
using System.Management.Automation.Host;
using System.Management.Automation.Runspaces;
using System.Text;
using TerCmd.Contracts.Config;
using TerCmd.Contracts.Protocol;
using TerCmd.Contracts.Render;
using TerCmd.Host.Cmdlets;

namespace TerCmd.Host.Pwsh;

/// <summary>A persistent PowerShell session: one runspace, one command at a time, cancellable.</summary>
public sealed class PwshSession : IDisposable
{
    private readonly Runspace _runspace;
    private readonly TerCmdPSHost _psHost;
    private readonly PwshConfig _config;
    private readonly Action<RenderOp> _emit;
    private readonly string _appRoot;
    private readonly string _toolsDir;
    private readonly string _modulesDir;
    private PowerShell? _current;
    private CancellationTokenSource? _cts;
    private int _busy;
    private int _cols = 120;
    private int _rows = 30;

    public PwshSession(string id, TerCmdConfig config, Action<RenderOp> emit, Action<string> aiDelta)
    {
        Id = id;
        _config = config.Pwsh;
        _emit = emit;

        // Software directory layout: <root>\tools (portable tools) and <host>\Modules (built-in PS modules).
        _appRoot = Environment.GetEnvironmentVariable("TERCMD_ROOT") is { Length: > 0 } configuredRoot
            ? configuredRoot
            : AppContext.BaseDirectory;

        _toolsDir = Path.Combine(_appRoot, "tools");
        _modulesDir = Path.Combine(AppContext.BaseDirectory, "Modules");
        try
        {
            Directory.CreateDirectory(_toolsDir);
        }
        catch
        {
            // tools directory is optional
        }

        Environment.SetEnvironmentVariable("TERCMD_ROOT", _appRoot);
        Environment.SetEnvironmentVariable("TERCMD_TOOLS", _toolsDir);
        Environment.SetEnvironmentVariable("TERCMD_MODULES", _modulesDir);
        RefreshPath(_toolsDir);

        ApplyModulePaths(_config);

        _psHost = new TerCmdPSHost(emit);
        var initialState = CreateInitialSessionState();
        initialState.Variables.Add(new SessionStateVariableEntry(
            TerCmdRuntime.SessionVariableName, id, "TerCmd terminal session id"));
        _runspace = RunspaceFactory.CreateRunspace(_psHost, initialState);
        _runspace.Open();
        TerCmdRuntime.Register(new TerCmdSessionContext
        {
            SessionId = id,
            Emit = emit,
            AiDelta = aiDelta,
        });
        InitializeSession();
        if (TerCmdShell.IsLowIntegrity())
        {
            _emit(new NoticeOp(
                "检测到 TerCmd 以低完整性级别运行（沙箱/受限环境启动）：打开文件、调用外部程序可能失败。请从桌面快捷方式或资源管理器正常启动 TerCmd。",
                "warn"));
        }
    }

    public string Id { get; }

    public bool IsBusy => Volatile.Read(ref _busy) != 0;

    public string Cwd
    {
        get
        {
            try
            {
                return _runspace.SessionStateProxy.Path.CurrentLocation.Path;
            }
            catch
            {
                return Environment.CurrentDirectory;
            }
        }
    }

    public string PsVersion => PSVersionInfo.PSVersion.ToString();

    public void SetSize(int cols, int rows)
    {
        _cols = Math.Max(20, cols);
        _rows = Math.Max(5, rows);
        _psHost.TerminalUI.SetSize(_cols, _rows);
    }

    public void Cancel()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // ignore
        }

        try
        {
            _current?.Stop();
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>
    /// Tab completion via PowerShell's TabExpansion2 (commands, parameters, paths, variables, modules).
    /// Runs on the idle runspace; while a command is executing it returns no candidates.
    /// </summary>
    public CompleteResult Complete(string input, int cursorPosition)
    {
        if (string.IsNullOrEmpty(input) || IsBusy)
        {
            return new CompleteResult([], Math.Clamp(cursorPosition, 0, input?.Length ?? 0), 0);
        }

        try
        {
            using var powershell = PowerShell.Create();
            powershell.Runspace = _runspace;
            powershell.AddCommand("TabExpansion2")
                .AddParameter("inputScript", input)
                .AddParameter("cursorColumn", Math.Clamp(cursorPosition, 0, input.Length));
            var results = powershell.Invoke();
            if (results.Count == 0 || results[0].BaseObject is not CommandCompletion completion
                || completion.CompletionMatches is not { Count: > 0 } matches)
            {
                return new CompleteResult([], cursorPosition, 0);
            }

            var texts = matches
                .Select(match => match.CompletionText)
                .Where(text => !string.IsNullOrEmpty(text))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            return texts.Length == 0
                ? new CompleteResult([], cursorPosition, 0)
                : new CompleteResult(texts, completion.ReplacementIndex, completion.ReplacementLength);
        }
        catch
        {
            return new CompleteResult([], cursorPosition, 0);
        }
    }

    public async Task<ExecuteResult> ExecuteAsync(string script)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            _emit(new NoticeOp("上一个命令仍在执行，请稍候或按 Ctrl+C 取消。", "warn"));
            return new ExecuteResult(false, 0, 0, null);
        }

        var stopwatch = Stopwatch.StartNew();
        var objects = new List<PSObject>();
        var objectCount = 0;
        var emittedPlainText = false;
        var gate = new object();
        var hadErrors = false;
        _cts = new CancellationTokenSource();
        var cancellationToken = _cts.Token;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            void FlushPendingObjects()
            {
                lock (gate)
                {
                    if (objects.Count > 0)
                    {
                        ObjectRenderer.RenderAll(objects, _config.MaxTableRows, _emit);
                        objects.Clear();
                    }
                }
            }

            if (TerCmdRuntime.Get(Id) is { } context)
            {
                context.ExecutionCancellation = cancellationToken;
                context.FlushPending = FlushPendingObjects;
            }

            var effectiveScript = ScriptPreprocessor.Prepare(script, _cols);
            var powershell = PowerShell.Create();
            powershell.Runspace = _runspace;
            powershell.AddScript(effectiveScript, useLocalScope: false);
            _current = powershell;

            var output = new PSDataCollection<PSObject>();
            output.DataAdded += (sender, args) =>
            {
                var collection = (PSDataCollection<PSObject>)sender!;
                var item = collection[args.Index];
                if (ObjectRenderer.ShouldIgnore(item))
                {
                    return;
                }

                lock (gate)
                {
                    objectCount++;
                    // Stream plain text immediately so long-running commands show output as it arrives.
                    if (ObjectRenderer.TryFormatPlainText(item, out var plainText))
                    {
                        if (objects.Count > 0)
                        {
                            ObjectRenderer.RenderAll(objects, _config.MaxTableRows, _emit);
                            objects.Clear();
                        }

                        _emit(new TextOp(plainText + "\n"));
                        emittedPlainText = true;
                    }
                    else
                    {
                        objects.Add(item);
                    }
                }
            };

            powershell.Streams.Error.DataAdded += (sender, args) =>
            {
                hadErrors = true;
                var record = ((PSDataCollection<ErrorRecord>)sender!)[args.Index];
                _emit(new TextOp(FormatError(record)));
            };

            powershell.Streams.Warning.DataAdded += (sender, args) =>
            {
                var record = ((PSDataCollection<WarningRecord>)sender!)[args.Index];
                _emit(new TextOp(Ansi.Yellow("[警告] " + record.Message) + "\n"));
            };

            powershell.Streams.Verbose.DataAdded += (sender, args) =>
            {
                var record = ((PSDataCollection<VerboseRecord>)sender!)[args.Index];
                _emit(new TextOp(Ansi.Dim("[详细] " + record.Message) + "\n"));
            };

            powershell.Streams.Debug.DataAdded += (sender, args) =>
            {
                var record = ((PSDataCollection<DebugRecord>)sender!)[args.Index];
                _emit(new TextOp(Ansi.Dim("[调试] " + record.Message) + "\n"));
            };

            powershell.Streams.Information.DataAdded += (sender, args) =>
            {
                var record = ((PSDataCollection<InformationRecord>)sender!)[args.Index];
                EmitInformation(record);
            };

            var asyncResult = powershell.BeginInvoke<PSObject, PSObject>(input: null, output);
            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    powershell.Stop();
                }
                catch
                {
                    // ignore
                }
            });

            try
            {
                await Task.Run(() => powershell.EndInvoke(asyncResult)).ConfigureAwait(false);
            }
            catch (PipelineStoppedException)
            {
                // cancelled by user
            }

            var success = !hadErrors &&
                          powershell.InvocationStateInfo.State == PSInvocationState.Completed &&
                          !cancellationToken.IsCancellationRequested;

            lock (gate)
            {
                if (objects.Count > 0)
                {
                    ObjectRenderer.RenderAll(objects, _config.MaxTableRows, _emit);
                    if (!EndsWithNewline(objects))
                    {
                        _emit(new TextOp("\n"));
                    }
                }
                else if (emittedPlainText)
                {
                    // Streamed plain text lines already end with '\n'.
                }
            }

            return new ExecuteResult(success, stopwatch.Elapsed.TotalMilliseconds, objectCount, ReadLastExitCode());
        }
        catch (OperationCanceledException)
        {
            _emit(new NoticeOp("已取消。", "warn"));
            return new ExecuteResult(false, stopwatch.Elapsed.TotalMilliseconds, 0, null);
        }
        catch (Exception ex)
        {
            _emit(new TextOp(Ansi.Red("执行失败：" + ex.Message) + "\n"));
            return new ExecuteResult(false, stopwatch.Elapsed.TotalMilliseconds, 0, null);
        }
        finally
        {
            if (TerCmdRuntime.Get(Id) is { } context)
            {
                context.FlushPending = null;
            }

            _current = null;
            _cts?.Dispose();
            _cts = null;
            Volatile.Write(ref _busy, 0);
        }
    }

    private int? ReadLastExitCode()
    {
        try
        {
            return _runspace.SessionStateProxy.GetVariable("LASTEXITCODE") is int code ? code : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool EndsWithNewline(IReadOnlyList<PSObject> objects)
        => objects.Count > 0 && objects[^1].BaseObject is string { Length: > 0 } text && text[^1] == '\n';

    private void EmitInformation(InformationRecord record)
    {
        var message = record.MessageData;
        var text = message?.ToString() ?? string.Empty;
        if (text.Length == 0)
        {
            return;
        }

        var isHostMessage = record.Tags.Count > 0 && record.Tags.Contains("PSHOST");
        if (message is HostInformationMessage hostMessage)
        {
            var colored = hostMessage.ForegroundColor is { } foreground
                ? Ansi.Colorize(text, foreground, hostMessage.BackgroundColor ?? ConsoleColor.Black)
                : text;
            _emit(new TextOp(colored + (hostMessage.NoNewLine == true ? string.Empty : "\n")));
            return;
        }

        _emit(isHostMessage
            ? new TextOp(text + "\n")
            : new TextOp(Ansi.Dim("[信息] " + text) + "\n"));
    }

    private static string FormatError(ErrorRecord record)
    {
        var builder = new StringBuilder();
        builder.Append(Ansi.Red("错误: ")).Append(record.Exception?.Message ?? record.ToString()).Append('\n');

        var invocation = record.InvocationInfo;
        if (invocation is not null)
        {
            var location = invocation.ScriptLineNumber > 0
                ? $"行 {invocation.ScriptLineNumber} 列 {invocation.OffsetInLine}"
                : invocation.Line is { Length: > 0 } line
                    ? line.Trim()
                    : string.Empty;
            var lineText = invocation.Line?.Trim() ?? string.Empty;
            if (location.Length > 0)
            {
                builder.Append(Ansi.Dim("  位置: " + location));
                if (lineText.Length > 0 && lineText != location)
                {
                    builder.Append(Ansi.Dim("  " + lineText));
                }

                builder.Append('\n');
            }
        }

        return builder.ToString();
    }

    private void InitializeSession()
    {
        var script = new StringBuilder();
        script.AppendLine("$PSStyle.OutputRendering = [System.Management.Automation.OutputRendering]::Ansi");
        script.AppendLine("$env:TERM = 'xterm-256color'");
        script.AppendLine("$env:TERCMD = '1'");
        // UTF-8 everywhere: console handles (best effort), PowerShell streams, Out-File default, Python child processes.
        script.AppendLine("try { [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false) } catch { }");
        script.AppendLine("try { [Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false) } catch { }");
        script.AppendLine("$OutputEncoding = [System.Text.UTF8Encoding]::new($false)");
        script.AppendLine("try { $PSDefaultParameterValues['Out-File:Encoding'] = 'utf8' } catch { }");
        script.AppendLine("$env:PYTHONIOENCODING = 'utf-8'");
        // Portable tools directory on PATH (first), and built-in modules directory on PSModulePath.
        script.AppendLine("if ($env:TERCMD_TOOLS -and (Test-Path -LiteralPath $env:TERCMD_TOOLS)) { $__tp = @($env:PATH -split ';'); if ($__tp.Count -eq 0 -or $__tp[0] -ne $env:TERCMD_TOOLS) { $env:PATH = $env:TERCMD_TOOLS + ';' + $env:PATH } }");
        script.AppendLine("if ($env:TERCMD_MODULES -and (Test-Path -LiteralPath $env:TERCMD_MODULES) -and (($env:PSModulePath -split ';') -notcontains $env:TERCMD_MODULES)) { $env:PSModulePath = $env:TERCMD_MODULES + ';' + $env:PSModulePath }");
        // Built-in modules: auto-import every module folder under Modules (TerCmd.Common/Batch/Media/Photo/Doc/Data/Net/Search/Session).
        script.AppendLine("if ($env:TERCMD_MODULES -and (Test-Path -LiteralPath $env:TERCMD_MODULES)) { foreach ($__tercmdDir in (Get-ChildItem -LiteralPath $env:TERCMD_MODULES -Directory | Sort-Object Name)) { $__tercmdPsd1 = Join-Path $__tercmdDir.FullName ($__tercmdDir.Name + '.psd1'); if (Test-Path -LiteralPath $__tercmdPsd1) { try { Import-Module -Name $__tercmdPsd1 -Force -DisableNameChecking -ErrorAction Stop } catch { } } } }");
        // `help` in TerCmd means the TerCmd help (common commands + alias resolution), not Get-Help.
        script.AppendLine("if (Test-Path -LiteralPath Alias:help) { Remove-Item -LiteralPath Alias:help -Force -ErrorAction SilentlyContinue }");
        script.AppendLine("Set-Alias -Name help -Value Get-TerCmdHelp -Scope Global -Force");
        // Clearing must go through TerCmd (the custom host has no console buffer): clr / clear / cls / Clear-Host.
        script.AppendLine("foreach ($__tercmdAlias in 'clear','cls','clr') { if (Test-Path -LiteralPath \"Alias:$__tercmdAlias\") { Remove-Item -LiteralPath \"Alias:$__tercmdAlias\" -Force -ErrorAction SilentlyContinue } }");
        script.AppendLine("Set-Alias -Name clear -Value Clear-TerCmd -Scope Global -Force");
        script.AppendLine("Set-Alias -Name cls -Value Clear-TerCmd -Scope Global -Force");
        script.AppendLine("Set-Alias -Name clr -Value Clear-TerCmd -Scope Global -Force");
        script.AppendLine("function global:Clear-Host { Clear-TerCmd }");
        // Convenience: open / reveal / pick support paths, pipeline objects, and 1-based IDs from the last `find`.
        // open/reveal delegate to Open-TerCmdPath (Shell COM / shell API), so folders open without launching explorer.exe.
        script.AppendLine("function global:__tercmd_resolveTarget { param($__item) if ($null -eq $__item) { return $null }; if ($__item -is [System.IO.FileSystemInfo]) { return $__item.FullName }; if ($__item.PSObject.Properties['PSPath']) { return $__item.PSPath }; $__text = [string]$__item; if (($__item -is [int] -or $__item -is [long] -or $__text -match '^\\d+$') -and (-not (Test-Path -LiteralPath $__text))) { $__idx = [int]$__text; $__last = $global:__tercmd_lastFind; if ($null -eq $__last -or $__idx -lt 1 -or $__idx -gt $__last.Count) { throw \"没有对应的 find 结果序号：$__idx（当前缓存 $(@($__last).Count) 项）\" }; return $__last[$__idx - 1].PSPath }; return $__text }");
        script.AppendLine("function global:open { [CmdletBinding()] param([Parameter(Position = 0, ValueFromPipeline = $true)] [object[]]$Target) process { foreach ($__t in @($Target)) { try { $__path = __tercmd_resolveTarget $__t; if ($__path) { Open-TerCmdPath -Path $__path } } catch { Write-Error $_ } } } }");
        script.AppendLine("function global:reveal { [CmdletBinding()] param([Parameter(Position = 0, ValueFromPipeline = $true)] [object[]]$Target) process { foreach ($__t in @($Target)) { try { $__path = __tercmd_resolveTarget $__t; if ($__path) { Open-TerCmdPath -Path $__path -Reveal } } catch { Write-Error $_ } } } }");
        script.AppendLine("function global:pick { [CmdletBinding()] param([Parameter(Mandatory = $true, Position = 0)] [int]$Index) try { $__path = __tercmd_resolveTarget $Index; if ($__path) { Get-Item -LiteralPath $__path } } catch { Write-Error $_ } }");
        script.AppendLine("Set-Location -LiteralPath ([Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile))");
        if (_config.LoadProfile)
        {
            script.AppendLine("if (Test-Path -LiteralPath $PROFILE) { . $PROFILE }");
        }

        try
        {
            using var powershell = PowerShell.Create();
            powershell.Runspace = _runspace;
            powershell.AddScript(script.ToString());
            powershell.Invoke();
        }
        catch
        {
            // session init is best-effort
        }
    }

    private InitialSessionState CreateInitialSessionState()
    {
        var state = InitialSessionState.CreateDefault2();
        state.ThreadOptions = PSThreadOptions.ReuseThread;
        state.ExecutionPolicy = Microsoft.PowerShell.ExecutionPolicy.Bypass;
        state.Commands.Add(new SessionStateCmdletEntry("Invoke-Ai", typeof(InvokeAiCommand), null));
        state.Commands.Add(new SessionStateAliasEntry("ai", "Invoke-Ai"));
        state.Commands.Add(new SessionStateCmdletEntry("Get-TerCmdHelp", typeof(GetTerCmdHelpCommand), null));
        state.Commands.Add(new SessionStateCmdletEntry("Clear-TerCmd", typeof(ClearTerCmdCommand), null));
        state.Commands.Add(new SessionStateCmdletEntry("Find-TerCmdItem", typeof(FindTerCmdItemCommand), null));
        state.Commands.Add(new SessionStateAliasEntry("find", "Find-TerCmdItem"));
        state.Commands.Add(new SessionStateAliasEntry("lfind", "Find-TerCmdItem"));
        state.Commands.Add(new SessionStateCmdletEntry("Open-Lertaro", typeof(OpenLertaroCommand), null));
        state.Commands.Add(new SessionStateAliasEntry("lertaro", "Open-Lertaro"));
        state.Commands.Add(new SessionStateCmdletEntry("Open-TerCmdPath", typeof(OpenTerCmdPathCommand), null));

        // Import the built-in modules that ship with the PowerShell SDK package.
        try
        {
            state.ImportPSModule(["Microsoft.PowerShell.Management", "Microsoft.PowerShell.Utility", "Microsoft.PowerShell.Security"]);
        }
        catch
        {
            // fall back to core-only when module resolution fails
        }

        return state;
    }

    /// <summary>
    /// Puts the software tools directory first on PATH and picks up tool installations done after
    /// this process started (registry PATH), so newly installed tools work without restarting TerCmd.
    /// </summary>
    private static void RefreshPath(string toolsDir)
    {
        try
        {
            var parts = new List<string>();
            void Add(string? value)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return;
                }

                foreach (var entry in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trimmed = entry.Trim();
                    if (trimmed.Length > 0 && !parts.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                    {
                        parts.Add(trimmed);
                    }
                }
            }

            parts.Add(toolsDir);
            Add(Environment.GetEnvironmentVariable("PATH"));
            try { Add(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User)); } catch { }
            try { Add(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine)); } catch { }
            Environment.SetEnvironmentVariable("PATH", string.Join(';', parts));
        }
        catch
        {
            // PATH refresh is best-effort
        }
    }

    private static void ApplyModulePaths(PwshConfig config)    {
        var paths = new List<string>();
        var existing = Environment.GetEnvironmentVariable("PSModulePath");
        if (!string.IsNullOrEmpty(existing))
        {
            paths.AddRange(existing.Split(';', StringSplitOptions.RemoveEmptyEntries));
        }

        var candidates = new List<string>();
        var builtinModules = Path.Combine(AppContext.BaseDirectory, "Modules");
        if (Directory.Exists(builtinModules))
        {
            candidates.Add(builtinModules);
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        candidates.Add(Path.Combine(programFiles, "PowerShell", "7", "Modules"));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PowerShell", "Modules"));
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "powershell", "Modules"));
        foreach (var extra in config.ExtraModulePaths)
        {
            candidates.Add(Environment.ExpandEnvironmentVariables(extra));
        }

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate) && !paths.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                paths.Insert(0, candidate);
            }
        }

        Environment.SetEnvironmentVariable("PSModulePath", string.Join(';', paths));
    }

    public void Dispose()
    {
        try
        {
            Cancel();
            _runspace.Dispose();
        }
        catch
        {
            // ignore
        }

        TerCmdRuntime.Unregister(Id);
    }
}
