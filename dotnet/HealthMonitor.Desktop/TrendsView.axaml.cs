using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// Archive-wide trends — the Avalonia equivalent of the real app's <c>Trends.tsx</c>: four
/// headline metric cards, then a distance-over-time / stress two-column row and a
/// steps / heart-rate / intensity three-column row. This PoC's FIT importer only decodes
/// steps, active calories and heart rate (see HealthMonitor.Core/FitImporter.cs), so stress and
/// intensity minutes always render the real app's own "no verified data" empty-chart state —
/// that's honest behavior parity, not a bug. Charts are simple bar/line draws built from
/// primitives rather than a charting library (see README "Visual/feature parity").
/// </summary>
public partial class TrendsView : UserControl
{
    private static readonly IBrush VitalBrush = Brush.Parse("#5ED3B5");
    private static readonly IBrush RaisedBrush = Brush.Parse("#172729");

    private readonly MainWindow _owner;
    private readonly IReadOnlyList<DayData> _data;
    private readonly DashboardState _state;
    private readonly Dictionary<string, Button> _cards = [];

    public TrendsView(MainWindow owner, IReadOnlyList<DayData> data, DashboardState state)
    {
        InitializeComponent();
        _owner = owner; _data = data; _state = state;
        // Theme brushes (FindResource) only resolve once the control is in the window, so build then.
        AttachedToVisualTree += (_, _) => { if (!_built) { _built = true; Build(); } };
    }
    private bool _built;

    private void Build()
    {
        var data = _data.OrderBy(d => d.Day, StringComparer.Ordinal).ToList(); // oldest-first for charts
        var dayKeys = data.Select(d => DateOnly.ParseExact(d.Day, "yyyy-MM-dd")).ToList();
        var rows = Insights.ActivityRows(data); // each activity once, so the lists add up to the cards
        var totalDistanceKm = rows.Sum(r => r.DistanceKm ?? 0);
        var latest = dayKeys.Count > 0 ? dayKeys[^1] : (DateOnly?)null;

        MetricsGrid.Children.Add(MakeCard("days", "ARCHIVED DAYS", dayKeys.Count.ToString(), "Days archived · list ›"));
        MetricsGrid.Children.Add(MakeCard("activities", "TOTAL ACTIVITIES", rows.Count.ToString(), "Sessions · list ›"));
        MetricsGrid.Children.Add(MakeCard("distance", "DISTANCE RECORDED", $"{totalDistanceKm:0.0} km", "With distance · list ›"));
        var recent = MakeCard(null, "MOST RECENT", latest?.ToString("MM-dd") ?? "—", latest is { } l ? $"{l:yyyy-MM-dd} · open ›" : "No archive data yet");
        recent.IsEnabled = latest is not null;
        if (latest is { } latestDay) recent.Click += (_, _) => OpenDay(latestDay);
        MetricsGrid.Children.Add(recent);
        RenderDrill(data, rows);

        // Same daily values as the timeline: a day with no reading is left out, never drawn as zero.
        var daily = data.Count == 0 ? [] : Insights.TimelinePoints(data, data[0].Day, data[^1].Day).Where(p => p.Archived).ToList();
        List<(string Day, double Value)> Series(Func<TimelinePoint, double?> pick) =>
            daily.Where(p => pick(p) is > 0).Select(p => (p.Day, pick(p)!.Value)).ToList();
        var steps = Series(p => p.Steps);
        // All-day average where the watch recorded one, otherwise the average heart rate of that day's sessions.
        var sessionHr = data.ToDictionary(d => d.Day, d => d.Activities.Where(a => a.AvgHeartRateBpm is > 0).Select(a => (double)a.AvgHeartRateBpm!.Value).DefaultIfEmpty(0).Average());
        var heart = daily.Select(p => (p.Day, Value: p.HeartAvg ?? (sessionHr.GetValueOrDefault(p.Day) is var hr and > 0 ? hr : 0))).Where(p => p.Value > 0).ToList();
        var stress = Series(p => p.Stress);
        // Intensity: the watch's own minutes where it recorded them; otherwise an estimate from that day's sessions, counted the
        // way Garmin counts (a moderate minute = 1, a vigorous minute = 2). A session averaging 150 bpm or more is taken as vigorous.
        var intensity = Series(p => p.Intensity);
        var estimatedDays = new HashSet<string>();
        foreach (var day in data)
        {
            if (intensity.Any(p => p.Day == day.Day)) continue;
            var sessions = day.Activities.GroupBy(a => (a.Sport, a.StartedAt.UtcTicks)).Select(g => g.First()).Where(a => a.DurationSeconds >= 300).ToList();
            var minutes = sessions.Sum(a => a.DurationSeconds / 60 * (a.AvgHeartRateBpm >= 150 ? 2 : 1));
            if (minutes <= 0) continue;
            intensity.Add((day.Day, Math.Round(minutes)));
            estimatedDays.Add(day.Day);
        }
        // Hundreds of daily bars are unreadable, so total the last 26 weeks by week (Monday start). A week is "estimated" if any of its days is.
        var byWeek = intensity.GroupBy(p => Insights.WeekStart(p.Day)).OrderBy(g => g.Key, StringComparer.Ordinal).TakeLast(26).ToList();
        estimatedDays = byWeek.Where(g => g.Any(p => estimatedDays.Contains(p.Day))).Select(g => g.Key).ToHashSet();
        intensity = byWeek.Select(g => (g.Key, g.Sum(p => p.Value))).ToList();

        var weeks = Insights.WeeklyDistance(data);
        TwoColumnGrid.Children.Add(Col(0, MakePanel("ACTIVITY / TRENDS", "Distance over time", "kilometers per week",
            weeks.Count > 0
                ? new WeeklyBarsCanvas(weeks)
                : MakeEmptyChart(dayKeys.Count > 0
                    ? "No distance recorded yet. Rides, runs and swims with GPS appear here; strength sessions have no distance."
                    : "Import your watch to see your activity trend."))));
        TwoColumnGrid.Children.Add(Col(1, MakePanel("DAILY / STRESS", "Stress", "average per day",
            stress.Count > 0 ? new ValuesCanvas(stress, false, Brush.Parse("#B79CFF"), "stress") : MakeEmptyChart("No stress values in this archive yet. Missing values are not zero."))));
        ThreeColumnGrid.Children.Add(Col(0, MakePanel("DAILY / STEPS", "Steps", "per day",
            steps.Count > 0 ? new ValuesCanvas(steps, false, VitalBrush, "steps") : MakeEmptyChart("No step counts in this archive yet. Steps come from the watch's Monitor files."))));
        ThreeColumnGrid.Children.Add(Col(1, MakePanel("DAILY / HEART", "Heart rate", "avg bpm per day",
            heart.Count > 0 ? new ValuesCanvas(heart, true, Brush.Parse("#FF8A73"), "bpm") : MakeEmptyChart("No all-day heart rate in this archive yet. Missing values are not zero."))));
        ThreeColumnGrid.Children.Add(Col(2, MakePanel("DAILY / EFFORT", "Intensity", "min/week · pale = est.",
            intensity.Count > 0 ? new ValuesCanvas(intensity, false, Brush.Parse("#F2B861"), "min", estimatedDays) : MakeEmptyChart("No intensity minutes in this archive yet."))));
    }

