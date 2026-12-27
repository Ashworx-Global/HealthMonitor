using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// "Sleep and overnight recovery". The Forerunner's sleep files carry only awake/unmeasurable markers (no duration or
/// stages), so this says what is and is not measurable, shows overnight readings when the watch captured any, and adds
/// the rhythm signals around sleep: when you train and how often you rest. Nothing here is a sleep score.
/// </summary>
public sealed class SleepView : UserControl
{
    public SleepView(IReadOnlyList<DayData> days, TimeZoneInfo zone)
    {
        if (days.Count == 0) return;
        var coverage = Insights.SleepCoverage(days);
        var nights = Insights.OvernightNights(days, zone);
        var timing = Insights.ActivityTiming(days, zone);
        var night = $"{Insights.NightStartHour}:00 to 0{Insights.NightEndHour}:00";

        var status = new Border
        {
            Classes = { "hm-sunken" }, BorderBrush = ChartKit.Warn, Margin = new Thickness(0, 0, 0, 16),
            Child = new StackPanel { Spacing = 4, Children =
            {
                new TextBlock { Text = "Sleep length and stages are not in your watch’s files.", FontWeight = FontWeight.Bold, Foreground = ChartKit.TextBrush },
                new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = ChartKit.Muted, FontSize = 13, Text = coverage.FilesDays > 0
                    ? $"Your Forerunner saved sleep files for {Plural(coverage.FilesDays, "day")}, but they hold only {Plural(coverage.LevelEvents, "awake or unmeasurable marker")} ({coverage.Awake} awake, {coverage.Unmeasurable} unmeasurable). There is no duration or stage data to decode, so we show nothing rather than guess."
                    : "No sleep files have been imported yet. Import after a night wearing the watch to bed." },
            } },
        };

        var cards = new UniformGrid { Columns = 2 };
        cards.Children.Add(Card($"Overnight readings  ·  {night}", OvernightBody(nights)));
        cards.Children.Add(Card($"When you train  ·  start time of {Plural(timing.Total, "session")}", TrainBody(timing)));
        cards.Children.Add(Card("Rest rhythm  ·  last 28 days", RestBody(timing)));
        cards.Children.Add(Card("Getting sleep data", new StackPanel { Spacing = 6, Children =
        {
            Note("• Wear the watch to bed and keep sleep tracking switched on in its settings."),
            Note("• Import first thing in the morning so the overnight monitoring file is captured."),
            Note("• Heart rate, breathing and stress readings from the night then appear in the table on the left; nights where the watch captured too few readings are skipped."),
        } }));

