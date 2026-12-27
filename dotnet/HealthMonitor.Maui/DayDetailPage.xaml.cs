using HealthMonitor.Core;

namespace HealthMonitor.Maui;

public sealed record DisplayRow(string Title, string Detail);

[QueryProperty(nameof(Day), "day")]
public partial class DayDetailPage : ContentPage
{
    private readonly ArchiveStore _archive;

    public string Day
    {
        set => _ = LoadAsync(value);
    }

    public DayDetailPage(ArchiveStore archive)
    {
        InitializeComponent();
        _archive = archive;
    }

    private async Task LoadAsync(string dayText)
    {
        if (!DateOnly.TryParse(dayText, out var day)) return;
        var data = await _archive.LoadOrCreateAsync(day);

        DayLabel.Text = data.Day;
        ActivitiesView.ItemsSource = data.Activities.Select(a => new DisplayRow(
            $"{a.Sport} — {a.StartedAt.LocalDateTime:t}",
            $"{a.DurationSeconds / 60:0} min" +
                (a.DistanceMeters is { } d ? $" · {d / 1000:0.00} km" : "") +
                (a.AvgHeartRateBpm is { } hr ? $" · avg HR {hr:0}" : "") +
                (a.Calories is { } c ? $" · {c:0} kcal" : ""))).ToList();

        HealthSummaryLabel.Text = data.Health.Count == 0
            ? "No health readings this day."
            : string.Join("  ·  ", data.Health.GroupBy(h => h.Kind)
                .Select(g => $"{g.Key}: {g.Count()} reading(s), latest {g.OrderBy(h => h.Timestamp).Last().Value:0.#} {g.First().Unit}"));

        CompanionView.ItemsSource = data.CompanionEntries.Select(c => new DisplayRow(
            $"[{c.Kind}] {c.Title}",
            $"{c.LoggedAt.LocalDateTime:t}" + (c.Device is not null ? $" · from {c.Device}" : "") +
                (c.Notes is not null ? $" · {c.Notes}" : ""))).ToList();
    }
}
