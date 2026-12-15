using Avalonia.Controls;

namespace HealthMonitor.Desktop;

public sealed record DisplayRow(string Title, string Detail);

public partial class DayDetailView : UserControl
{
    public DayDetailView(MainWindow owner, DateOnly day)
    {
        InitializeComponent();
        BackButton.Click += (_, _) => owner.ShowDayList();
        _ = LoadAsync(owner, day);
    }

    private async Task LoadAsync(MainWindow owner, DateOnly day)
    {
        var data = await owner.Archive.LoadOrCreateAsync(day);

        DayLabel.Text = data.Day;
        ActivitiesList.ItemsSource = data.Activities.Select(a => new DisplayRow(
            $"{a.Sport} — {a.StartedAt.LocalDateTime:t}",
            $"{a.DurationSeconds / 60:0} min" +
                (a.DistanceMeters is { } d ? $" · {d / 1000:0.00} km" : "") +
                (a.AvgHeartRateBpm is { } hr ? $" · avg HR {hr:0}" : "") +
                (a.Calories is { } c ? $" · {c:0} kcal" : ""))).ToList();

        HealthSummaryLabel.Text = data.Health.Count == 0
            ? "No health readings this day."
            : string.Join("  ·  ", data.Health.GroupBy(h => h.Kind)
                .Select(g => $"{g.Key}: {g.Count()} reading(s), latest {g.OrderBy(h => h.Timestamp).Last().Value:0.#} {g.First().Unit}"));

        CompanionList.ItemsSource = data.CompanionEntries.Select(c => new DisplayRow(
            $"[{c.Kind}] {c.Title}",
            $"{c.LoggedAt.LocalDateTime:t}" + (c.Device is not null ? $" · from {c.Device}" : "") +
                (c.Notes is not null ? $" · {c.Notes}" : ""))).ToList();
    }
}
