using System.IO;
using Avalonia.Controls;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>The window: a calendar (<see cref="SidebarView"/>) beside the day being looked at (<see cref="DashboardView"/>).</summary>
public partial class MainWindow : Window
{
    public AppSettings Settings { get; }
    /// <summary>Something wrong with the settings or the archive folder that you should know about, or null.</summary>
    public string? Problem { get; }
    /// <summary>The chosen archive folder is not there, for example on a drive that is not connected.</summary>
    public bool ArchiveMissing { get; }
    public ArchiveStore Archive { get; }
    public HevyKeyStore HevyKey { get; }
    public BackupRunner Backup { get; }
    public CompanionServer Companion { get; }
    public UpdateManager Updates { get; }
    public DateOnly? SelectedDay { get; private set; }

    private readonly SidebarView _sidebar;
    private readonly DashboardView _dashboard;

    public MainWindow()
    {
        InitializeComponent();
        // Beside the archive, not in it, so that settings and keys are not copied to cloud storage with it.
        var data = AppSettings.DefaultFolder;
        try { Settings = AppSettings.Load(); }
        catch (InvalidDataException ex)
        {
            // Keep the damaged file for a look, and say so: the archive folder may have been chosen in it.
            File.Copy(Path.Combine(data, "settings.json"), Path.Combine(data, "settings.json.damaged"), overwrite: true);
            Settings = new AppSettings(); Problem = ex.Message + " Default settings are in use until then.";
        }
        Palette.Use(Avalonia.Application.Current!, Settings.Theme);
        Archive = new ArchiveStore(Settings.ArchiveRoot);
        if (Settings.ArchiveFolder is { Length: > 0 } chosen && !Directory.Exists(chosen))
        { ArchiveMissing = true; Problem = $"The archive folder {chosen} is not available. Connect its drive and start Health Monitor again, or choose another folder in Settings. Nothing is imported until then."; }
        HevyKey = new HevyKeyStore(data, Archive.ArchiveRoot);
        if (!ArchiveMissing) HevyKey.MoveOutOfArchive();
        Backup = new BackupRunner(() => Settings, Archive);
        Companion = new CompanionServer(Archive, stateFile: Path.Combine(data, "companion.json"));
        PhoneSync.Register(Companion, Archive, () => Task.FromResult(Settings.Zone));
        // The phone app bundled with this install is offered to paired phones when they sync.
        Companion.ApkProvider = () => BundledApk.Find(InstallInfo.SharedFolder(AppContext.BaseDirectory));
        Updates = new UpdateManager(Path.Combine(data, "update-settings.json"));

        _sidebar = new SidebarView(this);
        _dashboard = new DashboardView(this);
        SidebarHost.Content = _sidebar;
        ContentHost.Content = _dashboard;
        Closing += (_, e) =>
        {
            _dashboard.FlushJournalBlocking();
            // Only the window's own close button hides it. Quit, an update's restart and logging out all end the app.
            if (!Settings.KeepRunning || e.CloseReason is not (WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)) return;
            e.Cancel = true;
            Hide();
        };
        Opened += (_, _) => StartInBackground();
        Activated += async (_, _) => await _dashboard.LookForChangesAsync(cameBack: true);
        StallLog.Watch(this, Path.Combine(data, "stalls.log"));
        Palette.Changed += RefreshAll; // charts already drawn have the old colours
        RefreshAll();
    }

    private bool _started;

    /// <summary>What runs whether or not the window is shown: updates and backups. Once.</summary>
    public async void StartInBackground()
    {
        if (_started) return;
        _started = true;
        if (!ArchiveMissing) Backup.Start();
        Updates.StartPeriodicChecks();
        await Updates.StartupAsync();
    }

    public void SaveSettings() => Settings.Save();

    /// <summary>The program to start from outside: the Mac app's own starter, which picks the right processor, or this program.</summary>
    public string ProgramPath => Updates.Install is { IsAppBundle: true } app ? Path.Combine(app.Directory, app.Exe) : Environment.ProcessPath!;

    /// <summary>Selects a day: the sidebar highlights it, the dashboard loads its journal.</summary>
    public async void SelectDay(DateOnly day)
    {
        SelectedDay = day;
        _sidebar.Refresh();
        await _dashboard.ShowDayAsync(day);
    }

