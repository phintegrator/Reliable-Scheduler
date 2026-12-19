using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace ReliableScheduler.Tray;

internal static class UiIcons
{
    private static readonly Assembly Assembly = typeof(UiIcons).Assembly;
    private static readonly Dictionary<string, Image> Cache = new();

    public static Icon AppIcon
    {
        get
        {
            using var stream = Assembly.GetManifestResourceStream("ReliableScheduler.Tray.Assets.App.ico")
                ?? throw new InvalidOperationException("Application icon resource is missing");
            using var icon = new Icon(stream);
            return (Icon)icon.Clone();
        }
    }

    public static Image Get(string name)
    {
        if (Cache.TryGetValue(name, out var image)) return image;
        using var stream = Assembly.GetManifestResourceStream($"ReliableScheduler.Tray.Assets.Icons.{name}.png")
            ?? throw new InvalidOperationException($"Icon resource '{name}' is missing");
        using var source = Image.FromStream(stream);
        image = new Bitmap(source);
        Cache.Add(name, image);
        return image;
    }

    public static void Apply(Button button, string name)
    {
        button.Image = Get(name);
        button.TextImageRelation = TextImageRelation.ImageBeforeText;
        button.ImageAlign = ContentAlignment.MiddleCenter;
    }
}
