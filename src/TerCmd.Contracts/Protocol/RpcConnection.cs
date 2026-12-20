using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace TerCmd.Contracts.Protocol;

/// <summary>
/// Newline-delimited JSON-RPC 2.0 peer over a single duplex stream.
/// Used by the host (server side) and the shell (client side).
/// </summary>
public sealed class RpcConnection : IAsyncDisposable
{
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly object _writeLock = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<RpcEnvelope>> _pending = new();
    private long _nextId;

    public RpcConnection(Stream stream)
    {
        _reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false,
            bufferSize: 64 * 1024, leaveOpen: true);
        _writer = new StreamWriter(stream, new UTF8Encoding(false), bufferSize: 64 * 1024, leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\n",
        };
    }

    /// <summary>Server side: invoked for every incoming request. Return null to send nothing.</summary>
    public Func<RpcEnvelope, Task<RpcEnvelope?>>? RequestHandler { get; set; }

    /// <summary>Client and server side: invoked for every incoming notification.</summary>
    public event Action<RpcEnvelope>? NotificationReceived;

    public event Action<Exception>? Closed;

    public async Task RunAsync(CancellationToken ct = default)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await _reader.ReadLineAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (line is null)
                {
                    break;
                }

                if (line.Length == 0)
                {
                    continue;
                }

                RpcEnvelope? envelope;
                try
                {
                    envelope = RpcJson.Deserialize<RpcEnvelope>(line);
                }
                catch (JsonException)
                {
                    continue;
                }

                if (envelope is null)
                {
                    continue;
                }

                if (envelope.IsResponse)
                {
                    if (_pending.TryRemove(envelope.Id!.Value, out var tcs))
                    {
                        tcs.TrySetResult(envelope);
                    }
                }
                else if (envelope.IsRequest)
                {
                    _ = Task.Run(() => HandleRequestAsync(envelope), CancellationToken.None);
                }
                else if (envelope.IsNotification)
                {
                    NotificationReceived?.Invoke(envelope);
                }
            }
        }
        catch (Exception ex)
        {
            Closed?.Invoke(ex);
        }
        finally
        {
            foreach (var (_, tcs) in _pending)
            {
                tcs.TrySetException(new IOException("与后端的连接已断开。"));
            }

            _pending.Clear();
            Closed?.Invoke(new IOException("与后端的连接已断开。"));
        }
    }

    private async Task HandleRequestAsync(RpcEnvelope request)
    {
        RpcEnvelope? response;
        try
        {
            response = RequestHandler is null
                ? RpcJson.Failure(request.Id!.Value, -32601, $"未知方法：{request.Method}")
                : await RequestHandler(request).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            response = RpcJson.Failure(request.Id!.Value, -32603, ex.Message);
        }

        if (response is not null)
        {
            Send(response);
        }
    }

    public void Send(RpcEnvelope envelope)
    {
        var json = RpcJson.Serialize(envelope);
        lock (_writeLock)
        {
            _writer.WriteLine(json);
            _writer.Flush();
        }
    }

    public void Notify(string method, object? parameters) => Send(RpcJson.Notification(method, parameters));

    public async Task<RpcEnvelope> RequestAsync(string method, object? parameters, int timeoutMs = 30_000)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<RpcEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        Send(RpcJson.Request(id, method, parameters));

        using var cts = new CancellationTokenSource(timeoutMs);
        var completed = await Task.WhenAny(tcs.Task, Task.Delay(Timeout.Infinite, cts.Token)).ConfigureAwait(false);
        if (completed != tcs.Task)
        {
            _pending.TryRemove(id, out _);
            throw new TimeoutException($"请求 {method} 超时（{timeoutMs}ms）。");
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    public T Result<T>(RpcEnvelope envelope)
    {
        if (envelope.Error is { } error)
        {
            throw new InvalidOperationException(error.Message);
        }

        if (envelope.Result is not { } result)
        {
            throw new InvalidOperationException("后端返回了空结果。");
        }

        return RpcJson.Deserialize<T>(result) ?? throw new InvalidOperationException("无法解析后端结果。");
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            _writer.Dispose();
        }
        catch
        {
            // ignore
        }

        _reader.Dispose();
        await ValueTask.CompletedTask;
    }
}
