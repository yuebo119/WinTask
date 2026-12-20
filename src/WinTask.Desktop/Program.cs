using System;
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
    public static int Main(string[] args)
    {
        bool preferGpu = Array.IndexOf(args, "--software") < 0;
        return AwAppBuilder.Create()
            .UsePlatformDetect()
            .UseGpuRenderer(preferGpu)
            .UseDefaultTextEngine()
            .Run<WinTaskApp>(args);
    }
}

public sealed class WinTaskApp : Application
{
    private static Bitmap? s_icon;

    public override void Initialize() => ShadcnTheme.Register();

    public override void OnFrameworkInitializationCompleted()
    {
        switch (Lifetime)
        {
            case DesktopApplicationLifetime desktop:
                desktop.MainWindow = new Window(CreateWindowOptions())
                {
                    Content = new ShellPage(),
                };
                break;
            case SingleViewApplicationLifetime singleView:
                singleView.MainView = new ShellPage();
                break;
        }
    }

    private static WindowOptions CreateWindowOptions()
    {
        s_icon ??= LoadIcon();
        return new WindowOptions
        {
            Title = "WinTask",
            Size = new Size(1240, 800),
            MinWidth = 960,
            MinHeight = 600,
            Backdrop = WindowBackdrop.Mica,
            Decorations = WindowDecorations.None,
            Icon = s_icon,
        };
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
