using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>Shared colours and text helpers for the hand-drawn charts.</summary>
internal static class ChartKit
{
    public static readonly IBrush Vital = Brush.Parse("#5ED3B5"), Warn = Brush.Parse("#F2B861"), Heart = Brush.Parse("#FF8A73"), Stress = Brush.Parse("#B79CFF"), Good = Brush.Parse("#6FD28B");
    public static readonly IBrush Line = Brush.Parse("#2C4447");
    public static readonly IBrush TextBrush = Brush.Parse("#E8F0EE"), Muted = Brush.Parse("#9DB1AE"), Subtle = Brush.Parse("#7F9592"), TipFill = Brush.Parse("#F0111E21");
    public static readonly IPen GridPen = new Pen(Brush.Parse("#24383A"), 1, new DashStyle([3, 5], 0));
    public static readonly IPen AxisPen = new Pen(Brush.Parse("#2C4447"), 1);
    private static readonly Typeface Regular = new("Sans Serif"), Bold = new("Sans Serif", weight: FontWeight.Bold);

    public static FormattedText Text(string text, double size, IBrush brush, bool bold = false) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, bold ? Bold : Regular, size, brush);

    /// <summary>Round up to 1, 2, 5 or 10 times a power of ten, so axis ticks land on tidy numbers.</summary>
    public static double NiceMax(double value)
    {
        if (value <= 0) return 1;
        var pow = Math.Pow(10, Math.Floor(Math.Log10(value)));
        var f = value / pow;
        return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * pow;
    }

    public static string Num(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
    public static IBrush For(Severity severity) => severity == Severity.Improve ? Warn : severity == Severity.Good ? Good : Subtle;
    public static DateTime Date(string day) => DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Distance per week as bars across the full width. A week with no archived day is a gap, not a zero bar.</summary>
public sealed class WeeklyBarsCanvas : Control
{
    private const double Left = 44, Right = 10, Top = 8, Bottom = 24, ChartHeight = 220;
    private readonly IReadOnlyList<WeekPoint> _weeks;
    private int? _hover;

    public WeeklyBarsCanvas(IReadOnlyList<WeekPoint> weeks) { _weeks = weeks; ClipToBounds = true; }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 640 : availableSize.Width, ChartHeight);

    private Rect Plot => new(Left, Top, Math.Max(10, Bounds.Width - Left - Right), ChartHeight - Top - Bottom);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var plot = Plot;
        var x = e.GetPosition(this).X;
        var i = (int)Math.Floor((x - plot.X) / (plot.Width / _weeks.Count));
        var hover = i >= 0 && i < _weeks.Count ? i : (int?)null;
        if (hover == _hover) return;
        _hover = hover;
        ToolTip.SetTip(this, hover is { } h ? $"Week of {ChartKit.Date(_weeks[h].Week):d MMM yyyy}: {(_weeks[h].Km is { } km ? ChartKit.Num(km) + " km" : "not imported")}" : null);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); _hover = null; InvalidateVisual(); }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size)); // a transparent fill makes the whole canvas receive pointer events
        var plot = Plot;
        var max = ChartKit.NiceMax(_weeks.Max(w => w.Km ?? 0));
        foreach (var tick in new[] { 0.0, max / 2, max })
        {
            var y = plot.Bottom - plot.Height * tick / max;
            context.DrawLine(ChartKit.GridPen, new Point(plot.X, y), new Point(plot.Right, y));
            var label = ChartKit.Text(ChartKit.Num(tick), 10, ChartKit.Subtle);
            context.DrawText(label, new Point(plot.X - 6 - label.Width, y - label.Height / 2));
        }
        var slot = plot.Width / _weeks.Count;
        var barWidth = Math.Max(2, Math.Min(28, slot * 0.7));
        for (var i = 0; i < _weeks.Count; i++)
        {
            if (_weeks[i].Km is not { } km || km <= 0) continue;
            var h = Math.Max(3, plot.Height * km / max);
            var rect = new Rect(plot.X + (i + 0.5) * slot - barWidth / 2, plot.Bottom - h, barWidth, h);
            context.DrawRectangle(i == _hover ? Brush.Parse("#8FE6CF") : ChartKit.Vital, null, rect, 3, 3);
        }
        context.DrawLine(ChartKit.AxisPen, new Point(plot.X, plot.Bottom), new Point(plot.Right, plot.Bottom));
        var step = Math.Max(1, (int)Math.Ceiling(_weeks.Count / Math.Max(1, Math.Floor(plot.Width / 64))));
        // Label every few weeks, but always the newest week (dropping an older label that would collide with it).
        var labelled = Enumerable.Range(0, _weeks.Count).Where(i => i % step == 0 && _weeks.Count - 1 - i >= step * 0.75).Append(_weeks.Count - 1);
        foreach (var i in labelled)
        {
            var label = ChartKit.Text(ChartKit.Date(_weeks[i].Week).ToString("d MMM", CultureInfo.CurrentCulture), 10, ChartKit.Subtle);
            context.DrawText(label, new Point(Math.Min(plot.X + (i + 0.5) * slot - label.Width / 2, Bounds.Width - label.Width), plot.Bottom + 6));
        }
    }
}

