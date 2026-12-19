using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;

namespace ReliableScheduler.Tray;

internal static class ClientRuntime
{
    public static string PipeName { get; private set; } = "ReliableSchedulerAgent";
    public static bool Standalone { get; private set; }
    public static string StateDirectory { get; private set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReliableSchedulerAgent", "local");

    public static bool Prepare(string[] args)
    {
        try
        {
            using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ReliableSchedulerAgent");
            var explicitPipe = Environment.GetEnvironmentVariable("RELIABLE_SCHEDULER_PIPE");
            Standalone = service is null || args.Contains("--standalone") || !string.IsNullOrEmpty(explicitPipe);
            using var identity = WindowsIdentity.GetCurrent();
            if (!Standalone)
            {
                StateDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ReliableSchedulerAgent", "state");
                if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                {
                    var elevated = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
                    foreach (var argument in args) elevated.ArgumentList.Add(argument);
                    Process.Start(elevated);
                    return false;
                }
                return true;
            }
            PipeName = explicitPipe ?? "ReliableSchedulerAgent-" + identity.User!.Value;
            var customState = Environment.GetEnvironmentVariable("RELIABLE_SCHEDULER_STATE");
            if (!string.IsNullOrEmpty(customState)) StateDirectory = Path.GetFullPath(customState);
            try { new IpcClient().Ping(); return true; }
            catch (Exception) { }
            StartWorker();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not start the Rust scheduler client: {ex.Message}", "Reliable Scheduler", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    public static void StartWorker()
    {
        if (!Standalone) { ControlService("start"); return; }
        var binary = Path.Combine(AppContext.BaseDirectory, "reliable-scheduler-agent.exe");
        if (!File.Exists(binary))
            throw new FileNotFoundException("Rust execution agent is missing. Keep reliable-scheduler-agent.exe beside the desktop executable.", binary);
        Directory.CreateDirectory(StateDirectory);
        var start = new ProcessStartInfo(binary) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--local");
        start.ArgumentList.Add("--state-dir");
        start.ArgumentList.Add(StateDirectory);
        start.Environment["RELIABLE_SCHEDULER_PIPE"] = PipeName;
        Process.Start(start)?.Dispose();
    }

    public static void StopWorker()
    {
        if (Standalone) new IpcClient().StopStandaloneWorker();
        else ControlService("stop");
    }

    private static void ControlService(string action)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        start.ArgumentList.Add(action);
        start.ArgumentList.Add("ReliableSchedulerAgent");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not invoke Windows Service Control Manager");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(output.Trim());
    }

    public static string LogDirectory => Standalone ? Path.Combine(StateDirectory, "logs") :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ReliableSchedulerAgent", "logs");
}