    /// <summary>Hands the days the dashboard has just read to the calendar, for its icons.</summary>
    public void ShowInCalendar(IReadOnlyList<DayData> days) => _sidebar.ShowActivities(days);

    /// <summary>Scrolls the page back to the top, where the selected day's journal is.</summary>
    public void ScrollToTop() => ContentScroll.Offset = default;

    /// <param name="tab">general, ai, backup, hevy, goals, phone or about.</param>
    public void OpenSettings(string tab = "general")
    {
        OverlayHost.Content = new SettingsView(this, tab);
        OverlayHost.IsVisible = true;
    }

    /// <summary>Shows the version and looks for a newer one, unless one has been found already.</summary>
    public async Task ShowUpdatesAsync()
    {
        OpenSettings("about");
        if (Updates.State != UpdateManager.Phase.Available) await Updates.CheckAsync(userInitiated: true);
    }

    /// <summary>Runs an import started in Settings, with its progress in the status row like any other.</summary>
    public Task<string> RunImportAsync(string failure, Func<IProgress<string>, Task<string>> import) => _dashboard.RunImportAsync(failure, import);

    /// <summary>Reads whatever is new in Hevy. Null when no key has been set up.</summary>
    public async Task<string?> SyncHevyAsync(IProgress<string> progress, bool everything = false)
    {
        if (await HevyKey.LoadAsync(Settings.HevyKeyRef) is not { } key) return null;
        var result = await Task.Run(() => HevySync.SyncAsync(Archive, Settings.Zone, key, everything, progress));
        return HevyOutcome(result);
    }

    internal static string HevyOutcome(HevySync.Result r) =>
        (r.Workouts + r.Deleted == 0 ? "Hevy has nothing new" : $"{r.Workouts} workout(s) read from Hevy, {r.Days.Count} day(s) updated" + (r.Deleted > 0 ? $", {r.Deleted} deleted" : ""))
        + (r.Problems.Count > 0 ? $". {r.Problems.Count} problem(s), first: {r.Problems[0]}" : "");

    public void CloseSettings()
    {
        OverlayHost.IsVisible = false;
        OverlayHost.Content = null;
    }

    /// <summary>Re-reads the archive's day list and refreshes whichever day is selected.</summary>
    public async void RefreshAll()
    {
        try { await RefreshAllAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { _sidebar.ShowRefreshed($"Could not refresh: {ex.Message}"); }
    }

    /// <summary>The Refresh button, F5 and Cmd or Ctrl+R: reads and draws everything again, and says when.</summary>
    public async Task RefreshNowAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        _sidebar.ShowRefreshed("Refreshing…");
        try
        {
            _dashboard.ReloadMedical();
            await RefreshAllAsync();
            _sidebar.ShowRefreshed($"Refreshed at {DateTime.Now:HH:mm:ss}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { _sidebar.ShowRefreshed($"Could not refresh: {ex.Message}"); }
        finally { _refreshing = false; }
    }

    private bool _refreshing;

    protected override void OnKeyDown(Avalonia.Input.KeyEventArgs e)
    {
        var command = OperatingSystem.IsMacOS() ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control;
        if (e.Key == Avalonia.Input.Key.F5 || (e.Key == Avalonia.Input.Key.R && e.KeyModifiers == command)) { e.Handled = true; _ = RefreshNowAsync(); }
        base.OnKeyDown(e);
    }

    private async Task RefreshAllAsync()
    {
        _dashboard.ForgetDrawn();
        _sidebar.Refresh();
        var days = Archive.ListDays().ToList();
        if (SelectedDay is { } day && (days.Contains(day) || Archive.ListJournalDays().Contains(day) || day <= DateOnly.FromDateTime(DateTime.Today)))
            await _dashboard.ShowDayAsync(day);
        else if (days.Count > 0)
        {
            SelectedDay = days[0];
            _sidebar.Refresh();
            await _dashboard.ShowDayAsync(days[0]);
        }
        else
        {
            SelectedDay = null;
            _dashboard.ShowEmpty();
        }
    }
}