/// <summary>
/// Every daily reading on one shared date axis: a lane of marker dots on top, then a track each for activity, heart rate,
/// stress, steps and intensity. Tracks with no readings collapse to a note instead of drawing zeros. Dashed guides run
/// down the days marked "to work on"; clicking a dot focuses that day with a solid line through every track.
/// </summary>
public sealed class TimelineCanvas : Control
{
    private const double Left = 52, Right = 12, LaneHeight = 36, Caption = 18, PlotHeight = 64, TrackGap = 8, EmptyHeight = 18, AxisHeight = 24;

    private sealed record Track(string Label, string Unit, Func<TimelinePoint, double?> Value, bool Line, IBrush Brush, Func<TimelinePoint, double?>? Second = null, string? SecondLabel = null, IBrush? SecondBrush = null);

    private static readonly Track[] Tracks =
    [
        new("Activity", "min", p => p.ActivityMinutes, false, ChartKit.Vital),
        new("Heart rate", "bpm", p => p.HeartAvg, true, ChartKit.Heart, p => p.RestingHr, "resting", ChartKit.Warn),
        new("Stress", "", p => p.Stress, true, ChartKit.Stress),
        new("Steps", "steps", p => p.Steps, false, ChartKit.Vital),
        new("Intensity", "min", p => p.Intensity, false, ChartKit.Warn),
        new("Journal", "min writing", p => p.JournalMinutes, false, ChartKit.Good),
    ];

    private IReadOnlyList<TimelinePoint> _points = [];
    private Dictionary<string, List<Marker>> _byDay = [];
    private bool[] _hasData = new bool[Tracks.Length];
    private HashSet<string> _improveDays = [];
    private string? _focus;
    private int? _hover;

    public event Action<string>? DayClicked;

    public void Set(IReadOnlyList<TimelinePoint> points, IReadOnlyList<Marker> markers, string? focus)
    {
        _points = points; _focus = focus; _hover = null;
        _byDay = markers.GroupBy(m => m.Day).ToDictionary(g => g.Key, g => g.ToList());
        _improveDays = markers.Where(m => m.Severity == Severity.Improve).Select(m => m.Day).ToHashSet();
        _hasData = Tracks.Select(t => points.Any(p => t.Value(p) is not null || t.Second?.Invoke(p) is not null)).ToArray();
        InvalidateMeasure();
        InvalidateVisual();
    }

