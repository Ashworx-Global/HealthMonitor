using System.IO;
using Avalonia.Threading;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>Runs the backup chosen in Settings: soon after something arrives, every hour while the app is open, and when asked.</summary>
public sealed class BackupRunner(Func<AppSettings> settings, ArchiveStore archive)
{
    private DispatcherTimer? _hourly, _soon;

    public bool Running { get; private set; }
    public string Message { get; private set; } = "";
    public event Action? Changed;

    public void Start()
    {
        _hourly = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _hourly.Tick += async (_, _) => { if (settings().BackupEnabled) await RunAsync(); };
        _hourly.Start();
        _soon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _soon.Tick += async (_, _) => { _soon.Stop(); if (settings().BackupEnabled) await RunAsync(); };
        _soon.Start();
    }

    /// <summary>Something changed: back up once it has been quiet for a moment.</summary>
    public void Soon() { _soon?.Stop(); _soon?.Start(); }

    public async Task RunAsync()
    {
        if (Running) { Soon(); return; }
        if (settings().BackupFolder is not { Length: > 0 } folder) { Set("Choose a backup folder first."); return; }
        Running = true;
        Set("Backing up…");
        try
        {
            var progress = new Progress<string>(text => { if (Running) Set(text); });
            var result = await Task.Run(() => ArchiveBackup.RunAsync(archive.ArchiveRoot, folder, Path.Combine(AppSettings.DefaultFolder, "backup-state.json"), progress));
            Running = false;
            Set($"{DateTime.Now:t}: {result.Copied} file(s) copied, {result.Unchanged} already there, in {result.Destination}."
                + (result.Problems.Count > 0 ? $" {result.Problems.Count} could not be copied, first: {result.Problems[0]}" : ""));
        }
        catch (Exception ex) { Running = false; Set($"The backup failed at {DateTime.Now:t}: {ex.Message}"); }
    }

    private void Set(string message) { Message = message; Changed?.Invoke(); }
}
