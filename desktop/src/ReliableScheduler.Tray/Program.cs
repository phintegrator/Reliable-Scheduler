using System.Windows.Forms;
using ReliableScheduler.Tray;

namespace ReliableScheduler.Tray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (!ClientRuntime.Prepare(args)) return;
        var instance = @"Local\ReliableScheduler.Tray." + ClientRuntime.PipeName;
        using var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, instance + ".ShowDashboard");
        using var mutex = new Mutex(true, instance, out var createdNew);
        if (!createdNew)
        {
            showRequest.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        var app = new TrayAppContext(showRequest);
        if (!args.Contains("--tray", StringComparer.OrdinalIgnoreCase)) app.OpenDashboard();
        Application.Run(app);
    }
}
