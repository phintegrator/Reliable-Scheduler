using Microsoft.Win32;

namespace ReliableScheduler.Tray;

/// <summary>Tray preferences in HKCU (autostart Run key + notification mute).</summary>
internal static class Settings
{
    private const string AppKey = @"Software\ReliableScheduler";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "ReliableSchedulerTray";

    public static bool NotificationsMuted
    {
        get => Read(AppKey, "NotificationsMuted") == "1";
        set => Write(AppKey, "NotificationsMuted", value ? "1" : "0");
    }

    public static bool TrayAutostart
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValueName) is string;
        }
    }

    public static void SetTrayAutostart(bool enabled, string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            key.SetValue(RunValueName, $"\"{exePath}\" --tray");
        }
        else if (key.GetValue(RunValueName) is not null)
        {
            key.DeleteValue(RunValueName);
        }
    }

    private static string? Read(string keyPath, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        return key?.GetValue(name) as string;
    }

    private static void Write(string keyPath, string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue(name, value);
    }
}
