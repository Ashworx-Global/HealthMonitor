using Avalonia;
using System;
using HealthMonitor.Core;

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
        // Claude Desktop starts the app this way to read daily totals. No window, and nothing but the protocol on standard output.
        if (args.Contains(ClaudeServer.Argument))
        {
            var version = AppVersion.Display(InstallInfo.Load(AppContext.BaseDirectory)?.Version ?? AppVersion.Current);
            var utf8 = new System.Text.UTF8Encoding(false);
            using var input = new System.IO.StreamReader(Console.OpenStandardInput(), utf8);
            using var output = new System.IO.StreamWriter(Console.OpenStandardOutput(), utf8) { NewLine = "\n" };
            ClaudeServer.RunAsync(input, output, () => new ArchiveStore(AppSettings.Load().ArchiveRoot), version).GetAwaiter().GetResult();
            return;
        }
        if (SingleInstance.HandOver()) return;
        SingleInstance.Listen();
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
