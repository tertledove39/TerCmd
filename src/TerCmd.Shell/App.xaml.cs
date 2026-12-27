using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using TerCmd.Contracts.Config;
using TerCmd.Contracts.Protocol;
using TerCmd.Contracts.Render;
using TerCmd.Shell.Interop;
using TerCmd.Shell.Ipc;
using TerCmd.Shell.Overlay;
using TerCmd.Shell.Terminal;

namespace TerCmd.Shell;

/// <summary>
/// Resident shell host: one backend process, multiple terminal tasks (tabs), global hotkey,
/// and a persistent archive per task. The overlay is a single window that swaps terminals.
/// </summary>
public partial class App : Application
{
    private const string ShowSignalName = @"Local\TerCmd.ShowRequest";

    private sealed class TaskView
    {
        public required string Id { get; init; }

        public required string SessionId { get; init; }

        public required string TerminalId { get; init; }

        public required TerminalControl Terminal { get; init; }

        public ShellArchive? Archive { get; set; }

        public string Cwd { get; set; } = string.Empty;

        public bool SessionReady { get; set; }

        public bool Running { get; set; }

        public DateTime Created { get; init; } = DateTime.Now;
    }

    private TerCmdConfig _config = new();
    private OverlayWindow? _overlay;
    private HostClient? _host;
    private GlobalKeyboardWatcher? _keyboard;
    private GlobalHotkey? _fallbackHotkey;
    private TrayIcon? _tray;
    private EventWaitHandle? _showSignal;
    private readonly Dictionary<string, TaskView> _tasks = new(StringComparer.Ordinal);
    private readonly List<string> _taskOrder = [];
    private readonly Dictionary<string, StringBuilder> _aiBuffers = new(StringComparer.Ordinal);
    private string _activeTaskId = string.Empty;
    private volatile bool _shuttingDown;
    private int _backendRestarting;
    private bool _showOnStart;
    private bool _historyDirty;

