using System.Windows.Forms;
using ReliableScheduler.Tray;

namespace ReliableScheduler.Tray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\ReliableScheduler.Tray.ShowDashboard");
        using var mutex = new Mutex(true, @"Local\ReliableScheduler.Tray", out var createdNew);
        if (!createdNew)
        {
            showRequest.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        var app = new TrayAppContext(showRequest);
        if (args.Contains("--dashboard", StringComparer.OrdinalIgnoreCase)) app.OpenDashboard();
        Application.Run(app);
    }
}