    /// <summary>A totals card as a real button: click it to open the list behind the number, click again to close it.</summary>
    private Button MakeCard(string? drill, string kicker, string value, string caption)
    {
        var button = new Button
        {
            Classes = { "hm-card-button" }, Margin = new Thickness(4), Content = MakeMetricCard(kicker, value, caption),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        if (drill is null) return button;
        _cards[drill] = button;
        button.Classes.Set("open", _state.Drill == drill);
        button.Click += (_, _) =>
        {
            _state.Drill = _state.Drill == drill ? null : drill;
            foreach (var (key, card) in _cards) card.Classes.Set("open", _state.Drill == key);
            var data = _data.OrderBy(d => d.Day, StringComparer.Ordinal).ToList();
            RenderDrill(data, Insights.ActivityRows(data));
        };
        return button;
    }

    private void OpenDay(DateOnly day)
    {
        _owner.ScrollToTop();
        _owner.SelectDay(day);
    }

    private void RenderDrill(List<DayData> data, List<ActivityRow> rows)
    {
        if (_state.Drill is not { } kind) { DrillHost.Content = null; return; }
        var list = new StackPanel { Spacing = 1 };
        if (kind == "days")
        {
            foreach (var day in data.OrderByDescending(d => d.Day, StringComparer.Ordinal))
            {
                var count = rows.Count(r => r.Day == day.Day);
                list.Children.Add(MakeRow(day.Day, day.Day, count > 0 ? $"{count} {(count == 1 ? "activity" : "activities")}" : "health data only", "", ""));
            }
        }
        else
        {
            foreach (var r in rows.Where(r => kind == "activities" || r.DistanceKm is > 0))
                list.Children.Add(MakeRow(r.Day, r.Day, char.ToUpper(r.Sport[0]) + r.Sport[1..], FormatDuration(r.DurationSeconds), r.DistanceKm is { } km ? $"{km:0.##} km" : "—"));
        }
        var close = new Button { Classes = { "hm-secondary" }, Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 8) };
        close.Click += (_, _) => { _state.Drill = null; foreach (var card in _cards.Values) card.Classes.Set("open", false); DrillHost.Content = null; };
        var title = kind == "days" ? "Archived days" : kind == "activities" ? "All activities" : "Activities with distance";
        DrillHost.Content = MakePanel("YOUR ARCHIVE", title, "click a row to open that day",
            new StackPanel { Children = { close, new ScrollViewer { MaxHeight = 340, Content = list } } });
    }