    private static string AppVersion => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _showOnStart = !e.Args.Any(argument => argument is "--background" or "-background");
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, args) =>
        {
            ShellLog.Error("dispatcher exception", args.Exception);
            args.Handled = true;
        };

        try
        {
            StartCore();
        }
        catch (Exception ex)
        {
            ShellLog.Error("startup failed", ex);
            MessageBox.Show("TerCmd 启动失败：\n" + ex, "TerCmd", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void StartCore()
    {
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName, out var createdNew);
        if (!createdNew)
        {
            _showSignal.Set();
            ShellLog.Write("another instance is running; asked it to show and exiting");
            Shutdown();
            return;
        }

        _config = ConfigFile.Load();
        ShellLog.Write($"config loaded from {ConfigFile.FilePath}");

        _overlay = new OverlayWindow(_config);
        _overlay.HotkeyPressed += () => Dispatcher.BeginInvoke(new Action(ShowOverlay));

        var first = EnsureTask("1");
        _overlay.AttachTerminal(first.Terminal);
        SwitchTask("1", showBanner: false, focus: false);
        _overlay.EnterBackground();
        first.Terminal.ShowBanner();
        LoadHistory();
        ShellLog.Write($"task 1 terminal {first.TerminalId}; archive={first.Archive?.FilePath}");

        _keyboard = new GlobalKeyboardWatcher(_overlay, _config.Shell.HotkeyMode, () => _overlay is { IsForegroundState: true });
        _keyboard.Triggered += () => Dispatcher.BeginInvoke(new Action(ShowOverlay));
        if (!_keyboard.Start())
        {
            ShellLog.Write("raw input unavailable; polling hotkey only");
        }

        _fallbackHotkey = new GlobalHotkey(_config.Shell.HotkeyMode, () => _overlay is { IsForegroundState: true });
        _fallbackHotkey.Triggered += () => Dispatcher.BeginInvoke(new Action(ShowOverlay));
        _fallbackHotkey.Start();

        var fallbackHotkey = _overlay.FallbackHotkeyText;
        _tray = new TrayIcon(
            show: () => Dispatcher.BeginInvoke(new Action(ShowOverlay)),
            hide: () => Dispatcher.BeginInvoke(new Action(HideOverlay)),
            restartBackend: () => Dispatcher.BeginInvoke(new Action(() => _ = RestartBackendAsync())),
            quit: () => Dispatcher.BeginInvoke(new Action(ExitApplication)));
        _tray.ShowInfo("TerCmd 已驻留后台",
            string.IsNullOrEmpty(fallbackHotkey)
                ? "双击 ~ 唤出终端；task1/task2 切换任务，task-list 查看列表。"
                : $"双击 ~ 或按 {fallbackHotkey} 唤出；task1/task2 切换任务，task-list 查看列表。");

        StartShowSignalListener();
        _ = ConnectBackendAsync();

        ShellLog.Write("TerCmd started resident (hidden); waiting for double-tap ~");
        if (_showOnStart)
        {
            Dispatcher.BeginInvoke(new Action(ShowOverlay));
        }
    }

    private TaskView EnsureTask(string id)
    {
        if (_tasks.TryGetValue(id, out var existing))
        {
            return existing;
        }

        var terminal = _overlay!.CreateTerminal();
        var terminalId = $"T{id}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}";
        var task = new TaskView
        {
            Id = id,
            SessionId = $"task{id}",
            TerminalId = terminalId,
            Terminal = terminal,
            Created = DateTime.Now,
        };
        task.Archive = new ShellArchive(terminalId, AppVersion);
        terminal.SetIdentity(AppVersion, terminalId);

        terminal.CommandSubmitted += command => OnCommandSubmitted(task.Id, command);
        terminal.CancelRequested += () => _host?.Cancel(task.SessionId);
        terminal.HideRequested += HideOverlay;
        terminal.Completer = (input, caret) => CompleteAsync(task, input, caret);
        terminal.Resized += (cols, rows) =>
        {
            if (ReferenceEquals(_overlay?.Terminal, task.Terminal))
            {
                _host?.Resize(task.SessionId, cols, rows);
            }
        };

        _tasks[id] = task;
        _taskOrder.Add(id);
        return task;
    }

    private async Task<CompleteResult> CompleteAsync(TaskView task, string input, int caret)
    {
        if (_host is null || string.IsNullOrEmpty(input))
        {
            return new CompleteResult([], caret, 0);
        }

        CompleteResult result;
        try
        {
            result = await _host.CompleteAsync(task.SessionId, input, caret).ConfigureAwait(true);
        }
        catch
        {
            result = new CompleteResult([], caret, 0);
        }

        // Merge TerCmd frontend commands (handled by the UI, not by PowerShell) when completing the first token.
        var clampedCaret = Math.Clamp(caret, 0, input.Length);
        var beforeCaret = input[..clampedCaret];
        if (beforeCaret.Any(char.IsWhiteSpace))
        {
            return result;
        }

        var candidates = new List<string> { "task-list", "tasks", "task-close", "archive", "arch", "exit", "quit" };
        foreach (var taskId in _taskOrder)
        {
            candidates.Add("task" + taskId);
        }

        var extras = candidates
            .Where(name => name.StartsWith(beforeCaret, StringComparison.OrdinalIgnoreCase) && !name.Equals(beforeCaret, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (extras.Count == 0)
        {
            return result;
        }

        var all = result.Completions.Concat(extras)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var tokenEnd = input.IndexOfAny([' ', '\t'], clampedCaret);
        var length = tokenEnd < 0 ? input.Length : tokenEnd;
        return new CompleteResult(all, 0, length);
    }

    private void SwitchTask(string id, bool showBanner = true, bool focus = true)
    {
        var task = EnsureTask(id);
        _activeTaskId = id;
        _overlay?.AttachTerminal(task.Terminal);
        _overlay?.SetCwd(task.Cwd);
        _overlay?.SetRunning(task.Running);
        _overlay?.SetAiStatus(null);
        if (showBanner)
        {
            task.Terminal.ShowBanner();
        }

        if (focus && _overlay is { IsForegroundState: true })
        {
            task.Terminal.FocusInput();
        }

        if (!task.SessionReady && _host is not null)
        {
            _ = InitializeTaskAsync(task);
        }

        SaveHistory();
    }

    private TaskView? FindTask(string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId))
        {
            return null;
        }

        foreach (var task in _tasks.Values)
        {
            if (task.SessionId.Equals(sessionId, StringComparison.Ordinal))
            {
                return task;
            }
        }

        return null;
    }

    private async Task InitializeTaskAsync(TaskView task)
    {
        if (_host is null || !_host.IsConnected || task.SessionReady)
        {
            return;
        }

        try
        {
            var hello = await _host.HelloAsync(task.SessionId, task.Terminal.Columns, task.Terminal.VisibleRows);
            task.SessionReady = true;
            task.Cwd = hello.Cwd;
            task.Archive?.Header($"PowerShell {hello.PsVersion} · {hello.Cwd}");
            task.Terminal.WriteOp(new NoticeOp($"任务 {task.Id} 已就绪 · PowerShell {hello.PsVersion}", "success"));
            if (_activeTaskId == task.Id)
            {
                _overlay?.SetCwd(hello.Cwd);
            }
        }
        catch (Exception ex)
        {
            ShellLog.Error($"task {task.Id} init failed", ex);
            task.Terminal.WriteOp(new NoticeOp($"任务 {task.Id} 连接失败：{ex.Message}", "error"));
        }
    }

    private void WireHost()
    {
        if (_host is null)
        {
            return;
        }

        _host.RenderReceived += (sessionId, operation) =>
        {
            var task = FindTask(sessionId);
            if (task is null)
            {
                return;
            }

            task.Archive?.Render(operation);
            Dispatcher.BeginInvoke(new Action(() => task.Terminal.WriteOp(operation)));
        };

        _host.AiDeltaReceived += (sessionId, text) =>
        {
            var task = FindTask(sessionId);
            if (task is null)
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_aiBuffers.TryGetValue(task.Id, out var buffer))
                {
                    buffer = new StringBuilder();
                    _aiBuffers[task.Id] = buffer;
                }

                buffer.Append(text);
                if (_activeTaskId == task.Id)
                {
                    _overlay?.SetAiStatus($"AI 生成中… {buffer.Length} 字");
                }
            }));
        };

        _host.PromptReceived += prompt =>
        {
            var task = FindTask(prompt.SessionId);
            if (task is null)
            {
                return;
            }

            task.Cwd = prompt.Cwd;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_activeTaskId == task.Id)
                {
                    _overlay?.SetCwd(prompt.Cwd);
                    _overlay?.Terminal?.SetLastCommandFailed(!prompt.Success);
                    _overlay?.SetAiStatus(null);
                }
            }));
        };

        _host.RunningChanged += (sessionId, running) =>
        {
            var task = FindTask(sessionId);
            if (task is null)
            {
                return;
            }

            task.Running = running;
            if (_activeTaskId == task.Id)
            {
                Dispatcher.BeginInvoke(new Action(() => _overlay?.SetRunning(running)));
            }
        };

        _host.Faulted += message => Dispatcher.BeginInvoke(new Action(() => OnBackendFaulted(message)));
        _host.BackendLog += line => Debug.WriteLine("[host] " + line);
    }

    private async Task ConnectBackendAsync()
    {
        if (_overlay is null)
        {
            return;
        }

        _host = new HostClient(_config);
        WireHost();
        await StartBackendPrimaryAsync(_tasks["1"]);
    }

    private async Task StartBackendPrimaryAsync(TaskView primary)
    {
        if (_host is null || _overlay is null)
        {
            return;
        }

        try
        {
            var hello = await _host.StartAsync(primary.SessionId, primary.Terminal.Columns, primary.Terminal.VisibleRows);
            primary.SessionReady = true;
            primary.Cwd = hello.Cwd;
            primary.Archive?.Header($"PowerShell {hello.PsVersion} · {hello.Cwd}");
            ShellLog.Write($"backend connected: task={primary.Id} ps={hello.PsVersion} cwd={hello.Cwd}");
            primary.Terminal.WriteOp(new NoticeOp($"后端已连接 · PowerShell {hello.PsVersion} · {hello.Cwd}", "success"));
            if (_activeTaskId == primary.Id)
            {
                _overlay.SetCwd(hello.Cwd);
            }

            WriteWelcome(primary);

            foreach (var other in _tasks.Values.Where(task => !ReferenceEquals(task, primary) && !task.SessionReady).ToList())
            {
                _ = InitializeTaskAsync(other);
            }
        }
        catch (Exception ex)
        {
            ShellLog.Error("backend start failed", ex);
            primary.Terminal.WriteOp(new NoticeOp("后端启动失败：" + ex.Message, "error"));
            primary.Terminal.WriteOp(new NoticeOp("正在后台重试…（也可在托盘中手动重启后端）", "warn"));
            OnBackendFaulted("后端启动失败：" + ex.Message);
        }
    }

    private void OnBackendFaulted(string message)
    {
        if (_shuttingDown)
        {
            return;
        }

        ShellLog.Error("backend fault: " + message);
        _overlay?.WriteOp(new NoticeOp(message, "error"));

        if (Interlocked.CompareExchange(ref _backendRestarting, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1200);
                if (_shuttingDown)
                {
                    return;
                }

                await Dispatcher.InvokeAsync(RestartBackendAsync);
            }
            catch (Exception ex)
            {
                ShellLog.Error("backend auto-restart failed", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _backendRestarting, 0);
            }
        });
    }

    private void WriteWelcome(TaskView task)
    {
        task.Terminal.WriteOp(new TextOp(
            "\u001b[90m双击 ~ 唤出/隐藏 · ESC 隐藏 · Ctrl+C 取消 · clr 清屏 · ↑↓ 历史 · archive 存档\u001b[0m\n" +
            "\u001b[90m任务切换：\u001b[0m \u001b[36mtask1\u001b[0m \u001b[36mtask2\u001b[0m \u001b[36mtask-list\u001b[0m \u001b[36mtask-close\u001b[0m   " +
            "\u001b[90m帮助：\u001b[0m \u001b[36mhelp\u001b[0m \u001b[36mhelp ls\u001b[0m \u001b[36mhelp ai\u001b[0m \u001b[36mhelp find\u001b[0m\n" +
            "\u001b[36mGet-ChildItem\u001b[0m   \u001b[36mai \"总结这个目录的结构\" -As @{ Summary='string'; FileCount='int' }\u001b[0m\n" +
            "\u001b[90mAI 当前为 mock 模式；在 \u001b[0m" + ConfigFile.FilePath + "\u001b[90m 配置 provider 与 API Key 后即为真实模型。\u001b[0m\n"));
    }

    private void OnCommandSubmitted(string taskId, string command)
    {
        if (_shuttingDown)
        {
            return;
        }

        if (!_tasks.TryGetValue(taskId, out var task))
        {
            return;
        }

        var trimmed = command.Trim();
        if (trimmed is "exit" or "quit")
        {
            ExitApplication();
            return;
        }

        if (trimmed is "task-list" or "tasks")
        {
            ShowTaskList(task);
            return;
        }

        if (trimmed is "task-close" or "task-close " || trimmed.StartsWith("task-close ", StringComparison.OrdinalIgnoreCase))
        {
            var target = trimmed.Length > 11 ? trimmed[11..].Trim() : taskId;
            CloseTask(target);
            return;
        }

        var switchMatch = Regex.Match(trimmed, "^task(\\d+)$", RegexOptions.IgnoreCase);
        if (switchMatch.Success)
        {
            SwitchTask(switchMatch.Groups[1].Value);
            return;
        }

        if (trimmed is "archive" or "arch" or "存档")
        {
            ShowArchives(task);
            return;
        }

        if (trimmed.StartsWith("archive ", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("arch ", StringComparison.OrdinalIgnoreCase))
        {
            ShowArchiveContent(task, trimmed[(trimmed.IndexOf(' ') + 1)..].Trim());
            return;
        }

        task.Archive?.Command(trimmed);
        _historyDirty = true;
        _aiBuffers.Remove(task.Id);
        _ = ExecuteAsync(task, trimmed);
    }

    private void ShowTaskList(TaskView current)
    {
        current.Terminal.WriteOp(new NoticeOp($"任务列表（{_tasks.Count} 个）", "info"));
        var rows = new List<IReadOnlyList<string>>();
        foreach (var id in _taskOrder)
        {
            var task = _tasks[id];
            rows.Add(new[]
            {
                (id == _activeTaskId ? "* " : "  ") + id,
                task.TerminalId,
                task.Running ? "运行中" : task.SessionReady ? "就绪" : "未连接",
                task.Created.ToString("HH:mm:ss"),
                string.IsNullOrEmpty(task.Cwd) ? "-" : task.Cwd,
            });
        }

        current.Terminal.WriteOp(new TableOp(["任务", "终端编号", "状态", "创建时间", "目录"], rows));
        current.Terminal.WriteOp(new TextOp(
            "\u001b[90mtask<N> 切换/新建任务 · task-close [N] 关闭任务 · 每个任务有独立的 PowerShell 会话与存档\u001b[0m\n"));
    }

    private void CloseTask(string id)
    {
        if (_tasks.Count <= 1)
        {
            _overlay?.WriteOp(new NoticeOp("至少要保留一个任务。", "warn"));
            return;
        }

        if (!_tasks.Remove(id, out var task))
        {
            _overlay?.WriteOp(new NoticeOp($"没有任务 {id}。", "warn"));
            return;
        }

        _taskOrder.Remove(id);
        _aiBuffers.Remove(id);
        task.Archive?.Dispose();
        if (_host is not null)
        {
            _ = _host.ResetSessionAsync(task.SessionId);
        }

        if (_activeTaskId == id)
        {
            var fallback = _taskOrder[0];
            _activeTaskId = string.Empty;
            SwitchTask(fallback);
        }

        ShellLog.Write($"task {id} closed");
    }

    private async Task ExecuteAsync(TaskView task, string command)
    {
        if (_host is null)
        {
            return;
        }

        task.Running = true;
        task.Terminal.SetRunning(true);
        if (_activeTaskId == task.Id)
        {
            _overlay?.SetRunning(true);
            _overlay?.SetAiStatus(null);
        }

        try
        {
            await _host.ExecuteAsync(task.SessionId, command);
        }
        catch (Exception ex)
        {
            task.Terminal.WriteOp(new NoticeOp("执行失败：" + ex.Message, "error"));
        }
        finally
        {
            task.Running = false;
            task.Terminal.SetRunning(false);
            if (_activeTaskId == task.Id)
            {
                _overlay?.SetRunning(false);
                _overlay?.SetAiStatus(null);
            }
        }
    }

    private void ShowArchives(TaskView task)
    {
        var directory = task.Archive?.DirectoryPath ?? Path.Combine(AppContext.BaseDirectory, "archive");
        task.Terminal.WriteOp(new NoticeOp($"任务 {task.Id} · 终端 {task.TerminalId} 的存档：{task.Archive?.FilePath}", "info"));

        try
        {
            if (!Directory.Exists(directory))
            {
                task.Terminal.WriteOp(new NoticeOp("还没有历史存档。", "warn"));
                return;
            }

            var files = new DirectoryInfo(directory)
                .GetFiles("*.log")
                .OrderByDescending(file => file.LastWriteTime)
                .Take(20)
                .ToList();

            if (files.Count == 0)
            {
                task.Terminal.WriteOp(new NoticeOp("还没有历史存档。", "warn"));
                return;
            }

            var rows = files
                .Select(file => (IReadOnlyList<string>)new[]
                {
                    file.Name,
                    $"{file.Length / 1024.0:0.0} KB",
                    file.LastWriteTime.ToString("MM-dd HH:mm:ss"),
                })
                .ToList();

            task.Terminal.WriteOp(new TableOp(["存档文件", "大小", "修改时间"], rows));
            task.Terminal.WriteOp(new TextOp(
                $"\u001b[90m共 {files.Count} 个存档（最多显示最近 20 个）· 目录：{directory}\u001b[0m\n"));
        }
        catch (Exception ex)
        {
            task.Terminal.WriteOp(new NoticeOp("读取存档失败：" + ex.Message, "error"));
        }
    }

    private void ShowArchiveContent(TaskView task, string name)
    {
        if (name.Length == 0)
        {
            return;
        }

        var directory = task.Archive?.DirectoryPath ?? Path.Combine(AppContext.BaseDirectory, "archive");
        try
        {
            if (!Directory.Exists(directory))
            {
                task.Terminal.WriteOp(new NoticeOp("还没有历史存档。", "warn"));
                return;
            }

            var file = new DirectoryInfo(directory)
                .GetFiles("*.log")
                .Where(candidate => candidate.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(candidate => candidate.LastWriteTime)
                .FirstOrDefault();

            if (file is null)
            {
                task.Terminal.WriteOp(new NoticeOp($"没有找到匹配 “{name}” 的存档。", "warn"));
                return;
            }

            task.Terminal.WriteOp(new NoticeOp($"存档：{file.FullName}", "info"));
            var lines = File.ReadLines(file.FullName).Take(300).ToList();
            task.Terminal.WriteOp(new TextOp(string.Join('\n', lines) + "\n"));
            if (lines.Count >= 300)
            {
                task.Terminal.WriteOp(new NoticeOp("仅显示前 300 行，可用编辑器打开完整文件。", "warn"));
            }
        }
        catch (Exception ex)
        {
            task.Terminal.WriteOp(new NoticeOp("读取存档失败：" + ex.Message, "error"));
        }
    }

    private void ShowOverlay()
    {
        if (_shuttingDown || _overlay is null)
        {
            return;
        }

        _overlay.ShowOverlay();
        if (_tasks.TryGetValue(_activeTaskId, out var task))
        {
            task.Terminal.FocusInput();
            if (!task.SessionReady && _host is { IsConnected: true })
            {
                _ = InitializeTaskAsync(task);
            }
        }
    }

    private void HideOverlay()
    {
        _overlay?.HideOverlay();
        SaveHistory();
    }

    private async Task RestartBackendAsync()
    {
        if (_overlay is null)
        {
            return;
        }

        _overlay.WriteOp(new NoticeOp("正在重启后端…", "warn"));
        try
        {
            if (_host is not null)
            {
                await _host.StopAsync();
            }

            foreach (var task in _tasks.Values)
            {
                task.SessionReady = false;
                task.Running = false;
            }

            _host = new HostClient(_config);
            WireHost();
            var primary = _tasks.TryGetValue(_activeTaskId, out var active) ? active : _tasks[_taskOrder[0]];
            await StartBackendPrimaryAsync(primary);
        }
        catch (Exception ex)
        {
            _overlay.WriteOp(new NoticeOp("后端重启失败：" + ex.Message, "error"));
        }
    }

    private void StartShowSignalListener()
    {
        var signal = _showSignal;
        if (signal is null)
        {
            return;
        }

        var thread = new Thread(() =>
        {
            while (!_shuttingDown)
            {
                try
                {
                    if (signal.WaitOne(500))
                    {
                        Dispatcher.BeginInvoke(new Action(ShowOverlay));
                    }
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    ShellLog.Write("show-signal listener error: " + ex.Message);
                    return;
                }
            }
        })
        {
            IsBackground = true,
            Name = "TerCmd.ShowSignal",
        };
        thread.Start();
    }

    private void LoadHistory()
    {
        try
        {
            var path = ConfigFile.HistoryPath;
            if (File.Exists(path) && _tasks.TryGetValue("1", out var task))
            {
                task.Terminal.LoadHistory(File.ReadAllLines(path));
            }
        }
        catch
        {
            // best effort
        }
    }

    private void SaveHistory()
    {
        if (!_historyDirty)
        {
            return;
        }

        try
        {
            var lines = _tasks.Values
                .SelectMany(task => task.Terminal.History)
                .Distinct(StringComparer.Ordinal)
                .TakeLast(2000)
                .ToList();
            if (lines.Count == 0)
            {
                _historyDirty = false;
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(ConfigFile.HistoryPath)!);
            File.WriteAllLines(ConfigFile.HistoryPath, lines);
            _historyDirty = false;
        }
        catch
        {
            // best effort
        }
    }

    private void ExitApplication()
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        ShellLog.Write("exit requested");
        SaveHistory();
        _overlay?.AllowClose();
        Shutdown();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _shuttingDown = true;
        _keyboard?.Dispose();
        _fallbackHotkey?.Dispose();
        _tray?.Dispose();
        _showSignal?.Dispose();
        foreach (var task in _tasks.Values)
        {
            task.Archive?.Dispose();
        }

        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        base.OnExit(e);
    }
}
