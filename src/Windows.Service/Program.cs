using Microsoft.Extensions.Hosting.WindowsServices;
using PcAccessControl.WindowsService;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

var dataDir = builder.Configuration["PcAccessService:DataDirectory"] ?? @"C:\ProgramData\PcAccessControl";
builder.Logging.AddProvider(new FileLoggerProvider(dataDir));

builder.Services.Configure<HostOptions>(opts =>
{
    opts.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
});
builder.Services.Configure<ServiceOptions>(builder.Configuration.GetSection(ServiceOptions.SectionName));
builder.Services.AddSingleton<LocalStateStore>();
builder.Services.AddSingleton<SessionStateManager>();

if (WindowsServiceHelpers.IsWindowsService())
{
    builder.Services.Configure<WindowsServiceLifetimeOptions>(opts =>
    {
        opts.ServiceName = "PcAccessControlService";
    });
    builder.Services.AddSingleton<IHostLifetime, SessionAwareWindowsServiceLifetime>();
}

builder.Services.AddHostedService<IpcPipeServer>();
builder.Services.AddHostedService<BackendConnectionService>();
builder.Services.AddHostedService<TimerAndWatchdogWorker>();

var host = builder.Build();
host.Run();
