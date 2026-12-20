using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using PcAccessControl.Shared;

namespace PcAccessControl.WindowsService;

public sealed class IpcPipeServer : BackgroundService
{
    private readonly SessionStateManager _stateManager;
    private readonly ILogger<IpcPipeServer> _logger;
    private readonly object _clientLock = new();
    private StreamWriter? _activeWriter;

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

                var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
                lock (_clientLock)
                {
                    _activeWriter = writer;
                }

                await SendStateAsync(_stateManager.GetCurrentTrayPayload(), stoppingToken);

                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                while (pipe.IsConnected && !stoppingToken.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(stoppingToken);
                    if (line is null)
                    {
                        break;
                    }

                    await HandleClientLineAsync(line, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "IPC pipe client loop error; restarting listener.");
                await Task.Delay(500, stoppingToken);
            }
            finally
            {
                lock (_clientLock)
                {
                    _activeWriter = null;
                }
                if (pipe is not null)
                {
                    await pipe.DisposeAsync();
                }
            }
        }
    }

    private async Task HandleClientLineAsync(string line, CancellationToken ct)
    {
        var envelope = JsonSerializer.Deserialize<IpcEnvelope>(line);
        if (envelope is null) return;

        switch (envelope.Type)
        {
            case IpcMessageTypes.TrayHello:
                await SendStateAsync(_stateManager.GetCurrentTrayPayload(), ct);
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

    public async Task SendStateAsync(TrayStatePayload payload, CancellationToken ct = default)
    {
        await SendEnvelopeAsync(IpcMessageTypes.TrayState, payload, ct);
    }

    public async Task SendToastAsync(ToastPayload payload, CancellationToken ct = default)
    {
        await SendEnvelopeAsync(IpcMessageTypes.Toast, payload, ct);
    }

    private async Task SendEnvelopeAsync<T>(string type, T payload, CancellationToken ct)
    {
        StreamWriter? writer;
        lock (_clientLock)
        {
            writer = _activeWriter;
        }

        if (writer is null)
        {
            return;
        }

        try
        {
            var env = new IpcEnvelope(type, JsonSerializer.Serialize(payload));
            var json = JsonSerializer.Serialize(env);
            await writer.WriteLineAsync(json.AsMemory(), ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to write IPC message {Type}", type);
        }
    }

    private static NamedPipeServerStream CreateSecurePipe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new NamedPipeServerStream(IpcConstants.PipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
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
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            IpcConstants.PipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            0,
            0,
            ps);
    }
}
