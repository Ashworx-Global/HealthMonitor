using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// The right-hand side: import buttons, then the selected day (summary, activities and data, map), its journal, and the
/// views over the whole archive (medical records, monthly summary, timeline, sleep, trends).
/// </summary>
public partial class DashboardView : UserControl
{
    private readonly MainWindow _owner;
    private readonly DispatcherTimer _watchTimer = new() { Interval = TimeSpan.FromSeconds(12) };
    private string? _watch;
    private bool _importing;
    private int _showing;

    public DashboardView(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;

        ArchiveRootLabel.Text = $"Archive: {_owner.Archive.ArchiveRoot}";
        SettingsButton.Click += (_, _) => _owner.OpenSettings();
        RefreshButton.Click += async (_, _) => await _owner.RefreshNowAsync();
        ImportSampleButton.Click += OnImportSampleClicked;
        ImportMainButton.Click += OnImportMainClicked;
        ImportFitButton.Click += OnImportFitClicked;
        ImportWatchButton.Click += async (_, _) => await ImportWatchAsync(await FindWatchAsync(), asked: true);
        ImportSampleHevyButton.Click += OnImportSampleHevyClicked;
        ImportHevyButton.Click += async (_, _) => await SyncHevyAsync();
        AskAiButton.Click += async (_, _) => await AskAiAsync();
        SummaryTabButton.Click += (_, _) => SelectTab(0);
        DetailsTabButton.Click += (_, _) => SelectTab(1);
        MapTabButton.Click += (_, _) => SelectTab(2);
        FoodTabButton.Click += (_, _) => SelectTab(3);

        _journalTrendsTimer.Tick += (_, _) => { _journalTrendsTimer.Stop(); RefreshTrends(); };
        MedicalHost.Content = new MedicalRecordsView(_owner.Archive);
        StartCompanionServer();
        _owner.Updates.Changed += ShowUpdateBanner;
        ShowUpdateBanner();
        ShowEmpty();
        if (_owner.Problem is { } problem) ArchiveStatusLabel.Text = _problem = problem;
        _csvTimer.Tick += async (_, _) => await LookForCsvAsync();
        _csvTimer.Start();
        _watchTimer.Tick += async (_, _) => await LookForWatchAsync();
        _watchTimer.Start();
        _ = LookForWatchAsync();
        _phoneTimer.Tick += async (_, _) => { _phoneTimer.Stop(); await LookForChangesAsync(); };
        _changesTimer.Tick += async (_, _) => await LookForChangesAsync();
        _changesTimer.Start();
    }

    private readonly DashboardState _state = new();
    private int _trendsLoad;
    private List<DayData> _allDays = [];
    private TimeZoneInfo _zone = TimeZoneInfo.Local;
    private DateOnly? _shownDay;
    private DayData? _shownData;
    private int _scoreLoad;

    /// <summary>
    /// Builds the calendar's icons and the timeline, sleep and trends views, unless nothing in the archive changed since they were last
    /// built. Their UI choices live in <see cref="_state"/>, so rebuilding does not close a list or reset the timeline.
    /// </summary>
    public async void RefreshTrends()
    {
        try { await RefreshTrendsAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { ArchiveStatusLabel.Text = $"Part of the archive could not be read: {ex.Message}"; }
    }

    private async Task RefreshTrendsAsync()
    {
        var load = ++_trendsLoad;
        var archive = _owner.Archive;
        var stamp = await archive.StampAsync();
        if (load != _trendsLoad || stamp == _trendsStamp) return; // a newer refresh is already on its way, or there is nothing new
        var journals = await Task.Run(() => archive.LoadAllJournalMetaAsync());
        var data = await archive.LoadAllDaysAsync();
        if (load != _trendsLoad) return;
        _trendsStamp = stamp;
        _owner.ShowInCalendar(data);
        var zone = _owner.Settings.Zone;
        _allDays = data; _zone = zone;
        _food?.SetHistory(data);
        _ = UpdateScoreAsync(); // sleep needs the neighbouring days, which are only known now
        // One at a time, with clicks and typing let in between.
        Action[] views = [() => TimelineHost.Content = new TimelineView(_owner, data, _state, journals), () => SleepHost.Content = new SleepView(data, zone), () => TrendsHost.Content = new TrendsView(_owner, data, _state)];
        foreach (var build in views)
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (load != _trendsLoad) { if (_trendsStamp == stamp) _trendsStamp = null; return; }
            build();
        }
    }

