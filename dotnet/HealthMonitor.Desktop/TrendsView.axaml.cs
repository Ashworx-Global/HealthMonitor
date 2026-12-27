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

    public TrendsView(MainWindow owner)
    {
        InitializeComponent();
        _ = LoadAsync(owner);
    }

    private async Task LoadAsync(MainWindow owner)
    {
        var dayKeys = owner.Archive.ListDays().OrderBy(d => d).ToList(); // oldest-first for charts
        var data = new List<DayData>();
        foreach (var day in dayKeys) data.Add(await owner.Archive.LoadOrCreateAsync(day));

        var totalDistanceKm = data.SelectMany(d => d.Activities).Sum(a => (a.DistanceMeters ?? 0) / 1000.0);
        var totalActivities = data.Sum(d => d.Activities.Count);
        var latest = dayKeys.Count > 0 ? dayKeys[^1] : (DateOnly?)null;

        MetricsGrid.Children.Add(MakeMetricCard("ARCHIVED DAYS", dayKeys.Count.ToString(), "Days in your archive"));
        MetricsGrid.Children.Add(MakeMetricCard("TOTAL ACTIVITIES", totalActivities.ToString(), "Recorded sessions"));
        MetricsGrid.Children.Add(MakeMetricCard("DISTANCE RECORDED", $"{totalDistanceKm:0.0} km", "Across archived activities"));
        MetricsGrid.Children.Add(MakeMetricCard(
            "MOST RECENT", latest?.ToString("MM-dd") ?? "—", latest?.ToString("yyyy-MM-dd") ?? "No archive data yet"));

        var distancePoints = dayKeys.Select((day, i) => (
            Label: day.Day.ToString(),
            Value: data[i].Activities.Sum(a => (a.DistanceMeters ?? 0) / 1000.0))).ToList();
        TwoColumnGrid.Children.Add(Col(0, MakePanel("ACTIVITY / TRENDS", "Distance over time", "kilometers",
            dayKeys.Count > 0 && distancePoints.Any(p => p.Value > 0)
                ? MakeBarChart(distancePoints, VitalBrush)
                : MakeEmptyChart("Import your watch to see your activity trend."))));
        TwoColumnGrid.Children.Add(Col(1, MakePanel("HEALTH / COVERAGE", "Stress readings", "available data only",
            MakeEmptyChart("No verified stress values in this archive yet. Missing values are not zero."))));

        var stepsPoints = dayKeys.Select((day, i) => (
            Label: day.Day.ToString(),
            Value: data[i].Health.Where(h => h.Kind == "steps").Select(h => h.Value).DefaultIfEmpty(0).Max())).ToList();
        var heartPoints = dayKeys.Select((day, i) => (
            Label: day.Day.ToString(),
            Value: data[i].Health.Where(h => h.Kind == "heart_rate").Select(h => h.Value).DefaultIfEmpty(0).Average())).ToList();

        ThreeColumnGrid.Children.Add(Col(0, MakePanel("DAILY / MOVEMENT", "Steps", "per day",
            stepsPoints.Any(p => p.Value > 0) ? MakeBarChart(stepsPoints, VitalBrush) : MakeEmptyChart("No step counts in this archive yet. Steps come from the watch's Monitor files."))));
        ThreeColumnGrid.Children.Add(Col(1, MakePanel("DAILY / HEART", "Heart rate", "bpm",
            heartPoints.Any(p => p.Value > 0) ? MakeLineChart(heartPoints, Brush.Parse("#FF8A73")) : MakeEmptyChart("No all-day heart rate in this archive yet. Missing values are not zero."))));
        ThreeColumnGrid.Children.Add(Col(2, MakePanel("DAILY / EFFORT", "Intensity minutes", "vigorous counts double",
            MakeEmptyChart("No intensity minutes in this archive yet."))));
    }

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
