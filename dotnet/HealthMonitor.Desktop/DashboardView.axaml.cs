using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// The content pane — the Avalonia equivalent of the real app's topbar + DayJournal
/// (src/renderer/App.tsx's Dashboard, src/renderer/components/DayJournal.tsx). Its "Summary"
/// and "Activities &amp; data" tabs match the real app's two tabs of the same name; the real
/// app's third tab (Map &amp; AI insights — route map, Hevy workouts, AI commentary) isn't built
/// yet, see README "Known gaps".
/// </summary>
public partial class DashboardView : UserControl
{
    private readonly MainWindow _owner;

    public DashboardView(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;

        ArchiveRootLabel.Text = $"Archive: {_owner.Archive.ArchiveRoot}";
        SettingsButton.Click += (_, _) => _owner.OpenSettings();
        RefreshButton.Click += (_, _) => _owner.RefreshAll();
        ImportSampleButton.Click += OnImportSampleClicked;
        SummaryTabButton.Click += (_, _) => SelectTab(summary: true);
        DetailsTabButton.Click += (_, _) => SelectTab(summary: false);

        StartCompanionServer();
        ShowEmpty();
    }

    public void RefreshTrends() => TrendsHost.Content = new TrendsView(_owner);

    private void StartCompanionServer()
    {
        try
        {
            _owner.Companion.Start();
            var address = LocalIPv4() ?? "this computer";
            CompanionStatusLabel.Text = $"Phone sync: {address}:{_owner.Companion.Port}";
        }
        catch (Exception ex)
        {
            CompanionStatusLabel.Text = $"Phone sync unavailable: {ex.Message}";
        }
    }

    private static string? LocalIPv4()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                if (addr.Address.AddressFamily == AddressFamily.InterNetwork) return addr.Address.ToString();
        }
        return null;
    }

    private async void OnImportSampleClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var fitPath = SampleFitGenerator.WriteToTempFile();
            var decoded = await FitImporter.DecodeAsync(fitPath);
            if (decoded.Activities.Count == 0) return;
            var day = DateOnly.FromDateTime(decoded.Activities[0].StartedAt.UtcDateTime);
            await _owner.Archive.MergeAsync(day, decoded.Activities, decoded.Health, decoded.Source);
            File.Delete(fitPath);
            _owner.SelectDay(day);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Import failed] {ex.Message}");
        }
    }

    public void ShowEmpty()
    {
        ArchiveStatusLabel.Text = "Archive folder ready";
        DayHeading.Text = "Select a day in the calendar";
        DayBadges.ItemsSource = null;
        EmptyDayBorder.IsVisible = true;
        DayContent.IsVisible = false;
        RefreshTrends();
    }

    public async Task ShowDayAsync(DateOnly day)
    {
        ArchiveStatusLabel.Text = "Archive folder ready";
        RefreshTrends();
        var data = await _owner.Archive.LoadOrCreateAsync(day);

        DayHeading.Text = day.ToLongDateString();
        DayBadges.ItemsSource = data.Activities.Select(a => a.Sport).Distinct()
            .Select(MakeBadge).ToList();

        EmptyDayBorder.IsVisible = false;
        DayContent.IsVisible = true;
        SelectTab(summary: true);

        SummaryText.Text = data.Activities.Count == 0 && data.Health.Count == 0 && data.CompanionEntries.Count == 0
            ? "No summary saved for this day yet."
            : $"{data.Activities.Count} activit{(data.Activities.Count == 1 ? "y" : "ies")} recorded, " +
              $"{data.Health.Count} health reading(s) decoded, " +
              $"{data.CompanionEntries.Count} entr{(data.CompanionEntries.Count == 1 ? "y" : "ies")} synced from the phone companion.";

        ActivitiesList.ItemsSource = data.Activities.Select(a => MakeEntry(
            $"{a.Sport} — {a.StartedAt.LocalDateTime:t}",
            $"{a.DurationSeconds / 60:0} min" +
                (a.DistanceMeters is { } d ? $" · {d / 1000:0.00} km" : "") +
                (a.AvgHeartRateBpm is { } hr ? $" · avg HR {hr:0} bpm" : "") +
                (a.Calories is { } c ? $" · {c:0} kcal" : ""))).ToList();
        NoActivitiesLabel.IsVisible = data.Activities.Count == 0;

        HealthSummaryLabel.Text = data.Health.Count == 0
            ? "No health records extracted."
            : string.Join("\n", data.Health.GroupBy(h => h.Kind)
                .Select(g => $"{g.Key.Replace('_', ' ')}: {g.Count()} reading(s), latest {g.OrderBy(h => h.Timestamp).Last().Value:0.#} {g.First().Unit}"));

        CompanionList.ItemsSource = data.CompanionEntries.Select(c => MakeEntry(
            $"[{c.Kind}] {c.Title}",
            $"{c.LoggedAt.LocalDateTime:t}" + (c.Device is not null ? $" · from {c.Device}" : "") +
                (c.Notes is not null ? $" · {c.Notes}" : ""))).ToList();
        NoCompanionLabel.IsVisible = data.CompanionEntries.Count == 0;
    }

    private void SelectTab(bool summary)
    {
        SummaryTabButton.Classes.Set("active", summary);
        DetailsTabButton.Classes.Set("active", !summary);
        SummaryTabPanel.IsVisible = summary;
        DetailsTabPanel.IsVisible = !summary;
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
                new TextBlock { Text = detail, FontSize = 11, Foreground = this.FindResource("HmMuted") as IBrush, Margin = new Avalonia.Thickness(0, 2, 0, 0) },
            },
        },
    };
}
