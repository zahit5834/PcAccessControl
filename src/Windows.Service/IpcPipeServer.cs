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
        public Guid Id { get; } = Guid.NewGuid();
        public NamedPipeServerStream Pipe { get; }
        public StreamWriter Writer { get; }
        public SemaphoreSlim WriteLock { get; } = new(1, 1);

        public PipeClient(NamedPipeServerStream pipe)
        {
            Pipe = pipe;
            Writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        }

        public void Dispose()
        {
            WriteLock.Dispose();
            Writer.Dispose();
            Pipe.Dispose();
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
                pipe?.Dispose();
                break;
            }
            catch (Exception ex)
            {
                pipe?.Dispose();
                _logger.LogWarning(ex, "IPC pipe listener error; retrying.");
                await Task.Delay(500, stoppingToken);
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
            await SendToClientAsync(client, IpcMessageTypes.TrayState, _stateManager.GetCurrentTrayPayload(), ct);

            using var reader = new StreamReader(client.Pipe, Encoding.UTF8, leaveOpen: true);
            while (client.Pipe.IsConnected && !ct.IsCancellationRequested)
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
        var json = JsonSerializer.Serialize(env);

        foreach (var kv in _clients)
        {
            var client = kv.Value;
            if (!client.Pipe.IsConnected)
            {
                if (_clients.TryRemove(kv.Key, out var dead))
                {
                    dead.Dispose();
                }
                continue;
            }

            await WriteSerializedToClientAsync(client, json, type, ct);
        }
    }

    private async Task SendToClientAsync<T>(PipeClient client, string type, T payload, CancellationToken ct)
    {
        var env = new IpcEnvelope(type, JsonSerializer.Serialize(payload));
        var json = JsonSerializer.Serialize(env);
        await WriteSerializedToClientAsync(client, json, type, ct);
    }

    private async Task WriteSerializedToClientAsync(PipeClient client, string json, string type, CancellationToken ct)
    {
        try
        {
            await client.WriteLock.WaitAsync(ct);
            try
            {
                if (!client.Pipe.IsConnected)
                {
                    return;
                }
                await client.Writer.WriteLineAsync(json.AsMemory(), ct);
            }
            finally
            {
                client.WriteLock.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to write IPC message {Type} to client {ClientId}", type, client.Id);
            if (_clients.TryRemove(client.Id, out var dead))
            {
                dead.Dispose();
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