        Content = new Border
        {
            Classes = { "hm-panel" }, Margin = new Thickness(0, 18, 0, 0),
            Child = new StackPanel { Children =
            {
                new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 14), Children =
                {
                    new StackPanel { Children = { new TextBlock { Classes = { "hm-kicker" }, Text = "PATTERNS / SLEEP" }, new TextBlock { Classes = { "hm-h2" }, Text = "Sleep & overnight recovery", Margin = new Thickness(0, 7, 0, 0) } } },
                    new TextBlock { Text = "verified readings only", FontSize = 11, Foreground = ChartKit.Muted, VerticalAlignment = VerticalAlignment.Bottom, [Grid.ColumnProperty] = 1 },
                } },
                status, cards,
                new TextBlock { Classes = { "hm-subtle" }, FontSize = 11, Margin = new Thickness(0, 10, 0, 0), Text = "Not medical advice. Nothing here is a sleep score; it only reports what your watch recorded." },
            } },
        };
    }

    private static string Plural(int n, string one) => $"{n} {one}{(n == 1 ? "" : "s")}";
    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = ChartKit.Muted };

    private static Border Card(string title, Control body) => new()
    {
        BorderBrush = Brush.Parse("#24383A"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14), Margin = new Thickness(0, 0, 8, 8),
        Child = new StackPanel { Spacing = 8, Children = { new TextBlock { Text = title, FontWeight = FontWeight.Bold, FontSize = 13, Foreground = ChartKit.TextBrush, TextWrapping = TextWrapping.Wrap }, body } },
    };

    private static Control OvernightBody(List<Night> nights)
    {
        if (nights.Count == 0)
            return Note("No nights with enough overnight heart rate, breathing or stress readings yet. Wear the watch to bed and import in the morning, and each night will show its lowest heart rate, breathing and stress here.");
        var table = new StackPanel { Spacing = 3 };
        string[] header = ["Night", "Lowest HR", "Avg HR", "Breathing", "Stress", "Awake"];
        table.Children.Add(Row(header, ChartKit.Subtle, bold: true));
        foreach (var n in nights.Take(7))
            table.Children.Add(Row([ChartKit.Date(n.Date).ToString("ddd d MMM"), Dash(n.LowestHr, " bpm"), Dash(n.AvgHr, " bpm"), Dash(n.AvgRespiration, "/min"), Dash(n.AvgStress, ""), n.AwakeEvents > 0 ? n.AwakeEvents.ToString() : "—"], ChartKit.Muted, bold: false));
        return table;
    }

    private static string Dash(double? value, string suffix) => value is { } v ? $"{ChartKit.Num(v)}{suffix}" : "—";

    private static Grid Row(string[] cells, IBrush brush, bool bold)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("1.3*,1*,1*,1*,0.8*,0.7*") };
        for (var i = 0; i < cells.Length; i++)
        {
            var cell = new TextBlock { Text = cells[i], FontSize = bold ? 10 : 12, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, Foreground = brush };
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }
        return grid;
    }

    private static Control TrainBody(Timing t)
    {
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children =
        {
            new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(2), Background = ChartKit.Stress, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = $"before 0{Insights.NightEndHour}:00", FontSize = 10, Foreground = ChartKit.Muted },
            new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(2), Background = ChartKit.Warn, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = "from 20:00", FontSize = 10, Foreground = ChartKit.Muted },
        } };
        return new StackPanel { Spacing = 6, Children = { new HourBarsCanvas(t.ByHour), legend, Note(TimingNote(t)) } };
    }

    /// <summary>Plain-language reading of the start-time chart.</summary>
    public static string TimingNote(Timing t)
    {
        if (t.Total == 0) return "No sessions recorded yet.";
        var parts = new List<string>();
        if (t.Early > 0)
            parts.Add($"{t.Early} of {t.Total} sessions ({Math.Round(100.0 * t.Early / t.Total)}%) start before 0{Insights.NightEndHour}:00, which means an early alarm."
                + (t.Early / (double)t.Total > 0.25 ? " With that rhythm, a steady early bedtime is the biggest sleep lever you have." : ""));
        parts.Add(t.Evening > 0
            ? $"{t.Evening} start after 20:00" + (t.Evening / (double)t.Total > 0.25 ? ": a lot of late training, so try moving some earlier if you wind down slowly." : ".")
            : "None start after 20:00, so late training is not cutting into your wind-down.");
        return string.Join(" ", parts);
    }

    private static Control RestBody(Timing t)
    {
        if (t.ArchivedDays == 0) return Note("No recent days in the archive.");
        var rest = t.ArchivedDays - t.ActiveDays;
        return new StackPanel { Spacing = 6, Children =
        {
            new TextBlock { Inlines = [new Avalonia.Controls.Documents.Run(t.ActiveDays.ToString()) { FontSize = 30, FontWeight = FontWeight.Bold, Foreground = ChartKit.TextBrush }, new Avalonia.Controls.Documents.Run($"  of {t.ArchivedDays} archived days had a recorded activity") { FontSize = 12, Foreground = ChartKit.Muted }] },
            Note(rest == 0 && t.ArchivedDays >= 5
                ? "Every archived day in this window has a session. Make sure at least one day a week is genuinely easy; recovery is where the gains (and the sleep) come from."
                : $"{Plural(rest, "archived day")} without a session in this window. Days that were never imported are not counted either way."),
        } };
    }
}
