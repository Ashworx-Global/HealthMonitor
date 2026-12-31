using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// Keeps the app current: looks for a newer release on GitHub at start-up and every few hours, and installs it by
/// downloading, checking, swapping the files and restarting. A developer build (no release.json beside it) only reports.
/// </summary>
public sealed class UpdateManager
{
    public enum Phase { Idle, Checking, UpToDate, Available, Downloading, Restarting, Failed }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
#if UPDATE_TEST
    // Only in builds made by scripts/test-mac-update.sh: look for releases on a local test server.
    private readonly UpdateService _service = new(Http, apiBase: Environment.GetEnvironmentVariable("HM_UPDATE_API")!);
#else
    private readonly UpdateService _service = new(Http);
#endif
    private readonly string _prefsFile;
    private readonly string _workFolder = Path.Combine(Path.GetTempPath(), "healthmonitor-update");
    private DispatcherTimer? _timer;

    public UpdateManager(string prefsFile)
    {
        _prefsFile = prefsFile;
        Prefs = UpdatePrefs.Load(prefsFile);
        Install = InstallInfo.Load(AppContext.BaseDirectory);
        Version = Install?.Version ?? AppVersion.Current;
    }

    public UpdatePrefs Prefs { get; }
    /// <summary>What this copy is, or null when it is a developer build.</summary>
    public InstallInfo? Install { get; }
    public Version Version { get; }
    public Phase State { get; private set; } = Phase.Idle;
    public ReleaseInfo? Release { get; private set; }
    public double Progress { get; private set; }
    public string? Message { get; private set; }
    public event Action? Changed;

    /// <summary>The platform updates are fetched for.</summary>
    public string Rid => Install?.Rid ?? UpdateService.CurrentRid();
    /// <summary>The new version's download for this platform, to install by hand when this copy cannot update itself. Not for apt, which must do it.</summary>
    public ReleaseAsset? Installer => State == Phase.Available && CannotInstall is not null && Install?.Managed is null ? Release?.InstallerFor(Rid) : null;

    private void Set(Phase phase, string? message = null)
    {
        State = phase; Message = message;
        Dispatcher.UIThread.Post(() => Changed?.Invoke());
    }

    public void SavePrefs() => Prefs.Save(_prefsFile);

    /// <summary>Checks now, then again every six hours while the app is open.</summary>
    public void StartPeriodicChecks()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        _timer.Tick += async (_, _) => { if (State is not (Phase.Downloading or Phase.Restarting)) await CheckAsync(userInitiated: false); };
        _timer.Start();
    }

    /// <summary>Looks for a newer version. A silent check keeps quiet when offline; one you asked for says why it failed.</summary>
    public async Task CheckAsync(bool userInitiated)
    {
        if (State is Phase.Checking or Phase.Downloading or Phase.Restarting) return;
        Set(Phase.Checking, "Checking for updates…");
        try
        {
            var latest = await _service.CheckAsync(Version);
            Prefs.LastChecked = DateTimeOffset.UtcNow; SavePrefs();
            if (latest is null) { Release = null; Set(Phase.UpToDate, $"You have the latest version ({AppVersion.Display(Version)})."); return; }
            Release = latest;
            if (!userInitiated && Prefs.SkippedVersion == AppVersion.Display(latest.Version)) { Set(Phase.UpToDate, $"You have {AppVersion.Display(Version)}. Version {AppVersion.Display(latest.Version)} was skipped."); return; }
            Set(Phase.Available, $"Version {AppVersion.Display(latest.Version)} is available.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (userInitiated) Set(Phase.Failed, $"Could not check for updates: {e.Message}");
            else Set(Phase.Idle);
        }
    }

    /// <summary>Why the update cannot be installed from here, or null when it can.</summary>
    public string? CannotInstall => UpdateService.CannotApply(Install, Release);

    /// <summary>Downloads the new version, checks it, then restarts into it. The old files stay until the app has exited.</summary>
    public async Task InstallAsync()
    {
        if (Release is not { } release || Install is not { } install) return;
        if (CannotInstall is { } reason) { Set(Phase.Failed, reason); return; }
        try
        {
            Progress = 0;
            Set(Phase.Downloading, $"Downloading {AppVersion.Display(release.Version)}…");
            var progress = new Progress<double>(p => { Progress = p; Dispatcher.UIThread.Post(() => Changed?.Invoke()); });
            var staged = await _service.DownloadAsync(release, install, _workFolder, progress);
            Prefs.AttemptedVersion = AppVersion.Display(release.Version); SavePrefs();
            Set(Phase.Restarting, $"Installing {AppVersion.Display(release.Version)} and restarting…");
            UpdateService.LaunchSwap(install, staged, Environment.ProcessId);
            await Task.Delay(400);
            Dispatcher.UIThread.Post(() => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown());
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or InvalidOperationException or TaskCanceledException or UnauthorizedAccessException)
        {
            Set(Phase.Failed, $"The update did not install: {e.Message} The current version is unchanged.");
        }
    }

    /// <summary>At start-up: look for a new version and, if you left automatic updates on, install it straight away while nothing is open.</summary>
    public async Task StartupAsync()
    {
        await CheckAsync(userInitiated: false);
        if (State != Phase.Available || !Prefs.AutoInstall || CannotInstall is not null) return;
        // Trying again by itself could download and restart for ever.
        if (Release is { } r && Prefs.AttemptedVersion == AppVersion.Display(r.Version)) Set(Phase.Available, $"Version {AppVersion.Display(r.Version)} is available, but did not install last time.");
        else await InstallAsync();
    }

    public void Skip()
    {
        if (Release is { } r) { Prefs.SkippedVersion = AppVersion.Display(r.Version); SavePrefs(); }
        Set(Phase.Idle);
    }

    public void OpenReleasePage() => OpenInBrowser(Release?.PageUrl);
    public void OpenInstaller() => OpenInBrowser(Installer?.Url);

    private static void OpenInBrowser(string? url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
    }
}
