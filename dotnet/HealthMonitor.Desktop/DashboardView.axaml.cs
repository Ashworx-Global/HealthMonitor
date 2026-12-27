using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// The content pane — the Avalonia equivalent of the real app's topbar + DayJournal
/// (src/renderer/App.tsx's Dashboard, src/renderer/components/DayJournal.tsx). "Summary" and
/// "Activities &amp; data" match the real app's tabs of the same name; "Map" is a scoped-down
/// version of the real app's "Map &amp; AI insights" (route map via <see cref="RouteMapView"/>,
/// or a "Today's lifting" strength-workout summary when there's no route — no AI commentary,
/// which is out of scope for this whole PoC).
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
        ImportSampleHevyButton.Click += OnImportSampleHevyClicked;
        ImportHevyButton.Click += (_, _) => _owner.OpenHevyImport();
        SummaryTabButton.Click += (_, _) => SelectTab(0);
        DetailsTabButton.Click += (_, _) => SelectTab(1);
        MapTabButton.Click += (_, _) => SelectTab(2);

        MedicalHost.Content = new MedicalRecordsView(_owner);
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
        SelectTab(0);

        SummaryText.Text = data.Activities.Count == 0 && data.Health.Count == 0 && data.CompanionEntries.Count == 0
            ? "No summary saved for this day yet."
            : $"{data.Activities.Count} activit{(data.Activities.Count == 1 ? "y" : "ies")} recorded, " +
              $"{data.Health.Count} health reading(s) decoded, " +
              $"{data.CompanionEntries.Count} entr{(data.CompanionEntries.Count == 1 ? "y" : "ies")} synced from the phone companion.";

        ActivitiesList.ItemsSource = data.Activities.Select(MakeActivityEntry).ToList();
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

        var routed = data.Activities.Where(a => a.Track is { Count: > 1 }).ToList();
        var workouts = data.Activities.Where(a => a.Workout is not null).Select(a => a.Workout!).ToList();
        MapTabButton.Content = routed.Count > 0 ? $"Map ({routed.Count})" : workouts.Count > 0 ? $"Map ({workouts.Count})" : "Map";
        MapTabPanel.ItemsSource = routed.Count > 0
            ? routed.Select(a => (object)new RouteMapView(a)).ToList()
            : workouts.Count > 0
                ? [MakeDayWorkoutsCard(workouts)]
                : [MakeEmptyMapNotice()];
    }

    /// <summary>The equivalent of the real app's DayWorkoutsCard: every exercise done on the day,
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

    private void SelectTab(int index)
    {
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
