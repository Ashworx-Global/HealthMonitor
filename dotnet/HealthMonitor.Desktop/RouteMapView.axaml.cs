using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// One activity's GPS route — the Avalonia equivalent of the real app's <c>RouteMap.tsx</c> +
/// <c>heartColors.ts</c>: a plotted path, optionally coloured by heart rate (blue = easy,
/// red = hard), start/finish markers, a heart-rate legend, and route stats. Two real-app
/// features are adapted rather than reproduced as-is, both noted in README:
///   - No OpenStreetMap tile background — that needs live network tile fetching, which this
///     offline-first PoC avoids; the route is plotted on a plain dark canvas instead.
///   - No pan/zoom map engine, so there's no "zoom in to see per-point detail" interaction —
///     individual GPS points (coloured by their own exact reading) are always shown as small
///     dots on top of the heart-rate-coloured line, rather than only past a zoom threshold.
/// The colour gradient and heart-rate-range calculation (5th/95th percentile, so one spike
/// doesn't flatten the scale) are a direct port of heartColors.ts's heartColor/heartRange.
/// </summary>
public partial class RouteMapView : UserControl
{
    private static readonly Color[] HeartStops =
    [
        Color.Parse("#3b82f6"), Color.Parse("#22d3ee"), Color.Parse("#facc15"),
        Color.Parse("#f97316"), Color.Parse("#ef4444"),
    ];
    private static readonly IBrush NoHeartBrush = Brush.Parse("#7f968d");

    private readonly Activity _activity;

    public RouteMapView(Activity activity)
    {
        InitializeComponent();
        _activity = activity;
        RouteTitle.Text = $"{activity.Sport} · {activity.StartedAt.LocalDateTime:t}";
        HeartToggle.IsCheckedChanged += (_, _) => Draw();

        var gradientStops = new GradientStops();
        for (var i = 0; i < HeartStops.Length; i++)
            gradientStops.Add(new GradientStop(HeartStops[i], i / (double)(HeartStops.Length - 1)));
        LegendBar.Background = new LinearGradientBrush { GradientStops = gradientStops, StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative) };

        BuildStats();
        Draw();
    }

    private static Color HeartColor(double t)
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

    private void Draw()
    {
        MapCanvas.Children.Clear();
        var track = _activity.Track;
        if (track is not { Count: > 1 })
        {
            MapCanvas.Children.Add(new TextBlock
            {
                Text = "No GPS route on this day. Outdoor activities recorded with GPS show their route here; pool swims and indoor sessions have none.",
                Foreground = this.FindResource("HmMuted") as IBrush, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Width = 500, Margin = new Thickness(20),
            });
            return;
        }

        const double width = 600, height = 320, pad = 28;
        var minLat = track.Min(p => p.Lat); var maxLat = track.Max(p => p.Lat);
        var minLon = track.Min(p => p.Lon); var maxLon = track.Max(p => p.Lon);
        var lonScale = Math.Cos((minLat + maxLat) / 2 * Math.PI / 180); // correct for longitude compression away from the equator
        var spanLat = Math.Max(maxLat - minLat, 0.0001);
        var spanLon = Math.Max((maxLon - minLon) * lonScale, 0.0001);
        var scale = Math.Min((width - pad * 2) / spanLon, (height - pad * 2) / spanLat);

        Point Project(TrackPoint p) => new(
            pad + (p.Lon - minLon) * lonScale * scale + ((width - pad * 2) - spanLon * scale) / 2,
            pad + (maxLat - p.Lat) * scale + ((height - pad * 2) - spanLat * scale) / 2);

        var range = HeartRange(track);
        var showHeart = HeartToggle.IsChecked == true && range is not null;

        // Base line (muted), underneath the coloured runs, matching the real app's two-layer draw.
        var basePoints = new Avalonia.Points(track.Select(Project));
        MapCanvas.Children.Add(new Polyline { Points = basePoints, Stroke = this.FindResource("HmLine") as IBrush, StrokeThickness = 8, Opacity = 0.75 });

        if (showHeart && range is { } r)
        {
            for (var i = 1; i < track.Count; i++)
            {
                var a = track[i - 1]; var b = track[i];
                var bpm = (a.HeartRateBpm, b.HeartRateBpm) switch
                {
                    ({ } x, { } y) => (x + y) / 2, ({ } x, null) => x, (null, { } y) => y, _ => (double?)null,
                };
                var color = bpm is { } v ? HeartColor((v - r.Low) / (r.High - r.Low)) : ((SolidColorBrush)NoHeartBrush).Color;
                MapCanvas.Children.Add(new Polyline
                {
                    Points = new Avalonia.Points { Project(a), Project(b) },
                    Stroke = new SolidColorBrush(color), StrokeThickness = 5, Opacity = 0.95,
                });
            }
            // "Detail" points — see class doc comment on why these are always shown here.
            foreach (var p in track)
            {
                var pt = Project(p);
                var color = p.HeartRateBpm is { } v ? HeartColor((v - r.Low) / (r.High - r.Low)) : ((SolidColorBrush)NoHeartBrush).Color;
                MapCanvas.Children.Add(new Ellipse
                {
                    Width = 7, Height = 7, Fill = new SolidColorBrush(color), Stroke = Brushes.White, StrokeThickness = 1,
                    [Canvas.LeftProperty] = pt.X - 3.5, [Canvas.TopProperty] = pt.Y - 3.5,
                });
            }
        }
        else
        {
            MapCanvas.Children.Add(new Polyline { Points = basePoints, Stroke = this.FindResource("HmVital") as IBrush, StrokeThickness = 4 });
        }

        var start = Project(track[0]);
        var finish = Project(track[^1]);
        MapCanvas.Children.Add(MakeMarker(start, this.FindResource("HmSunken") as IBrush ?? Brushes.Black, Brushes.White));
        MapCanvas.Children.Add(MakeMarker(finish, Brushes.White, this.FindResource("HmSunken") as IBrush ?? Brushes.Black));

        LegendRow.IsVisible = showHeart;
        DetailNote.IsVisible = showHeart;
        if (showHeart && range is { } rr)
        {
            LegendLow.Text = $"Easier · {rr.Low:0} bpm";
            LegendHigh.Text = $"{rr.High:0} bpm · Harder";
        }
        HeartToggle.IsEnabled = range is not null;
    }

    private static Ellipse MakeMarker(Point at, IBrush stroke, IBrush fill) => new()
    {
        Width = 14, Height = 14, StrokeThickness = 2, Stroke = stroke, Fill = fill,
        [Canvas.LeftProperty] = at.X - 7, [Canvas.TopProperty] = at.Y - 7,
    };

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
