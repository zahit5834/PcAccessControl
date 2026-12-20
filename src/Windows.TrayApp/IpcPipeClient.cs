using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using PcAccessControl.Shared;

namespace PcAccessControl.TrayApp;

public sealed class IpcPipeClient : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly object _writeLock = new();
    private StreamWriter? _writer;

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

                var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                lock (_writeLock)
                {
                    _writer = writer;
                }
                IsConnected = true;
                LastError = null;
                ConnectionChanged?.Invoke(true);

                await SendAsync(IpcMessageTypes.TrayHello, new TrayHelloPayload(0, Environment.UserName), ct);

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
                await Task.Delay(1500, ct).ContinueWith(_ => { });
            }
            finally
            {
                lock (_writeLock)
                {
                    _writer = null;
                }
                IsConnected = false;
                ConnectionChanged?.Invoke(false);
                if (pipe is not null)
                {
                    await pipe.DisposeAsync();
                }
            }
        }
    }

    public async Task SendAsync<T>(string type, T payload, CancellationToken ct = default)
    {
        StreamWriter? writer;
        lock (_writeLock)
        {
            writer = _writer;
        }
        if (writer is null) return;

        try
        {
            var env = new IpcEnvelope(type, JsonSerializer.Serialize(payload));
            var json = JsonSerializer.Serialize(env);
            await writer.WriteLineAsync(json.AsMemory(), ct);
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
