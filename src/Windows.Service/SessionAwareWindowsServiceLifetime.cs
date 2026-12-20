using System.ServiceProcess;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;

namespace PcAccessControl.WindowsService;

public sealed class SessionAwareWindowsServiceLifetime : WindowsServiceLifetime
{
    private readonly SessionStateManager _stateManager;

    public SessionAwareWindowsServiceLifetime(
        IHostEnvironment environment,
        IHostApplicationLifetime applicationLifetime,
        ILoggerFactory loggerFactory,
        IOptions<HostOptions> optionsAccessor,
        IOptions<WindowsServiceLifetimeOptions> windowsServiceOptionsAccessor,
        SessionStateManager stateManager)
        : base(environment, applicationLifetime, loggerFactory, optionsAccessor, windowsServiceOptionsAccessor)
    {
        _stateManager = stateManager;
        CanHandleSessionChangeEvent = true;
    }

    protected override void OnSessionChange(SessionChangeDescription changeDescription)
    {
        base.OnSessionChange(changeDescription);
        _stateManager.OnSessionChange(changeDescription.Reason, changeDescription.SessionId);
    }
}
