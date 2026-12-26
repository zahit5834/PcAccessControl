using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using PcAccessControl.Shared;

namespace PcAccessControl.WindowsService;

public sealed class IpcPipeServer : BackgroundService
{
    private sealed class PipeClient : IDisposable
    {
        private int _disposed;
        public Guid Id { get; } = Guid.NewGuid();
        public NamedPipeServerStream Pipe { get; }
        public SemaphoreSlim WriteLock { get; } = new(1, 1);
        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public PipeClient(NamedPipeServerStream pipe)
        {
            Pipe = pipe;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try { Pipe.Dispose(); } catch { }
            try { WriteLock.Dispose(); } catch { }
        }
    }

    private readonly SessionStateManager _stateManager;
    private readonly ILogger<IpcPipeServer> _logger;
    private readonly ConcurrentDictionary<Guid, PipeClient> _clients = new();

    public IpcPipeServer(SessionStateManager stateManager, ILogger<IpcPipeServer> logger)
    {
        _stateManager = stateManager;
        _logger = logger;
        _stateManager.SetIpcNotifier(SendStateAsync, SendToastAsync);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = CreateSecurePipe();
                await pipe.WaitForConnectionAsync(stoppingToken);

                var client = new PipeClient(pipe);
                pipe = null; // Ownership transferred to PipeClient
                _clients[client.Id] = client;
                _logger.LogInformation("IPC client connected: {ClientId} (total={Count})", client.Id, _clients.Count);

                _ = HandleClientAsync(client, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                try { pipe?.Dispose(); } catch { }
                break;
            }
            catch (Exception ex)
            {
                try { pipe?.Dispose(); } catch { }
                _logger.LogWarning(ex, "IPC pipe listener error; retrying.");
                try { await Task.Delay(500, stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }

        foreach (var kv in _clients)
        {
            if (_clients.TryRemove(kv.Key, out var client))
            {
                client.Dispose();
            }
        }
    }

    private async Task HandleClientAsync(PipeClient client, CancellationToken ct)
    {
        try
        {
            // Fire initial state without blocking entry into the pipe read loop (prevents full-duplex deadlock).
            _ = SendToClientAsync(client, IpcMessageTypes.TrayState, _stateManager.GetCurrentTrayPayload(), ct);

            using var reader = new StreamReader(client.Pipe, Encoding.UTF8, leaveOpen: true);
            while (client.Pipe.IsConnected && !ct.IsCancellationRequested && !client.IsDisposed)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null)
                {
                    break;
                }

                await HandleClientLineAsync(client, line, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "IPC pipe client {ClientId} disconnected with error.", client.Id);
        }
        finally
        {
            if (_clients.TryRemove(client.Id, out var removed))
            {
                _logger.LogInformation("IPC client disconnected: {ClientId} (remaining={Count})", client.Id, _clients.Count);
                removed.Dispose();
            }
        }
    }

    private async Task HandleClientLineAsync(PipeClient client, string line, CancellationToken ct)
    {
        var envelope = JsonSerializer.Deserialize<IpcEnvelope>(line);
        if (envelope is null) return;

        switch (envelope.Type)
        {
            case IpcMessageTypes.TrayHello:
                await SendToClientAsync(client, IpcMessageTypes.TrayState, _stateManager.GetCurrentTrayPayload(), ct);
                break;

            case IpcMessageTypes.TrayTimeExtension:
                var req = JsonSerializer.Deserialize<TrayTimeExtensionPayload>(envelope.PayloadJson);
                if (req is not null)
                {
                    await _stateManager.HandleUserTimeExtensionRequestAsync(req.RequestedMinutes, req.Note, ct);
                }
                break;

            case IpcMessageTypes.TrayResendApproval:
                await _stateManager.ResendPendingApprovalAsync(ct);
                break;

            case IpcMessageTypes.TraySignOut:
                _stateManager.SignOutActiveSession();
                break;
        }
    }

    public Task SendStateAsync(TrayStatePayload payload, CancellationToken ct = default)
        => BroadcastEnvelopeAsync(IpcMessageTypes.TrayState, payload, ct);

    public Task SendToastAsync(ToastPayload payload, CancellationToken ct = default)
        => BroadcastEnvelopeAsync(IpcMessageTypes.Toast, payload, ct);

    private async Task BroadcastEnvelopeAsync<T>(string type, T payload, CancellationToken ct)
    {
        if (_clients.IsEmpty)
        {
            return;
        }

        var env = new IpcEnvelope(type, JsonSerializer.Serialize(payload));
        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(env) + "\n");

        foreach (var kv in _clients)
        {
            var client = kv.Value;
            if (client.IsDisposed || !client.Pipe.IsConnected)
            {
                if (_clients.TryRemove(kv.Key, out var dead))
                {
                    dead.Dispose();
                }
                continue;
            }

            await WriteSerializedToClientAsync(client, jsonBytes, type, ct);
        }
    }

    private async Task SendToClientAsync<T>(PipeClient client, string type, T payload, CancellationToken ct)
    {
        var env = new IpcEnvelope(type, JsonSerializer.Serialize(payload));
        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(env) + "\n");
        await WriteSerializedToClientAsync(client, jsonBytes, type, ct);
    }

    private async Task WriteSerializedToClientAsync(PipeClient client, byte[] jsonBytes, string type, CancellationToken ct)
    {
        if (client.IsDisposed)
        {
            return;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));

        var lockAcquired = false;
        try
        {
            await client.WriteLock.WaitAsync(timeoutCts.Token);
            lockAcquired = true;

            if (client.IsDisposed || !client.Pipe.IsConnected)
            {
                return;
            }

            // Do NOT call Pipe.FlushAsync() on Windows NamedPipeServerStream:
            // FlushFileBuffers blocks until the remote client reads all bytes (deadlock risk).
            await client.Pipe.WriteAsync(jsonBytes, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("IPC write timed out for client {ClientId} ({Type}); dropping client.", client.Id, type);
            if (_clients.TryRemove(client.Id, out var hung))
            {
                hung.Dispose();
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to write IPC message {Type} to client {ClientId}", type, client.Id);
            if (_clients.TryRemove(client.Id, out var dead))
            {
                dead.Dispose();
            }
        }
        finally
        {
            if (lockAcquired)
            {
                try { client.WriteLock.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    private static NamedPipeServerStream CreateSecurePipe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new NamedPipeServerStream(
                IpcConstants.PipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
        }

        var ps = new PipeSecurity();
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance | PipeAccessRights.Synchronize,
            AccessControlType.Allow));
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance | PipeAccessRights.Synchronize,
            AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            IpcConstants.PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            0,
            0,
            ps);
    }
}
