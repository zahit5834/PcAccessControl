using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using PcAccessControl.Shared;

namespace PcAccessControl.TrayApp;

public sealed class IpcPipeClient : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _pipeRefLock = new();
    private NamedPipeClientStream? _activePipe;

    public event Action<TrayStatePayload>? StateReceived;
    public event Action<ToastPayload>? ToastReceived;
    public event Action<bool>? ConnectionChanged;
    public bool IsConnected { get; private set; }
    public string? LastError { get; private set; }

    public void Start()
    {
        _ = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeClientStream? pipe = null;
            try
            {
                pipe = new NamedPipeClientStream(".", IpcConstants.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(3000, ct);

                lock (_pipeRefLock)
                {
                    _activePipe = pipe;
                }
                IsConnected = true;
                LastError = null;
                ConnectionChanged?.Invoke(true);

                // Send TrayHello concurrently so we enter ReadLineAsync immediately (prevents full-duplex deadlock).
                _ = SendAsync(IpcMessageTypes.TrayHello, new TrayHelloPayload(0, Environment.UserName), ct);

                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                while (pipe.IsConnected && !ct.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(ct);
                    if (line is null) break;

                    var env = JsonSerializer.Deserialize<IpcEnvelope>(line);
                    if (env is null) continue;

                    if (env.Type == IpcMessageTypes.TrayState)
                    {
                        var state = JsonSerializer.Deserialize<TrayStatePayload>(env.PayloadJson);
                        if (state is not null) StateReceived?.Invoke(state);
                    }
                    else if (env.Type == IpcMessageTypes.Toast)
                    {
                        var toast = JsonSerializer.Deserialize<ToastPayload>(env.PayloadJson);
                        if (toast is not null) ToastReceived?.Invoke(toast);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                IsConnected = false;
                LastError = ex.Message;
                ConnectionChanged?.Invoke(false);
                try { await Task.Delay(1500, ct); } catch (OperationCanceledException) { break; }
            }
            finally
            {
                lock (_pipeRefLock)
                {
                    _activePipe = null;
                }
                IsConnected = false;
                ConnectionChanged?.Invoke(false);
                if (pipe is not null)
                {
                    try { pipe.Dispose(); } catch { }
                }
            }
        }
    }

    public async Task SendAsync<T>(string type, T payload, CancellationToken ct = default)
    {
        NamedPipeClientStream? pipe;
        lock (_pipeRefLock)
        {
            pipe = _activePipe;
        }
        if (pipe is null || !pipe.IsConnected) return;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));

        var lockAcquired = false;
        try
        {
            await _writeLock.WaitAsync(timeoutCts.Token);
            lockAcquired = true;

            if (!pipe.IsConnected) return;

            var env = new IpcEnvelope(type, JsonSerializer.Serialize(payload));
            var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(env) + "\n");
            // Write directly without FlushAsync() to avoid FlushFileBuffers deadlocks on Windows Named Pipes.
            await pipe.WriteAsync(jsonBytes, timeoutCts.Token);
        }
        catch
        {
        }
        finally
        {
            if (lockAcquired)
            {
                try { _writeLock.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _writeLock.Dispose(); } catch { }
        _cts.Dispose();
    }
}
