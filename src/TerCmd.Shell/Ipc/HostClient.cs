using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using Microsoft.Win32;
using TerCmd.Contracts.Config;
using TerCmd.Contracts.Protocol;
using TerCmd.Contracts.Render;

namespace TerCmd.Shell.Ipc;

/// <summary>Owns the backend process and the IPC connection to it. Routes everything per session id.</summary>
public sealed class HostClient : IAsyncDisposable
{
    private readonly TerCmdConfig _config;
    private Process? _process;
    private RpcConnection? _connection;
    private Task? _readLoop;

    public HostClient(TerCmdConfig config)
    {
        _config = config;
    }

    public event Action<string, RenderOp>? RenderReceived;

    public event Action<string, string>? AiDeltaReceived;

    public event Action<PromptParams>? PromptReceived;

    public event Action<string, bool>? RunningChanged;

    public event Action<HelloResult>? Connected;

    public event Action<string>? Faulted;

    public event Action<string>? BackendLog;

    public bool IsConnected => _connection is not null;

    public async Task<HelloResult> StartAsync(string sessionId, int cols, int rows, CancellationToken ct = default)
    {
        var pipeName = $"tercmd-{Environment.UserName}-{Guid.NewGuid():N}";
        var hostPath = Path.Combine(AppContext.BaseDirectory, "host", "TerCmd.Host.exe");
        if (!File.Exists(hostPath))
        {
            throw new FileNotFoundException($"找不到后端可执行文件：{hostPath}");
        }

        var startInfo = new ProcessStartInfo(hostPath)
        {
            Arguments = $"serve --pipe {pipeName}",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(hostPath)!,
        };
        // The shell directory is the "software directory" (tools/, archive/ live there).
        startInfo.Environment["TERCMD_ROOT"] = AppContext.BaseDirectory;

        _process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动 TerCmd.Host。");
        _process.OutputDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                BackendLog?.Invoke(args.Data);
            }
        };
        _process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                BackendLog?.Invoke("[stderr] " + args.Data);
            }
        };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        _process.EnableRaisingEvents = true;
        _process.Exited += (_, _) => Faulted?.Invoke("后端进程已退出。");

        NamedPipeClientStream? client = null;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var candidate = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await candidate.ConnectAsync(250, ct).ConfigureAwait(false);
                client = candidate;
                break;
            }
            catch (TimeoutException)
            {
                // keep retrying until the pipe appears
            }
            catch (IOException)
            {
                await Task.Delay(80, ct).ConfigureAwait(false);
            }
        }

        if (client is null)
        {
            throw new TimeoutException("连接后端超时（20 秒）。");
        }

        _connection = new RpcConnection(client);
        _connection.NotificationReceived += HandleNotification;
        _connection.Closed += OnConnectionClosed;
        _readLoop = Task.Run(() => _connection.RunAsync(ct), CancellationToken.None);

        var hello = await _connection.RequestAsync(RpcMethods.Hello, new HelloParams(sessionId, cols, rows))
            .ConfigureAwait(false);
        var result = _connection.Result<HelloResult>(hello);
        Connected?.Invoke(result);
        return result;
    }

    public async Task<HelloResult> HelloAsync(string sessionId, int cols, int rows)
    {
        var connection = _connection ?? throw new InvalidOperationException("后端未连接。");
        var response = await connection.RequestAsync(RpcMethods.Hello, new HelloParams(sessionId, cols, rows))
            .ConfigureAwait(false);
        return connection.Result<HelloResult>(response);
    }

    private void HandleNotification(RpcEnvelope envelope)
    {
        try
        {
            switch (envelope.Method)
            {
                case RpcMethods.ExecRender:
                {
                    var parameters = RpcJson.Deserialize<RenderParams>(envelope.Params!.Value);
                    if (parameters is not null)
                    {
                        RenderReceived?.Invoke(parameters.SessionId, parameters.Op);
                    }

                    break;
                }

                case RpcMethods.AiDelta:
                {
                    var parameters = RpcJson.Deserialize<AiDeltaParams>(envelope.Params!.Value);
                    if (parameters is not null)
                    {
                        AiDeltaReceived?.Invoke(parameters.SessionId, parameters.Text);
                    }

                    break;
                }

                case RpcMethods.ExecPrompt:
                {
                    var parameters = RpcJson.Deserialize<PromptParams>(envelope.Params!.Value);
                    if (parameters is not null)
                    {
                        PromptReceived?.Invoke(parameters);
                    }

                    break;
                }

                case RpcMethods.ExecState:
                {
                    var parameters = RpcJson.Deserialize<StateParams>(envelope.Params!.Value);
                    if (parameters is not null)
                    {
                        RunningChanged?.Invoke(parameters.SessionId, parameters.Running);
                    }

                    break;
                }

                case RpcMethods.HostError:
                    Faulted?.Invoke(envelope.Params?.ToString() ?? "后端错误");
                    break;

                case RpcMethods.HostLog:
                    BackendLog?.Invoke(envelope.Params?.ToString() ?? string.Empty);
                    break;
            }
        }
        catch (Exception ex)
        {
            Faulted?.Invoke("处理后端消息失败：" + ex.Message);
        }
    }

    private void OnConnectionClosed(Exception? exception)
    {
        Faulted?.Invoke(exception is null ? "后端连接已关闭。" : "后端连接断开：" + exception.Message);
    }

    public async Task<ExecuteResult> ExecuteAsync(string sessionId, string script)
    {
        var connection = _connection ?? throw new InvalidOperationException("后端未连接。");
        var response = await connection.RequestAsync(
            RpcMethods.SessionExecute,
            new ExecuteParams(sessionId, script),
            timeoutMs: 10 * 60 * 1000).ConfigureAwait(false);
        return connection.Result<ExecuteResult>(response);
    }

    public async Task<CompleteResult> CompleteAsync(string sessionId, string input, int cursorPosition)
    {
        if (_connection is null)
        {
            return new CompleteResult([], cursorPosition, 0);
        }

        try
        {
            var response = await _connection.RequestAsync(
                RpcMethods.SessionComplete,
                new CompleteParams(sessionId, input, cursorPosition),
                timeoutMs: 5000).ConfigureAwait(false);
            return _connection.Result<CompleteResult>(response);
        }
        catch
        {
            return new CompleteResult([], cursorPosition, 0);
        }
    }

    public void Cancel(string sessionId)
    {
        _ = _connection?.RequestAsync(RpcMethods.SessionCancel, new CancelParams(sessionId), 5000);
    }

    public void Resize(string sessionId, int cols, int rows)
    {
        _ = _connection?.RequestAsync(RpcMethods.UiResize, new ResizeParams(sessionId, cols, rows), 5000);
    }

    public async Task ResetSessionAsync(string sessionId)
    {
        if (_connection is null)
        {
            return;
        }

        try
        {
            await _connection.RequestAsync(RpcMethods.SessionReset, new SessionResetParams(sessionId), 5000)
                .ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
    }

    public async Task RestartAsync(string sessionId, int cols, int rows)
    {
        await StopAsync().ConfigureAwait(false);
        await StartAsync(sessionId, cols, rows).ConfigureAwait(false);
    }

    public async Task StopAsync()
    {
        try
        {
            if (_connection is not null)
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // ignore
        }

        _connection = null;
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // ignore
        }

        _process?.Dispose();
        _process = null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}