    private double TotalHeight => LaneHeight + Tracks.Select((_, i) => _hasData[i] ? Caption + PlotHeight + TrackGap : Caption + EmptyHeight + TrackGap).Sum() + AxisHeight;
    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 760 : availableSize.Width, TotalHeight);

    private double PlotLeft => Left;
    private double PlotWidth => Math.Max(10, Bounds.Width - Left - Right);
    private double X(int i) => PlotLeft + (i + 0.5) * PlotWidth / Math.Max(1, _points.Count);
    private int? IndexAt(double x) { var i = (int)Math.Floor((x - PlotLeft) / (PlotWidth / Math.Max(1, _points.Count))); return i >= 0 && i < _points.Count ? i : null; }
    private int? DotAt(Point at)
    {
        if (at.Y > LaneHeight) return null;
        for (var i = 0; i < _points.Count; i++) if (_byDay.ContainsKey(_points[i].Day) && Math.Abs(X(i) - at.X) <= 9) return i;
        return null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        _hover = IndexAt(at.X);
        Cursor = new Cursor(DotAt(at) is not null ? StandardCursorType.Hand : StandardCursorType.Arrow);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); _hover = null; InvalidateVisual(); }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (DotAt(e.GetPosition(this)) is { } i) DayClicked?.Invoke(_points[i].Day);
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size)); // a transparent fill makes the whole canvas receive pointer events
        if (_points.Count == 0) return;
        var right = PlotLeft + PlotWidth;
        // Where each track starts, top to bottom.
        var tops = new double[Tracks.Length];
        var y = LaneHeight;
        for (var t = 0; t < Tracks.Length; t++) { tops[t] = y; y += _hasData[t] ? Caption + PlotHeight + TrackGap : Caption + EmptyHeight + TrackGap; }
        var axisY = y;

        // Guides first so bars and dots sit on top: dashed on days to work on, solid on the focused day.
        var guide = new Pen(new SolidColorBrush(Color.Parse("#F2B861"), 0.35), 1, new DashStyle([3, 3], 0));
        for (var i = 0; i < _points.Count; i++)
            if (_improveDays.Contains(_points[i].Day)) context.DrawLine(guide, new Point(X(i), LaneHeight), new Point(X(i), axisY));
        if (_focus is not null && _points.ToList().FindIndex(p => p.Day == _focus) is var f and >= 0)
            context.DrawLine(new Pen(ChartKit.TextBrush, 1.5), new Point(X(f), 4), new Point(X(f), axisY));
        if (_hover is { } h) context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#9DB1AE"), 0.5), 1), new Point(X(h), LaneHeight), new Point(X(h), axisY));

        // Marker lane.
        context.DrawText(ChartKit.Text("Markers", 10, ChartKit.Muted, bold: true), new Point(0, LaneHeight / 2 - 7));
        context.DrawLine(ChartKit.AxisPen, new Point(PlotLeft, LaneHeight - 2), new Point(right, LaneHeight - 2));
        for (var i = 0; i < _points.Count; i++)
        {
            if (!_byDay.TryGetValue(_points[i].Day, out var here)) continue;
            var top = here.OrderBy(m => m.Severity).First().Severity;
            var focused = _points[i].Day == _focus;
            var centre = new Point(X(i), LaneHeight / 2);
            context.DrawEllipse(ChartKit.For(top), new Pen(focused ? ChartKit.TextBrush : Brush.Parse("#111E21"), focused ? 2.5 : 2), centre, focused ? 8 : 6, focused ? 8 : 6);
        }

        for (var t = 0; t < Tracks.Length; t++)
        {
            var track = Tracks[t];
            context.DrawText(ChartKit.Text(track.Unit.Length > 0 ? $"{track.Label}  ·  {track.Unit}" : track.Label, 10, ChartKit.Muted, bold: true), new Point(0, tops[t]));
            if (!_hasData[t])
            {
                context.DrawText(ChartKit.Text(track.Label == "Journal" ? "No journal entries in this period. Write in the journal panel and each day you write appears here." : "No readings in this period. Gaps are shown as gaps, never as zero.", 11, ChartKit.Subtle), new Point(PlotLeft, tops[t] + Caption));
                continue;
            }
            DrawTrack(context, track, new Rect(PlotLeft, tops[t] + Caption, PlotWidth, PlotHeight));
        }

        // Date axis.
        context.DrawLine(ChartKit.AxisPen, new Point(PlotLeft, axisY), new Point(right, axisY));
        var perLabel = Math.Max(1, (int)Math.Ceiling(_points.Count / Math.Max(1, Math.Floor(PlotWidth / 62))));
        for (var i = 0; i < _points.Count; i += perLabel)
        {
            var date = ChartKit.Date(_points[i].Day);
            var label = ChartKit.Text(_points.Count > 150 ? date.ToString("MMM yy", CultureInfo.CurrentCulture) : date.ToString("d MMM", CultureInfo.CurrentCulture), 10, ChartKit.Subtle);
            context.DrawText(label, new Point(Math.Min(X(i) - label.Width / 2, Bounds.Width - label.Width), axisY + 5));
        }
        if (_hover is { } hoverIndex) DrawTip(context, hoverIndex);
    }

    private void DrawTrack(DrawingContext context, Track track, Rect plot)
    {
        var values = _points.Select(track.Value).ToList();
        var seconds = track.Second is null ? null : _points.Select(track.Second).ToList();
        var all = values.Concat(seconds ?? []).Where(v => v is not null).Select(v => v!.Value).ToList();
        double lo, hi;
        if (track.Line) { lo = all.Min() - 5; hi = all.Max() + 5; }
        else { lo = 0; hi = ChartKit.NiceMax(all.Max()); }
        double Y(double v) => plot.Bottom - plot.Height * (v - lo) / (hi - lo);

        foreach (var tick in new[] { lo, (lo + hi) / 2, hi })
        {
            context.DrawLine(ChartKit.GridPen, new Point(plot.X, Y(tick)), new Point(plot.Right, Y(tick)));
            var label = ChartKit.Text(ChartKit.Num(Math.Round(tick)), 9, ChartKit.Subtle);
            context.DrawText(label, new Point(plot.X - 6 - label.Width, Y(tick) - label.Height / 2));
        }
        var slot = plot.Width / _points.Count;
        if (!track.Line)
        {
            var width = Math.Max(1.5, Math.Min(18, slot * 0.7));
            for (var i = 0; i < values.Count; i++)
                if (values[i] is { } v && v > 0)
                    context.DrawRectangle(track.Brush, null, new Rect(X(i) - width / 2, Y(v), width, plot.Bottom - Y(v)), 2, 2);
            return;
        }
        DrawLine(context, values, track.Brush, Y, dashed: false);
        if (seconds is not null) DrawLine(context, seconds, track.SecondBrush!, Y, dashed: true);
    }

    /// <summary>Joins consecutive readings only; a missing day breaks the line instead of being bridged.</summary>
    private void DrawLine(DrawingContext context, List<double?> values, IBrush brush, Func<double, double> y, bool dashed)
    {
        var pen = new Pen(brush, 2, dashed ? new DashStyle([5, 4], 0) : null);
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is not { } v) continue;
            if (i + 1 < values.Count && values[i + 1] is { } next) context.DrawLine(pen, new Point(X(i), y(v)), new Point(X(i + 1), y(next)));
            context.DrawEllipse(brush, null, new Point(X(i), y(v)), dashed ? 2.5 : 3, dashed ? 2.5 : 3);
        }
    }

    private void DrawTip(DrawingContext context, int index)
    {
        var point = _points[index];
        var lines = new List<(string Text, IBrush Brush, bool Bold)> { (ChartKit.Date(point.Day).ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture), ChartKit.TextBrush, true) };
        if (_byDay.TryGetValue(point.Day, out var markers)) lines.AddRange(markers.Select(m => ("• " + m.Title, ChartKit.For(m.Severity), false)));
        if (point.JournalMinutes is { } journal) lines.Add(($"Journal {ChartKit.Num(journal)} min writing", ChartKit.Good, false));
        if (!point.Archived) lines.Add(("Not imported", ChartKit.Subtle, false));
        else
        {
            if (point.ActivityMinutes is > 0) lines.Add(($"Activity {ChartKit.Num(point.ActivityMinutes.Value)} min" + (point.DistanceKm is { } km ? $" · {ChartKit.Num(km)} km" : ""), ChartKit.Muted, false));
            if (point.HeartAvg is { } hr) lines.Add(($"Heart rate {ChartKit.Num(hr)} bpm" + (point.RestingHr is { } rest ? $" (resting {ChartKit.Num(rest)})" : ""), ChartKit.Muted, false));
            if (point.Stress is { } stress) lines.Add(($"Stress {ChartKit.Num(stress)}", ChartKit.Muted, false));
            if (point.Steps is { } steps) lines.Add(($"Steps {ChartKit.Num(steps)}", ChartKit.Muted, false));
            if (point.Intensity is { } intensity) lines.Add(($"Intensity {ChartKit.Num(intensity)} min", ChartKit.Muted, false));
        }
        var texts = lines.Select(l => ChartKit.Text(l.Text, 11, l.Brush, l.Bold)).ToList();
        var width = texts.Max(t => t.Width) + 20;
        var height = texts.Sum(t => t.Height + 2) + 14;
        var x = Math.Clamp(X(index) + 12, 0, Math.Max(0, Bounds.Width - width));
        context.DrawRectangle(ChartKit.TipFill, new Pen(Brush.Parse("#2C4447"), 1), new Rect(x, LaneHeight + 4, width, height), 6, 6);
        var yy = LaneHeight + 11;
        foreach (var t in texts) { context.DrawText(t, new Point(x + 10, yy)); yy += t.Height + 2; }
    }
}

