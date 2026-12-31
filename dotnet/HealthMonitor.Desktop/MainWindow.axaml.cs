using System.IO;
using Avalonia.Controls;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// Shell for the restyled PoC: a persistent calendar sidebar (<see cref="SidebarView"/>, the
/// Avalonia equivalent of the real app's CalendarNav) beside a scrolling content area
/// (<see cref="DashboardView"/>, equivalent of its Dashboard/DayJournal) — matching the real
/// Electron app's two-pane layout instead of MAUI-Shell-style page navigation.
/// </summary>
public partial class MainWindow : Window
{
    public ArchiveStore Archive { get; }
    public CompanionServer Companion { get; }
    public UpdateManager Updates { get; }
    public DateOnly? SelectedDay { get; private set; }

    private readonly SidebarView _sidebar;
    private readonly DashboardView _dashboard;

    public MainWindow()
    {
        InitializeComponent();
        var archiveRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HealthMonitor.Desktop", "archive");
        Archive = new ArchiveStore(archiveRoot);
        Companion = new CompanionServer(Archive);
        PhoneSync.Register(Companion, Archive);
        // The phone app bundled with this install is offered to paired phones when they sync.
        Companion.ApkProvider = () => BundledApk.Find(InstallInfo.SharedFolder(AppContext.BaseDirectory));
        // Update settings sit beside the archive, not in it, so they are not mirrored to cloud storage.
        Updates = new UpdateManager(Path.Combine(Path.GetDirectoryName(archiveRoot)!, "update-settings.json"));

        _sidebar = new SidebarView(this);
        _dashboard = new DashboardView(this);
        SidebarHost.Content = _sidebar;
        ContentHost.Content = _dashboard;
        Closing += (_, _) => _dashboard.FlushJournalBlocking();
        Opened += async (_, _) => { Updates.StartPeriodicChecks(); await Updates.StartupAsync(); };
        RefreshAll();
    }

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

    public void OpenSettings()
    {
        OverlayHost.Content = new SettingsView(this);
        OverlayHost.IsVisible = true;
    }

    public void OpenHevyImport()
    {
        OverlayHost.Content = new HevyImportView(this);
        OverlayHost.IsVisible = true;
    }

    public void CloseSettings()
    {
        OverlayHost.IsVisible = false;
        OverlayHost.Content = null;
    }

    /// <summary>Re-reads the archive's day list and refreshes whichever day is selected.</summary>
    public async void RefreshAll()
    {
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
