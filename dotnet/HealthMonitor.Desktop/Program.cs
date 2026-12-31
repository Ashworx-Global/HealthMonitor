using Avalonia;
using System;

namespace HealthMonitor.Desktop;

class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
#if UPDATE_TEST
        // Only in builds made by scripts/test-mac-update.sh: never open anyone's real data.
        var data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!System.IO.File.Exists(System.IO.Path.Combine(data, "hm-test-home")))
        {
            Console.Error.WriteLine($"Refusing to start: {data} is not the test's data folder.");
            Environment.Exit(3);
        }
#endif
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
