using System.Diagnostics;
using Microsoft.Extensions.Options;
using PcAccessControl.Shared;
using PcAccessControl.WindowsService.Native;

namespace PcAccessControl.WindowsService;

public sealed class TimerAndWatchdogWorker : BackgroundService
{
    private readonly ServiceOptions _options;
    private readonly SessionStateManager _stateManager;
    private readonly ILogger<TimerAndWatchdogWorker> _logger;
    private int _watchdogCounter;
    private int _consecutiveLaunchFailures;

    public TimerAndWatchdogWorker(
        IOptions<ServiceOptions> options,
        SessionStateManager stateManager,
        ILogger<TimerAndWatchdogWorker> logger)
    {
        _options = options.Value;
        _stateManager = stateManager;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stateManager.InitializeFromCurrentSession();

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _stateManager.OnTickAsync(stoppingToken);

                _watchdogCounter++;
                if (_watchdogCounter % 5 == 0)
                {
                    CheckTrayAppWatchdog();
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Timer/Watchdog tick error; continuing.");
            }
        }
    }

    private void CheckTrayAppWatchdog()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var active = WtsInterop.GetActiveInteractiveSession();
        if (active is null)
        {
            return;
        }

        if (active.UserName.Equals(_options.BrowserUserName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var trayName = Path.GetFileNameWithoutExtension(_options.TrayAppExePath);
        var runningInSession = Process.GetProcessesByName(trayName)
            .Any(p =>
            {
                try { return (uint)p.SessionId == active.SessionId; }
                catch { return false; }
                finally { p.Dispose(); }
            });

        if (runningInSession)
        {
            _consecutiveLaunchFailures = 0;
            return;
        }

        if (!File.Exists(_options.TrayAppExePath))
        {
            return;
        }

        var launched = WtsInterop.LaunchProcessInSession(active.SessionId, _options.TrayAppExePath);
        if (launched)
        {
            _consecutiveLaunchFailures = 0;
            _logger.LogInformation("Watchdog launched TrayApp in session {SessionId} for {User}",
                active.SessionId, active.UserName);
        }
        else
        {
            _consecutiveLaunchFailures++;
            var snap = _stateManager.GetWatchdogSnapshot();
            if (_consecutiveLaunchFailures >= 3 &&
                snap.State is SessionState.PendingApproval or SessionState.Locked or SessionState.Denied)
            {
                _logger.LogWarning("TrayApp failed to launch while locked; disconnecting session {SessionId} as fail-safe.",
                    active.SessionId);
                WtsInterop.DisconnectSession(active.SessionId);
            }
        }
    }
}