/// <summary>Sessions by start hour (local time): hours before the night window ends in purple, from 20:00 in amber.</summary>
public sealed class HourBarsCanvas : Control
{
    private readonly int[] _byHour;
    public HourBarsCanvas(int[] byHour) { _byHour = byHour; ClipToBounds = true; }
    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 360 : availableSize.Width, 110);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var hour = (int)(e.GetPosition(this).X / (Bounds.Width / 24));
        ToolTip.SetTip(this, hour is >= 0 and < 24 ? $"{hour:00}:00 · {_byHour[hour]} session{(_byHour[hour] == 1 ? "" : "s")}" : null);
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size)); // a transparent fill makes the whole canvas receive pointer events
        var slot = Bounds.Width / 24;
        var peak = Math.Max(1, _byHour.Max());
        var baseline = Bounds.Height - 16;
        for (var hour = 0; hour < 24; hour++)
        {
            var brush = hour >= 20 ? ChartKit.Warn : hour < Insights.NightEndHour ? ChartKit.Stress : ChartKit.Vital;
            if (_byHour[hour] > 0)
            {
                var h = Math.Max(4, (baseline - 4) * _byHour[hour] / peak);
                context.DrawRectangle(brush, null, new Rect(hour * slot + slot * 0.15, baseline - h, slot * 0.7, h), 2, 2);
            }
            if (hour % 6 == 0) context.DrawText(ChartKit.Text(hour.ToString(), 9, ChartKit.Subtle), new Point(hour * slot + 2, baseline + 3));
        }
        context.DrawLine(ChartKit.AxisPen, new Point(0, baseline), new Point(Bounds.Width, baseline));
    }
}