    private string? _trendsStamp, _shownStamp;
    private readonly DispatcherTimer _changesTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    /// <summary>The phone sends things one after the other: show them together once it pauses.</summary>
    private readonly DispatcherTimer _phoneTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private DateOnly _today = DateOnly.FromDateTime(DateTime.Today), _drawnOn = DateOnly.FromDateTime(DateTime.Today);
    private bool _looking;

    public void ReloadMedical() => MedicalHost.Content = new MedicalRecordsView(_owner.Archive);

    /// <summary>Draws everything again next time, changed or not.</summary>
    public void ForgetDrawn() { _trendsStamp = _shownStamp = null; _monthly = null; }

    /// <summary>
    /// Shows what changed in the archive by itself: from the phone, from Claude, or because a new day began. Opens nothing and redraws
    /// nothing when there is nothing new. <paramref name="cameBack"/>: you have just returned to the window, so a window left open on
    /// "today" yesterday moves on to the new day.
    /// </summary>
    public async Task LookForChangesAsync(bool cameBack = false)
    {
        if (_looking || _importing || _owner.ArchiveMissing) return;
        _looking = true;
        try
        {
            var now = DateTime.Now; var today = DateOnly.FromDateTime(now);
            if (_shownDay != _today) _today = today;
            // Not in the small hours: that is someone still finishing yesterday.
            else if (today != _today && cameBack && now.Hour >= 4) { _today = _drawnOn = today; _owner.SelectDay(today); return; }
            if (_drawnOn != today) { _drawnOn = today; _trendsStamp = _shownStamp = null; }
            if (await _owner.Archive.StampAsync() == _trendsStamp) return;
            if (_shownDay is not { } day) _owner.RefreshAll();
            else if (_owner.Archive.DayStamp(day) != _shownStamp) await ShowDayAsync(day, quiet: true);
            else RefreshTrends();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { ArchiveStatusLabel.Text = $"The archive could not be read: {ex.Message}"; }
        finally { _looking = false; }
    }

    /// <summary>Redraws "At a glance" for the day on screen from its readings, the neighbouring days (for the night before) and its journal.</summary>
    private async Task UpdateScoreAsync()
    {
        if (_shownDay is not { } day || _shownData is not { } data) return;
        var load = ++_scoreLoad;
        var (_, journal) = await _owner.Archive.LoadJournalAsync(day);
        var goals = await _owner.Archive.LoadGoalsAsync();
        var journals = await Task.Run(() => _owner.Archive.LoadAllJournalMetaAsync());
        if (load != _scoreLoad || _shownDay != day) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var score = DayScorecard.Build(data, _allDays, journal, goals, today, _zone);
        var badge = Badges.ForDay(score);
        // Every day's badge, for the collection. Overnight readings are worked out once, not once per day.
        var (all, zone) = (_allDays, _zone);
        var collection = await Task.Run(() =>
        {
            var nights = Insights.OvernightNights(all, zone);
            return Badges.Collect(all.Select(d =>
            {
                var date = DateOnly.ParseExact(d.Day, "yyyy-MM-dd");
                var s = DayScorecard.Build(d, all, journals.GetValueOrDefault(d.Day), goals, today, zone, nights);
                return (date, Badges.ForDay(s));
            }), today);
        });
        if (load != _scoreLoad || _shownDay != day) return;
        ScoreHost.Content = new StackPanel { Spacing = 14, Children =
        {
            new DayScoreView(score, goals.StepsGoal, async newGoal => { await _owner.Archive.SaveStepsGoalAsync(newGoal); await UpdateScoreAsync(); }, badge),
            new BadgesView(collection),
        } };
    }

    /// <summary>The "new version" banner: offers the update, shows download progress, or says why it failed. Empty when there is nothing to say.</summary>
    private void ShowUpdateBanner()
    {
        var u = _owner.Updates;
        if (u.State is not (UpdateManager.Phase.Available or UpdateManager.Phase.Downloading or UpdateManager.Phase.Restarting or UpdateManager.Phase.Failed) || u.Release is null)
        {
            // A failed check with no release is shown in Settings; here only a real update matters.
            UpdateHost.Content = null; return;
        }
        var title = new TextBlock { Text = $"Health Monitor {AppVersion.Display(u.Release.Version)} is available", FontWeight = FontWeight.SemiBold, FontSize = 14, Foreground = ChartKit.TextBrush };
        var detail = new TextBlock { Text = u.Message ?? $"You have {AppVersion.Display(u.Version)}.", FontSize = 12, Foreground = u.State == UpdateManager.Phase.Failed ? ChartKit.Warn : ChartKit.Muted, TextWrapping = TextWrapping.Wrap };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        var busy = u.State is UpdateManager.Phase.Downloading or UpdateManager.Phase.Restarting;
        var cannot = u.CannotInstall;
        var install = new Button { Classes = { "hm-vital" }, Content = busy ? "Updating…" : "Update and restart", IsEnabled = !busy && cannot is null };
        install.Click += async (_, _) => await u.InstallAsync();
        var notes = new Button { Classes = { "hm-secondary" }, Content = "What's new" };
        notes.Click += (_, _) => u.OpenReleasePage();
        var skip = new Button { Classes = { "hm-secondary" }, Content = "Skip this version", IsEnabled = !busy };
        skip.Click += (_, _) => u.Skip();
        buttons.Children.Add(install); buttons.Children.Add(notes); buttons.Children.Add(skip);
        var stack = new StackPanel { Spacing = 2, Children = { title, detail } };
        if (cannot is not null && u.State != UpdateManager.Phase.Failed) stack.Children.Add(new TextBlock { Text = cannot, FontSize = 12, Foreground = ChartKit.Warn, TextWrapping = TextWrapping.Wrap });
        if (u.State == UpdateManager.Phase.Downloading) stack.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = u.Progress, Height = 6, Margin = new Thickness(0, 6, 0, 0) });
        stack.Children.Add(buttons);
        UpdateHost.Content = new Border { Classes = { "hm-row" }, Padding = new Thickness(16, 12), Child = stack };
    }

    private void StartCompanionServer()
    {
        if (_owner.ArchiveMissing) { CompanionStatusLabel.Text = "Phone sync is off until the archive folder is back"; return; }
        try
        {
            _owner.Companion.Start();
            // New sleep, workouts or food from the phone show up without a restart.
            _owner.Companion.DataReceived += () => Dispatcher.UIThread.Post(() => { _owner.Backup.Soon(); _phoneTimer.Stop(); _phoneTimer.Start(); });
            var address = LocalIPv4() ?? "this computer";
            CompanionStatusLabel.Text = $"Phone sync: {address}:{_owner.Companion.Port}";
        }
        catch (Exception ex)
        {
            CompanionStatusLabel.Text = $"Phone sync unavailable: {ex.Message}";
        }
    }

    private static string? LocalIPv4() => CompanionServer.LanAddresses().FirstOrDefault();

    private async void OnImportSampleClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var fitPath = SampleFitGenerator.WriteToTempFile();
            var decoded = await FitImporter.DecodeAsync(fitPath);
            if (decoded.Activities.Count == 0) return;
            var day = DateOnly.FromDateTime(decoded.Activities[0].StartedAt.UtcDateTime);
            File.Delete(fitPath);
            if (SampleFitGenerator.HasRealData(await _owner.Archive.LoadOrCreateAsync(day)))
            {
                ArchiveStatusLabel.Text = $"{day:d MMMM} already has your own data, so the made-up run was not added.";
                return;
            }
            await _owner.Archive.MergeAsync(day, decoded.Activities, decoded.Health, decoded.Source);
            _owner.SelectDay(day);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Import failed] {ex.Message}");
        }
    }

    private readonly DispatcherTimer _csvTimer = new() { Interval = TimeSpan.FromSeconds(60) };
    /// <summary>Stays in the status row until something is imported, instead of "Archive folder ready".</summary>
    private string? _problem;

    /// <summary>The folder chosen in Settings while it is there, else any drive that holds a watch.</summary>
    private Task<string?> FindWatchAsync() => WatchDevice.FindAsync(_owner.Settings.WatchFolder is { Length: > 0 } folder && Directory.Exists(folder) ? [folder] : null);

    private async Task SyncHevyAsync()
    {
        if (await _owner.HevyKey.LoadAsync(_owner.Settings.HevyKeyRef) is null) { _owner.OpenSettings("hevy"); return; }
        await RunImportAsync("Hevy sync failed", async progress =>
        {
            var outcome = await _owner.SyncHevyAsync(progress);
            _owner.RefreshAll();
            return outcome ?? "";
        });
    }

    /// <summary>New exports in the watched Hevy folder are imported by themselves.</summary>
    private async Task LookForCsvAsync()
    {
        if (_importing || _owner.ArchiveMissing || _owner.Settings.HevyCsvFolder is not { Length: > 0 } folder || !Directory.Exists(folder)) return;
        try
        {
            if (await Task.Run(() => HevySync.ImportFolderAsync(_owner.Archive, _owner.Settings.Zone, folder)) is not { } result) return;
            _owner.RefreshAll(); _owner.Backup.Soon();
            ArchiveStatusLabel.Text = "Hevy export: " + MainWindow.HevyOutcome(result);
        }
        catch (Exception ex) { ArchiveStatusLabel.Text = $"The Hevy folder could not be read: {ex.Message}"; }
    }

    private async Task AskAiAsync()
    {
        if (_shownDay is not { } day) return;
        if (_owner.Settings.Ai is not { } ai) { _owner.OpenSettings("ai"); return; }
        AskAiButton.IsEnabled = false;
        AskAiStatus.Text = "Asking the AI service. This can take a minute.";
        string outcome;
        try
        {
            var insight = await DayInsights.RequestAsync(await _owner.Archive.LoadOrCreateAsync(day), await _owner.Archive.HistoryBeforeAsync(day), ai);
            if (insight.Text is not null) { await _owner.Archive.RefreshSummaryAsync(day, insight.Text); _owner.Backup.Soon(); }
            outcome = insight.Problem ?? "";
            if (insight.Text is not null && _shownDay == day && await _owner.Archive.LoadSummaryAsync(day) is { } summary) SummaryText.Text = DaySummary.ForDisplay(summary);
        }
        catch (Exception ex) { outcome = $"The commentary could not be saved: {ex.Message}"; }
        AskAiButton.IsEnabled = true;
        AskAiStatus.Text = _shownDay == day || outcome.Length == 0 ? outcome : $"{day:d MMMM}: {outcome}";
    }

    /// <summary>Plugging the watch in starts an import, once per connection.</summary>
    private async Task LookForWatchAsync()
    {
        if (_importing) return;
        if (_owner.ArchiveMissing) return;
        var found = await FindWatchAsync();
        WatchStatusLabel.Text = found is null ? "○ Watch not connected" : "● Watch connected";
        if (found == _watch || _importing) return;
        _watch = found;
        if (found is not null) await ImportWatchAsync(found, asked: false);
    }

    private async Task ImportWatchAsync(string? watch, bool asked)
    {
        if (watch is null)
        {
            if (asked) ArchiveStatusLabel.Text = "No watch found. Connect it by USB, unlock it, and wait for it to appear as a drive.";
            return;
        }
        await RunImportAsync("Import from watch failed", async progress => await ImportFilesAsync(await Task.Run(() => WatchImporter.FindFiles(watch)), progress));
    }

    /// <summary>Back up, convert and summarise FIT files, then show the newest day that changed.</summary>
    private async Task<string> ImportFilesAsync(List<string> files, IProgress<string> progress)
    {
        var settings = _owner.Settings;
        var result = await Task.Run(() => WatchImporter.ImportAsync(files, _owner.Archive, settings.Zone, settings.Ai, progress));
        // The gym sets that belong to a session just read from the watch. Not being able to reach Hevy must not spoil the import.
        string? hevy;
        try { hevy = await _owner.SyncHevyAsync(progress); }
        catch (Exception ex) { hevy = $"Hevy was not synced: {ex.Message}"; }
        _owner.RefreshAll();
        if (result.Days.Count > 0) _owner.SelectDay(result.Days[^1]);
        return $"{result.Imported} new files backed up and converted, {result.Unchanged} already here"
            + (result.Days.Count > 0 ? $", {result.Days.Count} days updated" : "")
            + (result.Commentaries > 0 ? $", AI commentary on {result.Commentaries}" : "")
            + (result.AiProblems.Count > 0 ? $". No AI commentary: {result.AiProblems[0]}" : "")
            + (result.Problems.Count > 0 ? $". {result.Problems.Count} problems, first: {result.Problems[0]}" : "")
            + (hevy is not null ? $". {hevy}" : "");
    }

    /// <summary>Only one import at a time, with its progress and outcome in the status row.</summary>
    public async Task<string> RunImportAsync(string failure, Func<IProgress<string>, Task<string>> import)
    {
        if (_importing) return "Something is already being imported. Try again when it has finished.";
        if (_owner.ArchiveMissing) return _owner.Problem!;
        _importing = true; _problem = null;
        ImportHevyButton.IsEnabled = ImportWatchButton.IsEnabled = ImportMainButton.IsEnabled = ImportFitButton.IsEnabled = false;
        string outcome;
        try { outcome = await import(new Progress<string>(text => { if (_importing) ArchiveStatusLabel.Text = text; })); }
        catch (Exception ex) { outcome = $"{failure}: {ex.Message}"; }
        _importing = false;
        ArchiveStatusLabel.Text = outcome;
        _owner.Backup.Soon();
        ImportHevyButton.IsEnabled = ImportWatchButton.IsEnabled = ImportMainButton.IsEnabled = ImportFitButton.IsEnabled = true;
        return outcome;
    }

    /// <summary>Import every activity the earlier (Electron) version of this app has archived.</summary>
    private async void OnImportMainClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => await RunImportAsync("Import failed", async progress =>
    {
        if (MainAppArchive.FindRoot(_owner.Settings.OldArchiveFolder) is not { } root)
            return "No archive of the earlier version was found on this computer or in Google Drive (a GarminData folder in My Drive). Use Import FIT files instead.";
        var days = new Progress<(int Done, int Total)>(p => progress.Report($"Importing your archive… {p.Done} of {p.Total} days"));
        var result = await Task.Run(() => MainAppArchive.ImportAsync(root, _owner.Archive, days));
        _owner.RefreshAll();
        if (result.Latest is { } day) _owner.SelectDay(day);
        return $"{result.Imported} activities and {result.Readings} health readings imported, {result.AlreadyHere} activities already here"
            + (result.Problems.Count > 0 ? $", {result.Problems.Count} days had problems. {result.Problems[0]}" : "");
    });

    /// <summary>Import chosen files, e.g. from a Garmin Connect export, the same way as files from the watch.</summary>
    private async void OnImportFitClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose Garmin FIT files", AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Garmin FIT") { Patterns = ["*.fit", "*.FIT"] }],
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0) await RunImportAsync("Import failed", progress => ImportFilesAsync(paths, progress));
    }

    private async void OnImportSampleHevyClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var day = _owner.SelectedDay ?? DateOnly.FromDateTime(DateTime.Today);
            var activity = SampleHevyGenerator.CreateSampleWorkout(day);
            var source = new SourceRef { Sha256 = Guid.NewGuid().ToString("N"), OriginalName = "Sample Hevy workout (synthetic)", Kind = "hevy-sample" };
            await _owner.Archive.MergeAsync(day, [activity], [], source);
            _owner.SelectDay(day);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Hevy sample import failed] {ex.Message}");
        }
    }

    private JournalView? _journal;
    private readonly DispatcherTimer _journalTrendsTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    /// <summary>Saves the journal being written, if any. Called before switching days and when the window closes.</summary>
    public Task FlushJournalAsync() => _journal?.FlushAsync() ?? Task.CompletedTask;
    public void FlushJournalBlocking() => _journal?.FlushBlocking();

    public void ShowEmpty()
    {
        _journal = null;
        JournalHost.Content = null;
        _food = null; _shownDay = null;
        FoodTabPanel.Content = null;
        ArchiveStatusLabel.Text = _problem ?? "Archive folder ready";
        DayHeading.Text = "Select a day in the calendar";
        DayBadges.ItemsSource = null;
        EmptyDayBorder.IsVisible = true;
        DayContent.IsVisible = false;
        RefreshTrends();
    }

    private (int, int)? _monthly;
    private FoodView? _food;

    /// <summary>Food was added, changed or removed on the Food tab: redraw what counts it, without touching the tab itself.</summary>
    private async Task ShowFoodChangeAsync(DateOnly day)
    {
        _journalTrendsTimer.Stop(); _journalTrendsTimer.Start();
        var stamp = _owner.Archive.DayStamp(day);
        var data = await _owner.Archive.LoadOrCreateAsync(day);
        var summary = await _owner.Archive.LoadSummaryAsync(day);
        if (_shownDay != day) return;
        _shownData = data; _shownStamp = stamp;
        ShowEntries(data);
        SummaryText.Text = SummaryOf(data, summary);
        await UpdateScoreAsync();
    }

    private void ShowEntries(DayData data)
    {
        CompanionList.ItemsSource = data.CompanionEntries.Select(c => MakeEntry(
            c.Kind == "nutrition" ? c.Title : $"[{c.Kind}] {c.Title}",
            $"{c.LoggedAt.LocalDateTime:t}" + (c.Calories is { } kcal ? $" · {kcal:#,0} kcal" : "") + (c.Device is not null ? $" · from {c.Device}" : "") +
                (c.Notes is not null ? $" · {c.Notes}" : ""))).ToList();
        NoCompanionLabel.IsVisible = data.CompanionEntries.Count == 0;
    }

    private static string SummaryOf(DayData data, string? summary) => summary is not null ? DaySummary.ForDisplay(summary)
        : data.Activities.Count == 0 && data.Health.Count == 0 && data.CompanionEntries.Count == 0
        ? "No summary saved for this day yet."
        : $"{data.Activities.Count} activit{(data.Activities.Count == 1 ? "y" : "ies")} recorded, " +
          $"{data.Health.Count} health reading(s) decoded, " +
          $"{data.CompanionEntries.Count} food, drink or phone entr{(data.CompanionEntries.Count == 1 ? "y" : "ies")}.";

    /// <param name="quiet">Nobody asked for this, so leave the messages on screen alone.</param>
    public async Task ShowDayAsync(DateOnly day, bool quiet = false)
    {
        if (!quiet) ArchiveStatusLabel.Text = _problem ?? "Archive folder ready";
        // Save what is being written before anything else reads the journals (the timeline counts them).
        // The same day is shown again after an import: keep the open editor so typing and the cursor are not disturbed.
        if (_journal is null || _journal.Day != day)
        {
            await FlushJournalAsync();
            _journal = new JournalView(_owner, day);
            _journal.Saved += () => { _journalTrendsTimer.Stop(); _journalTrendsTimer.Start(); _ = UpdateScoreAsync(); };
            JournalHost.Content = _journal;
        }
        RefreshTrends();
        if (!quiet) AskAiStatus.Text = "";
        if (_monthly != (day.Year, day.Month)) { _monthly = (day.Year, day.Month); MonthlyHost.Content = new MonthlySummaryView(_owner, new DateOnly(day.Year, day.Month, 1)); }
        // Days can load at the same time (an import refreshes, then jumps to a day). Only the last one asked for
        // may fill the screen, or one day's map could end up under another day's heading.
        var showing = ++_showing;
        var stamp = _owner.Archive.DayStamp(day);
        var data = await _owner.Archive.LoadOrCreateAsync(day);
        var summary = await _owner.Archive.LoadSummaryAsync(day);
        if (showing != _showing) return;

        var otherDay = _shownDay != day;
        _shownDay = day; _shownData = data; _shownStamp = stamp;
        // The same day shown again, after a phone sync for example, keeps what is being typed there.
        if (otherDay || _food is null)
        {
            _food = new FoodView(_owner, day);
            _food.Changed += () => _ = ShowFoodChangeAsync(day);
            _food.SetHistory(_allDays);
            FoodTabPanel.Content = _food;
        }
        await _food.ShowAsync(data);
        if (showing != _showing) return;
        await UpdateScoreAsync();
        DayHeading.Text = day.ToLongDateString();
        DayBadges.ItemsSource = data.Activities.Select(a => a.Sport).Distinct()
            .Select(MakeBadge).ToList();

        EmptyDayBorder.IsVisible = false;
        DayContent.IsVisible = true;
        // Going from day to day on the Food tab stays on it, and a refresh stays where you are.
        if (otherDay && _tab != 3) SelectTab(0);

        SummaryText.Text = SummaryOf(data, summary);

        ActivitiesList.ItemsSource = data.Activities.Select(MakeActivityEntry).ToList();
        NoActivitiesLabel.IsVisible = data.Activities.Count == 0;

        HealthSummaryLabel.Text = data.Health.Count == 0
            ? "No health records extracted."
            : string.Join("\n", data.Health.GroupBy(h => h.Kind)
                .Select(g => $"{g.Key.Replace('_', ' ')}: {g.Count()} reading(s), latest {g.OrderBy(h => h.Timestamp).Last().Value:0.#} {g.First().Unit}"));

        ShowEntries(data);

        var samples = data.Sources.Where(SampleFitGenerator.IsSample).Select(s => s.Sha256).ToHashSet<string?>();
        var routed = data.Activities.Where(a => a.Track is { Count: > 1 }).ToList();
        var workouts = data.Activities.Where(a => a.Workout is not null).Select(a => a.Workout!).ToList();
        MapTabButton.Content = routed.Count > 0 ? $"Map ({routed.Count})" : workouts.Count > 0 ? $"Map ({workouts.Count})" : "Map";
        MapTabPanel.ItemsSource = routed.Count > 0
            ? routed.Select(a => (object)new RouteMapView(a, samples.Contains(a.SourceHash))).ToList()
            : workouts.Count > 0
                ? [MakeDayWorkoutsCard(workouts)]
                : [MakeEmptyMapNotice()];
    }

    /// <summary>Every exercise done on the day,
    /// totalled across all of its workouts — shown in the Map tab when there's no GPS route.</summary>
    private Border MakeDayWorkoutsCard(List<StrengthWorkout> workouts)
    {
        var totalSets = workouts.Sum(w => w.TotalSets);
        var totalReps = workouts.Sum(w => w.TotalReps);
        var totalVolume = workouts.Sum(w => w.VolumeKg);
        var exercises = workouts.SelectMany(w => w.Exercises).GroupBy(e => e.Title).Select(g => new
        {
            Title = g.Key,
            Sets = g.Sum(e => e.Sets.Count),
            Reps = g.Sum(e => e.Sets.Sum(s => s.Reps ?? 0)),
            MaxWeight = g.SelectMany(e => e.Sets).Where(s => s.WeightKg is not null).Select(s => s.WeightKg!.Value).DefaultIfEmpty().Max(),
            Volume = g.Sum(e => e.Sets.Sum(s => s.WeightKg is { } w && s.Reps is { } r ? w * r : 0)),
        }).ToList();

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,*,*,*,*"), RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", exercises.Count + 1))) };
        string[] headers = ["Exercise", "Sets", "Reps", "Top set", "Volume"];
        for (var col = 0; col < headers.Length; col++)
            grid.Children.Add(HeaderCell(headers[col], col));
        for (var row = 0; row < exercises.Count; row++)
        {
            var e = exercises[row];
            grid.Children.Add(Cell(e.Title, 0, row + 1, bold: true));
            grid.Children.Add(Cell(e.Sets.ToString(), 1, row + 1));
            grid.Children.Add(Cell(e.Reps > 0 ? e.Reps.ToString() : "—", 2, row + 1));
            grid.Children.Add(Cell(e.MaxWeight > 0 ? $"{e.MaxWeight:0.#} kg" : "—", 3, row + 1));
            grid.Children.Add(Cell(e.Volume > 0 ? $"{e.Volume:0,0} kg" : "—", 4, row + 1));
        }

        return new Border
        {
            Classes = { "hm-panel" },
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Classes = { "hm-kicker" }, Text = "TODAY'S LIFTING" },
                    new TextBlock
                    {
                        FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = this.FindResource("HmText") as IBrush,
                        Text = $"{workouts.Count} workout{(workouts.Count == 1 ? "" : "s")} · {exercises.Count} exercise{(exercises.Count == 1 ? "" : "s")} · " +
                               $"{totalSets} sets · {totalReps} reps · {totalVolume:0,0} kg volume",
                    },
                    grid,
                },
            },
        };
    }

    private TextBlock HeaderCell(string text, int column)
    {
        var block = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = this.FindResource("HmMuted") as IBrush, Margin = new Avalonia.Thickness(0, 0, 0, 6) };
        Grid.SetColumn(block, column);
        return block;
    }

    private TextBlock Cell(string text, int column, int row, bool bold = false)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = 13, Margin = new Avalonia.Thickness(0, 4, 10, 4),
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = this.FindResource(bold ? "HmText" : "HmText2") as IBrush,
        };
        Grid.SetColumn(block, column);
        Grid.SetRow(block, row);
        return block;
    }

    private Border MakeActivityEntry(Activity a)
    {
        var header = $"{a.Sport} — {a.StartedAt.LocalDateTime:t}" + (a.Source == "hevy" ? " · Hevy" : "");
        var detail = a.Workout is { } w
            ? $"{w.Exercises.Count} exercises · {w.TotalSets} working sets · {w.TotalReps} reps · {w.VolumeKg:0,0} kg volume · {a.DurationSeconds / 60:0} min" +
              (a.AvgHeartRateBpm is { } hr1 ? $" · avg HR {hr1:0} bpm" : "")
            : $"{a.DurationSeconds / 60:0} min" +
              (a.DistanceMeters is { } d ? $" · {d / 1000:0.00} km" : "") +
              (a.AvgHeartRateBpm is { } hr ? $" · avg HR {hr:0} bpm" : "") +
              (a.Calories is { } c ? $" · {c:0} kcal" : "");

        var entry = MakeEntry(header, detail);
        if (a.Workout is { } workout)
        {
            var stack = (StackPanel)entry.Child!;
            stack.Children.Add(MakeWorkoutTable(workout));
        }
        return entry;
    }

    private Grid MakeWorkoutTable(StrengthWorkout workout)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*"), RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", workout.Exercises.Count))), Margin = new Avalonia.Thickness(0, 8, 0, 0) };
        for (var row = 0; row < workout.Exercises.Count; row++)
        {
            var exercise = workout.Exercises[row];
            var name = new TextBlock { Text = exercise.Title, FontSize = 12, FontWeight = FontWeight.Medium, Foreground = this.FindResource("HmText2") as IBrush, Margin = new Avalonia.Thickness(0, 0, 10, 4), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            Grid.SetColumn(name, 0); Grid.SetRow(name, row);
            var sets = new WrapPanel { Margin = new Avalonia.Thickness(0, 0, 0, 4) };
            foreach (var set in exercise.Sets)
                sets.Children.Add(MakeSetChip(set));
            Grid.SetColumn(sets, 1); Grid.SetRow(sets, row);
            grid.Children.Add(name); grid.Children.Add(sets);
        }
        return grid;
    }

    private Border MakeSetChip(StrengthSet set)
    {
        var parts = new List<string>();
        if (set.WeightKg is { } w) parts.Add($"{w:0.#} kg");
        if (set.Reps is { } r) parts.Add(set.WeightKg is not null ? $"× {r}" : $"{r} reps");
        if (set.DurationSeconds is { } dur) parts.Add($"{dur:0}s");
        if (set.DistanceMeters is { } dist) parts.Add($"{dist:0}m");
        var color = set.Type switch
        {
            "warmup" => "HmMuted",
            "dropset" or "failure" => "HmOutOfRange",
            _ => "HmVitalText",
        };
        return new Border
        {
            Classes = { "hm-pill", "muted" },
            Margin = new Avalonia.Thickness(0, 0, 4, 4),
            Child = new TextBlock { Text = parts.Count > 0 ? string.Join(' ', parts) : "—", FontSize = 11, Foreground = this.FindResource(color) as IBrush },
        };
    }

    private Border MakeEmptyMapNotice() => new()
    {
        Classes = { "hm-empty-chart" },
        Height = 185,
        Child = new TextBlock
        {
            Text = "No GPS route on this day. Outdoor activities recorded with GPS show their route here; pool swims and indoor sessions have none.",
            Foreground = this.FindResource("HmMuted") as IBrush, FontSize = 13, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            TextAlignment = Avalonia.Media.TextAlignment.Center, Margin = new Avalonia.Thickness(25),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        },
    };

    private int _tab;

    /// <summary>0 summary, 1 activities and data, 2 map, 3 food.</summary>
    private void SelectTab(int index)
    {
        _tab = index;
        FoodTabButton.Classes.Set("active", index == 3);
        FoodTabPanel.IsVisible = index == 3;
        SummaryTabButton.Classes.Set("active", index == 0);
        DetailsTabButton.Classes.Set("active", index == 1);
        MapTabButton.Classes.Set("active", index == 2);
        SummaryTabPanel.IsVisible = index == 0;
        DetailsTabPanel.IsVisible = index == 1;
        MapTabPanel.IsVisible = index == 2;
    }

    private Border MakeBadge(string sport) => new()
    {
        CornerRadius = new Avalonia.CornerRadius(20),
        Background = this.FindResource("HmVitalSoft") as IBrush,
        Padding = new Avalonia.Thickness(10, 4),
        Margin = new Avalonia.Thickness(3, 0),
        Child = new TextBlock { Text = sport, FontSize = 11, Foreground = this.FindResource("HmVitalText") as IBrush },
    };

    private Border MakeEntry(string title, string detail) => new()
    {
        Classes = { "hm-entry" },
        Margin = new Avalonia.Thickness(0, 0, 0, 8),
        Child = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Children =
            {
                new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = detail, FontSize = 11, Foreground = this.FindResource("HmMuted") as IBrush, Margin = new Avalonia.Thickness(0, 2, 0, 0), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            },
        },
    };
}
