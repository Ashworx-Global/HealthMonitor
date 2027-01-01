using Avalonia.Controls;
using Avalonia.Threading;

namespace HealthMonitor.Desktop;

/// <summary>
/// Writes down when the window stopped answering or drawing, and for how long, so that a freeze nobody can repeat leaves a trace.
/// Only times are written, to a small file beside the settings. Nothing is sent anywhere.
/// </summary>
public static class StallLog
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(5), TooLong = TimeSpan.FromSeconds(3);

    public static void Watch(Window window, string file)
    {
        var stopped = new ManualResetEventSlim();
        window.Closed += (_, _) => stopped.Set();
        new Thread(() =>
        {
            var wasDrawing = true;
            while (!stopped.Wait(Every))
            {
                var asked = DateTime.Now;
                // Not disposed: a very late answer may still set them.
                var (answered, drawn) = (new ManualResetEventSlim(), new ManualResetEventSlim());
                Dispatcher.UIThread.Post(() =>
                {
                    answered.Set();
                    if (window.IsVisible && window.WindowState != WindowState.Minimized) window.RequestAnimationFrame(_ => drawn.Set()); else drawn.Set();
                }, DispatcherPriority.Input);
                if (!answered.Wait(TooLong))
                {
                    Write(file, $"{asked:yyyy-MM-dd HH:mm:ss} the window stopped answering");
                    while (!answered.Wait(TimeSpan.FromSeconds(1))) if (stopped.IsSet) return;
                    Write(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} it answered again after {(DateTime.Now - asked).TotalSeconds:0} s");
                }
                var draws = drawn.Wait(TooLong);
                if (draws != wasDrawing) Write(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} the window {(draws ? "draws again" : "answers but stopped drawing")}");
                wasDrawing = draws;
            }
        }) { IsBackground = true, Name = "Stall log" }.Start();
    }

    private static void Write(string file, string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (new FileInfo(file) is { Exists: true, Length: > 100_000 }) File.Delete(file);
            File.AppendAllText(file, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // never make a stall worse
    }
}
