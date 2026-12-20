using System.IO;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.Shadcn;
using AwAUI.UI;
using WinTask.UI;

namespace WinTask.Desktop;

public static class Program
{
    public static int Main(string[] args) =>
        AwAppBuilder.Create()
            .UseShadcnTheme()
            .Run<WinTaskApp>(args);
}

public sealed class WinTaskApp : Application
{
    private static Bitmap? s_icon;

    protected override Node? CreateMainView() => new ShellPage();

    protected override void ConfigureMainWindow(WindowOptions options)
    {
        s_icon ??= LoadIcon();
        options.Title = "WinTask";
        options.Size = new Size(1240, 800);
        options.MinWidth = 960;
        options.MinHeight = 600;
        options.Backdrop = WindowBackdrop.Mica;
        options.Decorations = WindowDecorations.None;
        options.Icon = s_icon;
    }

    private static Bitmap? LoadIcon()
    {
        using Stream? stream = typeof(WinTaskApp).Assembly.GetManifestResourceStream("WinTask.Desktop.wintask-icon.png");
        if (stream is null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return PngCodec.Decode(buffer.ToArray());
    }
}