    private Button MakeRow(string day, params string[] cells)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("120,*,80,90") };
        for (var i = 0; i < cells.Length && i < 4; i++)
            grid.Children.Add(Cell(cells[i], i, i == 0 ? FontWeight.Bold : FontWeight.Normal, i == 0 ? ChartKit.TextBrush : ChartKit.Muted));
        var button = new Button { Classes = { "hm-row" }, Content = grid };
        button.Click += (_, _) => OpenDay(DateOnly.ParseExact(day, "yyyy-MM-dd"));
        return button;
    }

    private static TextBlock Cell(string text, int column, FontWeight weight, IBrush brush)
    {
        var cell = new TextBlock { Text = text, FontWeight = weight, FontSize = 13, Foreground = brush };
        Grid.SetColumn(cell, column);
        return cell;
    }

    private static string FormatDuration(double seconds) => seconds >= 3600 ? $"{(int)(seconds / 3600)}h {(int)Math.Round(seconds % 3600 / 60)}m" : $"{(int)Math.Round(seconds / 60)}m";

    private static Control Col(int column, Control content)
    {
        Grid.SetColumn(content, column);
        content.Margin = new Thickness(column == 0 ? 0 : 8, 0, column == 0 ? 8 : 0, 0);
        return content;
    }

    private Border MakeMetricCard(string kicker, string value, string caption) => new()
    {
        Classes = { "hm-metric-card" },
        Margin = new Thickness(4),
        Child = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = kicker, FontSize = 10, FontWeight = FontWeight.Bold, Foreground = this.FindResource("HmMuted") as IBrush },
                new TextBlock { Text = value, FontSize = 30, FontWeight = FontWeight.Black, Margin = new Thickness(0, 9, 0, 0), Foreground = this.FindResource("HmText") as IBrush },
                new TextBlock { Text = caption, FontSize = 11, Margin = new Thickness(0, 6, 0, 0), Foreground = this.FindResource("HmMuted") as IBrush },
            },
        },
    };

    private Border MakePanel(string kicker, string title, string unit, Control body) => new()
    {
        Classes = { "hm-panel" },
        Child = new StackPanel
        {
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                    Margin = new Thickness(0, 0, 0, 17),
                    Children =
                    {
                        Col(0, new StackPanel
                        {
                            Children =
                            {
                                new TextBlock { Classes = { "hm-kicker" }, Text = kicker },
                                new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 7, 0, 0), Foreground = this.FindResource("HmText") as IBrush },
                            },
                        }),
                        Col(1, new TextBlock { Text = unit, FontSize = 11, VerticalAlignment = VerticalAlignment.Bottom, Foreground = this.FindResource("HmMuted") as IBrush }),
                    },
                },
                body,
            },
        },
    };

    private Border MakeEmptyChart(string message) => new()
    {
        Classes = { "hm-empty-chart" },
        Child = new TextBlock
        {
            Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, TextAlignment = Avalonia.Media.TextAlignment.Center,
            Foreground = this.FindResource("HmMuted") as IBrush, FontSize = 13, Margin = new Thickness(25),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    private Control MakeBarChart(List<(string Label, double Value)> points, IBrush barBrush)
    {
        const double chartHeight = 140;
        var max = points.Count > 0 ? Math.Max(points.Max(p => p.Value), 0.001) : 1;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Height = chartHeight + 20, Spacing = 6 };
        foreach (var (label, value) in points)
        {
            var barH = Math.Max(2, chartHeight * value / max);
            row.Children.Add(new StackPanel
            {
                Width = 28,
                VerticalAlignment = VerticalAlignment.Bottom,
                Children =
                {
                    new Border
                    {
                        Height = barH, Width = 18, CornerRadius = new CornerRadius(3, 3, 0, 0),
                        Background = barBrush, HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Bottom,
                    },
                    new TextBlock
                    {
                        Text = label, FontSize = 9, HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = this.FindResource("HmSubtle") as IBrush, Margin = new Thickness(0, 4, 0, 0),
                    },
                },
            });
        }
        return new Border { Height = chartHeight + 24, Child = new ScrollViewer { Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto } };
    }

    private Control MakeLineChart(List<(string Label, double Value)> points, IBrush lineBrush)
    {
        const double chartHeight = 140, stepX = 40;
        var max = points.Count > 0 ? Math.Max(points.Max(p => p.Value), 0.001) : 1;
        var min = points.Count > 0 ? points.Min(p => p.Value) : 0;
        var range = Math.Max(max - min, 0.001);
        var canvas = new Canvas { Height = chartHeight, Width = Math.Max(stepX * points.Count, 200) };
        var polyPoints = new Avalonia.Points();
        for (var i = 0; i < points.Count; i++)
        {
            var x = i * stepX + 20;
            var y = chartHeight - (points[i].Value - min) / range * (chartHeight - 20) - 10;
            polyPoints.Add(new Point(x, y));
            canvas.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = lineBrush, [Canvas.LeftProperty] = x - 3, [Canvas.TopProperty] = y - 3 });
            canvas.Children.Add(new TextBlock { Text = points[i].Label, FontSize = 9, Foreground = this.FindResource("HmSubtle") as IBrush, [Canvas.LeftProperty] = x - 8, [Canvas.TopProperty] = chartHeight - 14 });
        }
        canvas.Children.Add(new Polyline { Points = polyPoints, Stroke = lineBrush, StrokeThickness = 2 });
        return new Border { Height = chartHeight + 24, Child = new ScrollViewer { Content = canvas, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto } };
    }
}
