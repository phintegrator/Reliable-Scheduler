using Microsoft.Extensions.Hosting;
using ReliableScheduler.Core;

namespace ReliableScheduler.Service;

/// <summary>Shared in-process state visible to the tick loop and the IPC layer.</summary>
public sealed class SchedulerState
{
    private readonly bool _isService;

    public SchedulerState()
    {
        _isService = Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService();
        Version = typeof(SchedulerState).Assembly.GetName().Version?.ToString(3) ?? "1.0";
    }

    public string Version { get; }
    public DateTimeOffset StartedUtc { get; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastTickUtc { get; set; }
    public bool Paused { get; set; }
    public string Mode => _isService ? "Service" : "Console";
}
