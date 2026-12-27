using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Options;
using PcAccessControl.Shared;

namespace PcAccessControl.WindowsService;

public sealed class BackendConnectionService : BackgroundService
{
    private readonly ServiceOptions _options;
    private readonly SessionStateManager _stateManager;
    private readonly ILogger<BackendConnectionService> _logger;
    private readonly HttpClient _httpClient = new();

    private HubConnection? _hubConnection;
    private string? _accessToken;
    private DateTimeOffset _tokenExpiresAt = DateTimeOffset.MinValue;

    public BackendConnectionService(
        IOptions<ServiceOptions> options,
        SessionStateManager stateManager,
        ILogger<BackendConnectionService> logger)
    {
        _options = options.Value;
        _stateManager = stateManager;
        _logger = logger;

        _stateManager.SetBackendCallbacks(
            SendLoginApprovalRequestAsync,
            SendTimeExtensionRequestAsync,
            SendHeartbeatAsync,
            SendShutdownNotificationAsync);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EnsureAuthenticatedAsync(stoppingToken);
                await ConnectHubAsync(stoppingToken);
                _stateManager.SetBackendConnected(true);
                await SendHeartbeatAsync(_stateManager.GetHeartbeatDto());

                while (_hubConnection?.State == HubConnectionState.Connected && !stoppingToken.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    if (DateTimeOffset.UtcNow >= _tokenExpiresAt.AddMinutes(-10))
                    {
                        await EnsureAuthenticatedAsync(stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _stateManager.SetBackendConnected(false);
                _logger.LogWarning(ex, "Backend connection error; retrying in 5 seconds...");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task EnsureAuthenticatedAsync(CancellationToken ct)
    {
        if (_accessToken is not null && DateTimeOffset.UtcNow < _tokenExpiresAt.AddMinutes(-10))
        {
            return;
        }

        var reqUri = $"{_options.ServerUrl.TrimEnd('/')}/api/auth/agent/token";
        using var req = new HttpRequestMessage(HttpMethod.Post, reqUri);
        req.Headers.TryAddWithoutValidation("X-Api-Key", _options.ApiKey);
        req.Content = JsonContent.Create(new AgentAuthRequest(
            _options.PcId,
            Environment.MachineName,
            _options.AgentSecret));

        using var resp = await _httpClient.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        var auth = await resp.Content.ReadFromJsonAsync<AgentAuthResponse>(cancellationToken: ct)
                   ?? throw new InvalidOperationException("Empty AgentAuthResponse");
        _accessToken = auth.AccessToken;
        _tokenExpiresAt = auth.ExpiresAtUtc;
        _logger.LogInformation("Authenticated Windows Agent against {ServerUrl}", _options.ServerUrl);
    }

    private async Task ConnectHubAsync(CancellationToken ct)
    {
        if (_hubConnection is not null)
        {
            await _hubConnection.DisposeAsync();
        }

        _hubConnection = new HubConnectionBuilder()
            .WithUrl(_options.HubUrl, opts =>
            {
                opts.Headers["X-Api-Key"] = _options.ApiKey;
                opts.AccessTokenProvider = () => Task.FromResult(_accessToken);
            })
            .WithAutomaticReconnect(new[]
            {
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(10),
                TimeSpan.FromSeconds(30)
            })
            .Build();

        _hubConnection.Closed += ex =>
        {
            _stateManager.SetBackendConnected(false);
            _logger.LogWarning(ex, "SignalR Hub disconnected.");
            return Task.CompletedTask;
        };

        _hubConnection.Reconnected += async _ =>
        {
            _stateManager.SetBackendConnected(true);
            await SendHeartbeatAsync(_stateManager.GetHeartbeatDto());
        };

        _hubConnection.On<SessionGrantCommand>(HubEvents.GrantSession, cmd => _stateManager.ApplyGrantSessionAsync(cmd));
        _hubConnection.On<SessionGrantCommand>(HubEvents.AddTime, cmd => _stateManager.ApplyGrantSessionAsync(cmd));
        _hubConnection.On<SessionDenyCommand>(HubEvents.DenySession, cmd => _stateManager.ApplyDenySessionAsync(cmd));
        _hubConnection.On<AdjustTimeCommand>(HubEvents.AdjustTime, cmd => _stateManager.ApplyAdjustTimeAsync(cmd));
        _hubConnection.On<SetRemainingTimeCommand>(HubEvents.SetRemainingTime, cmd => _stateManager.ApplySetRemainingTimeAsync(cmd));
        _hubConnection.On<UnlimitedModeCommand>(HubEvents.SetUnlimitedMode, cmd => _stateManager.ApplyUnlimitedModeAsync(cmd));
        _hubConnection.On<List<ScheduleRuleDto>>(HubEvents.RulesUpdated, rules => _stateManager.ApplyUpdatedRules(rules));
        _hubConnection.On<string>(HubEvents.ForceLock, reason => _stateManager.ApplyForceLockAsync(reason));
        _hubConnection.On<string>(HubEvents.ForceShutdown, reason => _stateManager.ApplyForceShutdownAsync(reason));

        await _hubConnection.StartAsync(ct);
        _logger.LogInformation("Connected to SignalR Hub at {HubUrl}", _options.HubUrl);
    }

    private async Task SendHeartbeatAsync(AgentHeartbeatDto dto)
    {
        if (_hubConnection?.State == HubConnectionState.Connected)
        {
            try
            {
                await _hubConnection.InvokeAsync(HubEvents.ReportAgentState, dto);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to invoke ReportAgentState");
            }
        }
    }

    private async Task SendLoginApprovalRequestAsync(LoginApprovalRequestDto dto)
    {
        if (_hubConnection?.State == HubConnectionState.Connected)
        {
            try
            {
                await _hubConnection.InvokeAsync(HubEvents.RequestLoginApproval, dto);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to invoke RequestLoginApproval");
            }
        }
    }

    private async Task SendTimeExtensionRequestAsync(TimeExtensionRequestDto dto)
    {
        if (_hubConnection?.State == HubConnectionState.Connected)
        {
            try
            {
                await _hubConnection.InvokeAsync(HubEvents.RequestTimeExtension, dto);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to invoke RequestTimeExtension");
            }
        }
    }

    private async Task SendShutdownNotificationAsync(string userName, string reason)
    {
        if (_hubConnection?.State == HubConnectionState.Connected)
        {
            try
            {
                await _hubConnection.InvokeAsync(HubEvents.NotifyShutdownInitiated, userName, reason);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to invoke NotifyShutdownInitiated");
            }
        }
    }
}
