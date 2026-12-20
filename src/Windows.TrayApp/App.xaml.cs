using System.Threading;
using System.Windows;
using PcAccessControl.Shared;

namespace PcAccessControl.TrayApp;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private IpcPipeClient? _pipeClient;
    private TrayIconManager? _trayIcon;
    private StatusWindow? _statusWindow;
    private RequestTimeWindow? _requestWindow;
    private LockOverlayWindow? _lockOverlay;
    private TrayStatePayload? _latestState;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, $"Local\\PcAccessControl_TrayApp_{Environment.UserName}", out var createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        _pipeClient = new IpcPipeClient();
        _trayIcon = new TrayIconManager();

        _requestWindow = new RequestTimeWindow(
            async (mins, note) =>
            {
                await _pipeClient.SendAsync(IpcMessageTypes.TrayTimeExtension, new TrayTimeExtensionPayload(mins, note));
            },
            () => _pipeClient.IsConnected);

        _statusWindow = new StatusWindow(() =>
        {
            _requestWindow.Show();
            _requestWindow.Activate();
        });

        _lockOverlay = new LockOverlayWindow(
            () => _pipeClient.SendAsync(IpcMessageTypes.TrayResendApproval, new TrayResendApprovalPayload("Kullanıcı yeniden onay istedi")),
            () => _pipeClient.SendAsync(IpcMessageTypes.TraySignOut, new TraySignOutPayload("Kullanıcı oturumu kapattı")));

        _trayIcon.ShowStatusRequested += () => Dispatcher.Invoke(() =>
        {
            if (_latestState is not null && _pipeClient.IsConnected)
            {
                _statusWindow.UpdateState(_latestState);
            }
            else
            {
                _statusWindow.SetServiceDisconnected(_pipeClient.LastError);
            }
            _statusWindow.Show();
            _statusWindow.Activate();
        });

        _trayIcon.RequestTimeRequested += () => Dispatcher.Invoke(() =>
        {
            _requestWindow.Show();
            _requestWindow.Activate();
        });

        _pipeClient.ConnectionChanged += connected => Dispatcher.Invoke(() =>
        {
            if (!connected)
            {
                _statusWindow.SetServiceDisconnected(_pipeClient.LastError);
            }
        });

        _pipeClient.StateReceived += state => Dispatcher.Invoke(() =>
        {
            _latestState = state;
            _trayIcon.UpdateTooltip(state);
            _statusWindow.UpdateState(state);
            _lockOverlay.UpdateAndSyncVisibility(state);
        });

        _pipeClient.ToastReceived += toast => Dispatcher.Invoke(() =>
        {
            ToastNotificationService.ShowToast(toast);
        });

        _pipeClient.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _lockOverlay?.ForceAllowClose();
        _trayIcon?.Dispose();
        _pipeClient?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
