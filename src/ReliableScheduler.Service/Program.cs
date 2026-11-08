using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ReliableScheduler.Service;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options => options.ServiceName = "ReliableScheduler");
// IPC or any other hosted-service failure must never take the scheduler down.
builder.Services.Configure<HostOptions>(options =>
    options.BackgroundServiceExceptionBehavior = Microsoft.Extensions.Hosting.BackgroundServiceExceptionBehavior.Ignore);
builder.Logging.AddProvider(new FileLoggerProvider());

builder.Services.AddSingleton<SqliteStore>();
builder.Services.AddSingleton<SchedulerState>();
builder.Services.AddSingleton<RunLauncher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RunLauncher>());

// Registration order = startup order: reconcile first, then tick, then accept IPC clients.
builder.Services.AddHostedService<RecoveryService>();
builder.Services.AddHostedService<SchedulerLoop>();
builder.Services.AddHostedService<IpcServer>();

var host = builder.Build();
host.Run();