/// <summary>
/// Daily readings spread across the full width, one slot per day that HAS a reading. Days without a reading are not drawn
/// (no zero bars), and the date under each slot says which day it is.
/// </summary>
public sealed class ValuesCanvas : Control
{
    private const double Left = 38, Right = 6, Top = 8, Bottom = 22, ChartHeight = 190;
    private readonly IReadOnlyList<(string Day, double Value)> _points;
    private readonly bool _line;
    private readonly IBrush _brush;
    private readonly string _unit;
    private readonly HashSet<string> _estimated;
    private int? _hover;

    /// <param name="estimated">Days whose value is an estimate rather than a watch reading: drawn as a pale outlined bar.</param>
    public ValuesCanvas(IReadOnlyList<(string Day, double Value)> points, bool line, IBrush brush, string unit, HashSet<string>? estimated = null)
    { _points = points; _line = line; _brush = brush; _unit = unit; _estimated = estimated ?? []; ClipToBounds = true; }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, ChartHeight);
    private Rect Plot => new(Left, Top, Math.Max(10, Bounds.Width - Left - Right), ChartHeight - Top - Bottom);
    private double X(int i) => Plot.X + (i + 0.5) * Plot.Width / _points.Count;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var i = (int)Math.Floor((e.GetPosition(this).X - Plot.X) / (Plot.Width / _points.Count));
        var hover = i >= 0 && i < _points.Count ? i : (int?)null;
        if (hover == _hover) return;
        _hover = hover;
        ToolTip.SetTip(this, hover is { } h ? $"{ChartKit.Date(_points[h].Day):ddd d MMM yyyy}: {ChartKit.Num(_points[h].Value)} {_unit}{(_estimated.Contains(_points[h].Day) ? " (estimate from sessions)" : "")}" : null);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); _hover = null; InvalidateVisual(); }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size)); // a transparent fill makes the whole canvas receive pointer events
        var plot = Plot;
        double lo = 0, hi = ChartKit.NiceMax(_points.Max(p => p.Value));
        if (_line) { lo = Math.Floor(_points.Min(p => p.Value) - 5); hi = Math.Ceiling(_points.Max(p => p.Value) + 5); if (hi - lo < 10) hi = lo + 10; }
        double Y(double v) => plot.Bottom - plot.Height * (v - lo) / (hi - lo);
        foreach (var tick in new[] { lo, (lo + hi) / 2, hi })
        {
            context.DrawLine(ChartKit.GridPen, new Point(plot.X, Y(tick)), new Point(plot.Right, Y(tick)));
            var label = ChartKit.Text(ChartKit.Num(Math.Round(tick)), 10, ChartKit.Subtle);
            context.DrawText(label, new Point(plot.X - 6 - label.Width, Y(tick) - label.Height / 2));
        }
        var slot = plot.Width / _points.Count;
        for (var i = 0; i < _points.Count; i++)
        {
            var brush = i == _hover ? Brush.Parse("#E8F0EE") : _brush;
            if (_line)
            {
                // Dots only: the days between two readings have no value, so no line is drawn across them.
                context.DrawEllipse(brush, null, new Point(X(i), Y(_points[i].Value)), 4.5, 4.5);
            }
            else
            {
                var width = Math.Max(3, Math.Min(26, slot * 0.7));
                var bar = new Rect(X(i) - width / 2, Y(_points[i].Value), width, plot.Bottom - Y(_points[i].Value));
                if (_estimated.Contains(_points[i].Day)) context.DrawRectangle(new SolidColorBrush(((ISolidColorBrush)_brush).Color, i == _hover ? 0.45 : 0.22), new Pen(_brush, 1), bar, 3, 3);
                else context.DrawRectangle(brush, null, bar, 3, 3);
            }
        }
        context.DrawLine(ChartKit.AxisPen, new Point(plot.X, plot.Bottom), new Point(plot.Right, plot.Bottom));
        var step = Math.Max(1, (int)Math.Ceiling(_points.Count / Math.Max(1, Math.Floor(plot.Width / 52))));
        foreach (var i in Enumerable.Range(0, _points.Count).Where(i => i % step == 0 && _points.Count - 1 - i >= step * 0.75).Append(_points.Count - 1).Distinct())
        {
            var label = ChartKit.Text(ChartKit.Date(_points[i].Day).ToString("d MMM", CultureInfo.CurrentCulture), 10, ChartKit.Subtle);
            context.DrawText(label, new Point(Math.Clamp(X(i) - label.Width / 2, 0, Math.Max(0, Bounds.Width - label.Width)), plot.Bottom + 5));
        }
    }
}
