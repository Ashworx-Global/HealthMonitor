using System.IO;
using Avalonia.Controls;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// Single-window shell swapping its content between the day list and day detail views — the
/// Avalonia equivalent of the MAUI project's Shell + two ContentPages, deliberately simpler
/// since this PoC doesn't need multi-page back-stack navigation to make its point.
/// </summary>
public partial class MainWindow : Window
{
    public ArchiveStore Archive { get; }
    public CompanionServer Companion { get; }

    public MainWindow()
    {
        InitializeComponent();
        var archiveRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HealthMonitor.Desktop", "archive");
        Archive = new ArchiveStore(archiveRoot);
        Companion = new CompanionServer(Archive);

        ShowDayList();
    }

    public void ShowDayList() => Root.Content = new DayListView(this);

    public void ShowDayDetail(DateOnly day) => Root.Content = new DayDetailView(this, day);
}
