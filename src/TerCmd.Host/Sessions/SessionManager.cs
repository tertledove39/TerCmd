using System.Management.Automation;
using TerCmd.Contracts.Config;
using TerCmd.Contracts.Protocol;
using TerCmd.Contracts.Render;
using TerCmd.Host.Ai;
using TerCmd.Host.Pwsh;

namespace TerCmd.Host.Sessions;

/// <summary>Owns sessions (one per terminal/task) and dispatches IPC requests.</summary>
public sealed class SessionManager : IAsyncDisposable
{
    private readonly TerCmdConfig _config;
    private readonly RpcConnection _connection;
    private readonly Dictionary<string, PwshSession> _sessions = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public SessionManager(TerCmdConfig config, RpcConnection connection)
    {
        _config = config;
        _connection = connection;
        TerCmdRuntime.Config = config;
        TerCmdRuntime.Ai = new AiService(config.Ai);
    }

    public async Task<RpcEnvelope?> HandleAsync(RpcEnvelope request)
    {
        try
        {
            return request.Method switch
            {
                RpcMethods.Hello => HandleHello(request),
                RpcMethods.SessionExecute => await HandleExecuteAsync(request).ConfigureAwait(false),
                RpcMethods.SessionCancel => HandleCancel(request),
                RpcMethods.SessionComplete => HandleComplete(request),
                RpcMethods.UiResize => HandleResize(request),
                RpcMethods.SessionReset => HandleReset(request),
                _ => RpcJson.Failure(request.Id!.Value, -32601, $"未知方法：{request.Method}"),
            };
        }
        catch (Exception ex)
        {
            return RpcJson.Failure(request.Id!.Value, -32603, ex.ToString());
        }
    }

    private RpcEnvelope HandleHello(RpcEnvelope request)
    {
        var hello = Deserialize<HelloParams>(request);
        var session = GetOrCreate(hello.SessionId);
        session.SetSize(hello.Cols, hello.Rows);
        return RpcJson.Success(request.Id!.Value, new HelloResult(
            HostVersion: typeof(SessionManager).Assembly.GetName().Version?.ToString() ?? "0.1.0",
            PsVersion: session.PsVersion,
            Cwd: session.Cwd,
            UserName: Environment.UserName));
    }

    private async Task<RpcEnvelope> HandleExecuteAsync(RpcEnvelope request)
    {
        var execute = Deserialize<ExecuteParams>(request);
        var session = GetOrCreate(execute.SessionId);
        _connection.Notify(RpcMethods.ExecState, new StateParams(execute.SessionId, true));
        try
        {
            var result = await session.ExecuteAsync(execute.Script).ConfigureAwait(false);
            _connection.Notify(RpcMethods.ExecPrompt, new PromptParams(
                SessionId: execute.SessionId,
                Cwd: session.Cwd,
                Success: result.Success,
                ExitCode: result.ExitCode,
                DurationMs: result.DurationMs));
            return RpcJson.Success(request.Id!.Value, result);
        }
        finally
        {
            _connection.Notify(RpcMethods.ExecState, new StateParams(execute.SessionId, false));
        }
    }

    private RpcEnvelope HandleCancel(RpcEnvelope request)
    {
        var cancel = Deserialize<CancelParams>(request);
        if (TryGet(cancel.SessionId, out var session))
        {
            session.Cancel();
        }

        return RpcJson.Success(request.Id!.Value, new { cancelled = true });
    }

    private RpcEnvelope HandleComplete(RpcEnvelope request)
    {
        var complete = Deserialize<CompleteParams>(request);
        if (!TryGet(complete.SessionId, out var session))
        {
            return RpcJson.Success(request.Id!.Value, new CompleteResult([], complete.CursorPosition, 0));
        }

        return RpcJson.Success(request.Id!.Value, session.Complete(complete.Input, complete.CursorPosition));
    }

    private RpcEnvelope HandleResize(RpcEnvelope request)    {
        var resize = Deserialize<ResizeParams>(request);
        if (TryGet(resize.SessionId, out var session))
        {
            session.SetSize(resize.Cols, resize.Rows);
        }

        return RpcJson.Success(request.Id!.Value, new { });
    }

    private RpcEnvelope HandleReset(RpcEnvelope request)
    {
        var reset = Deserialize<SessionResetParams>(request);
        lock (_gate)
        {
            if (_sessions.Remove(reset.SessionId, out var existing))
            {
                existing.Dispose();
            }
        }

        return RpcJson.Success(request.Id!.Value, new { });
    }

    private PwshSession GetOrCreate(string sessionId)
    {
        lock (_gate)
        {
            if (_sessions.TryGetValue(sessionId, out var existing))
            {
                return existing;
            }

            var id = sessionId;
            var session = new PwshSession(
                id,
                _config,
                operation => _connection.Notify(RpcMethods.ExecRender, new RenderParams(id, operation)),
                text => _connection.Notify(RpcMethods.AiDelta, new AiDeltaParams(id, text)));
            _sessions[id] = session;
            return session;
        }
    }

    private bool TryGet(string sessionId, out PwshSession session)
    {
        lock (_gate)
        {
            return _sessions.TryGetValue(sessionId, out session!);
        }
    }

    private static T Deserialize<T>(RpcEnvelope request) where T : class
    {
        if (request.Params is not { } parameters)
        {
            throw new InvalidOperationException($"方法 {request.Method} 缺少参数。");
        }

        return RpcJson.Deserialize<T>(parameters)
               ?? throw new InvalidOperationException($"方法 {request.Method} 的参数无法解析。");
    }

    public async ValueTask DisposeAsync()
    {
        List<PwshSession> sessions;
        lock (_gate)
        {
            sessions = [.. _sessions.Values];
            _sessions.Clear();
        }

        foreach (var session in sessions)
        {
            session.Dispose();
        }

        TerCmdRuntime.Clear();
        await ValueTask.CompletedTask;
    }
}
