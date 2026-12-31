using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>Opening the app while a copy is running (perhaps only in the tray) shows that copy, instead of a second one that would compete for the phone's connection.</summary>
internal static class SingleInstance
{
    // One per user and data folder: tests run with a data folder of their own.
    private static readonly string Name = "healthmonitor-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Environment.UserName}|{AppSettings.DefaultFolder}")))[..12];

    public static event Action? ShowRequested;

    /// <summary>True when a running copy has been asked to show itself, so this one should end.</summary>
    public static bool HandOver()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(300);
            pipe.WriteByte(1);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Listens for later copies until the app ends.</summary>
    public static void Listen() => _ = Task.Run(async () =>
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(Name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                if (pipe.ReadByte() == 1) ShowRequested?.Invoke();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(TimeSpan.FromSeconds(5)); }
        }
    });
}
