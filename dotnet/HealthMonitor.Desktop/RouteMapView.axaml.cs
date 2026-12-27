using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// One activity's GPS route: the Avalonia equivalent of the real app's <c>RouteMap.tsx</c> +
/// <c>heartColors.ts</c>, plus focus areas from <see cref="RouteFocus"/>. The map itself is
/// <see cref="RouteMapCanvas"/>; this view adds its controls, the heart-rate legend and route stats.
/// The colour gradient and heart-rate range (5th/95th percentile, so one spike doesn't flatten the
/// scale) are a direct port of heartColors.ts's heartColor/heartRange.
/// </summary>
public partial class RouteMapView : UserControl
{
    private static readonly Color[] HeartStops =
    [
        Color.Parse("#3b82f6"), Color.Parse("#22d3ee"), Color.Parse("#facc15"),
        Color.Parse("#f97316"), Color.Parse("#ef4444"),
    ];
    internal static readonly Color NoHeart = Color.Parse("#7f968d");

    private readonly Activity _activity;

    public RouteMapView(Activity activity, bool isSample = false)
    {
        InitializeComponent();
        _activity = activity;
        RouteTitle.Text = $"{activity.Sport} · {activity.StartedAt.LocalDateTime:t}";
        SampleNote.IsVisible = isSample;

        var gradientStops = new GradientStops();
        for (var i = 0; i < HeartStops.Length; i++)
            gradientStops.Add(new GradientStop(HeartStops[i], i / (double)(HeartStops.Length - 1)));
        LegendBar.Background = new LinearGradientBrush { GradientStops = gradientStops, StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative) };

        AttachedToVisualTree += (_, _) => BuildStats(); // theme colours can only be looked up once attached
        BuildMap();
    }

    internal static Color HeartColor(double t)
    {
        t = Math.Clamp(t, 0, 1) * (HeartStops.Length - 1);
        var i = Math.Min(HeartStops.Length - 2, (int)t);
        var f = t - i;
        var a = HeartStops[i];
        var b = HeartStops[i + 1];
        return Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * f),
            (byte)(a.G + (b.G - a.G) * f),
            (byte)(a.B + (b.B - a.B) * f));
    }

    private static (double Low, double High)? HeartRange(List<TrackPoint> points)
    {
        var values = points.Where(p => p.HeartRateBpm is not null).Select(p => p.HeartRateBpm!.Value).OrderBy(v => v).ToList();
        if (values.Count < 2) return null;
        double Percentile(double p)
        {
            var at = (values.Count - 1) * p;
            var lo = (int)Math.Floor(at);
            var hi = (int)Math.Ceiling(at);
            return values[lo] + (values[hi] - values[lo]) * (at - lo);
        }
        var low = Math.Round(Percentile(0.05));
        var high = Math.Round(Percentile(0.95));
        return high > low ? (low, high) : (low - 1, high + 1);
    }

    private void BuildMap()
    {
        if (_activity.Track is not { Count: > 1 } track) return; // the dashboard only shows this view for activities with a route
        var range = HeartRange(track);
        var areas = RouteFocus.Analyze(_activity);
        var map = new RouteMapCanvas(track, areas, range);
        MapHost.Child = map;

        TilesToggle.IsCheckedChanged += (_, _) => map.ShowTiles = TilesToggle.IsChecked == true;
        HeartToggle.IsEnabled = range is not null;
        HeartToggle.IsCheckedChanged += (_, _) => { map.ShowHeart = HeartToggle.IsChecked == true; LegendRow.IsVisible = map.ShowHeart && range is not null; };
        ZoomInButton.Click += (_, _) => map.ZoomBy(1);
        ZoomOutButton.Click += (_, _) => map.ZoomBy(-1);
        WholeRouteButton.Click += (_, _) => map.ShowWholeRoute();

        FocusNote.Text = areas.Count == 0
            ? "No stretch stood out on this route, so there is nothing to call out."
            : "Numbered stretches are compared with the rest of this activity. Click a box to zoom to its stretch, and again to go back.";
        if (range is { } r)
        {
            LegendRow.IsVisible = true;
            LegendLow.Text = $"Easier · {r.Low:0} bpm";
            LegendHigh.Text = $"{r.High:0} bpm · Harder";
        }
    }

    private void BuildStats()
    {
        StatsRow.Children.Clear();
        var track = _activity.Track;
        if (_activity.DistanceMeters is { } d) StatsRow.Children.Add(Stat($"{d / 1000:0.00}", "km"));
        var mins = _activity.DurationSeconds / 60;
        StatsRow.Children.Add(Stat(mins >= 60 ? $"{mins / 60:0}h {mins % 60:0}m" : $"{mins:0} min", ""));
        if (track is { Count: > 0 })
        {
            var heart = track.Where(p => p.HeartRateBpm is not null).Select(p => p.HeartRateBpm!.Value).ToList();
            if (heart.Count > 0) StatsRow.Children.Add(Stat($"{heart.Average():0}", $"bpm avg · max {heart.Max():0}"));
            var alt = track.Where(p => p.AltitudeMeters is not null).Select(p => p.AltitudeMeters!.Value).ToList();
            if (alt.Count > 1) StatsRow.Children.Add(Stat($"{alt.Min():0}–{alt.Max():0}", "m altitude"));
            StatsRow.Children.Add(new TextBlock { Text = $"{track.Count} GPS points", FontSize = 12, Foreground = this.FindResource("HmMuted") as IBrush, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom });
        }
    }

    private StackPanel Stat(string value, string label) => new()
    {
        Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4,
        Children =
        {
            new TextBlock { Text = value, FontSize = 15, FontWeight = FontWeight.Bold, FontFamily = this.FindResource("FontDisplay") as FontFamily, Foreground = this.FindResource("HmText") as IBrush },
            new TextBlock { Text = label, FontSize = 12, Foreground = this.FindResource("HmMuted") as IBrush, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom },
        },
    };
}
