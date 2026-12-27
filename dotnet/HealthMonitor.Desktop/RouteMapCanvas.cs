using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// A pan-and-zoom street map with one route on it. Focus areas are highlighted on the route, and each has
/// a numbered fly-out: a box in the left or right margin joined to its stretch by a leader line.
/// </summary>
public sealed class RouteMapCanvas : Control
{
    private const double TileSize = 256, BoxPadding = 10, BoxGap = 8, Edge = 10;
    private const double MinZoom = 3, MaxZoom = 19, DetailZoomIn = 3;
    private const int HeartBuckets = 12;

    private static readonly Color FocusColor = Color.Parse("#E879F9"); // outside the blue-to-red effort scale
    private static readonly IBrush Ground = Brush.Parse("#081012"), Dim = Brush.Parse("#4D081012"), Box = Brush.Parse("#F0111E21"), BoxActive = Brush.Parse("#F01D3134");
    private static readonly IBrush TextBrush = Brush.Parse("#E8F0EE"), Muted = Brush.Parse("#9DB1AE"), FocusBrush = new SolidColorBrush(FocusColor), Dark = Brush.Parse("#081012");
    private static readonly IPen Casing = Line(Brush.Parse("#CC081012"), 9), Plain = Line(Brush.Parse("#5ED3B5"), 4.5), Halo = Line(new SolidColorBrush(FocusColor, 0.6), 18);
    private static readonly IPen Leader = new Pen(FocusBrush, 1.5), LeaderCasing = new Pen(Brush.Parse("#B3081012"), 4), BoxLine = new Pen(Brush.Parse("#2C4447"), 1), BoxLineActive = new Pen(FocusBrush, 2);
    private static readonly Geometry Arrow = Geometry.Parse("M7,0 L-5,-5.5 L-2,0 L-5,5.5 Z");
    private static readonly IPen ArrowLine = new Pen(Dark, 1, lineJoin: PenLineJoin.Round);
    private static readonly Typeface Regular = new("Sans Serif"), Bold = new("Sans Serif", weight: FontWeight.Bold);

    private sealed record Callout(FocusArea Area, int Number, bool Left, Point Anchor) { public Rect Bounds { get; set; } }

    private readonly MapTiles _tiles = new();
    private readonly List<TrackPoint> _track;
    private readonly Point[] _world; // Web Mercator, 0..1 across the whole world
    private readonly List<(Point At, string Label)> _distanceMarks = [];
    private readonly List<Callout> _callouts = [];
    private readonly (double Low, double High)? _heart;
    private HashSet<MapTiles.Key> _wanted = [];

    private Point _center;
    private double _zoom, _fitZoom;
    private bool _moved;
    private int? _selected;
    private Point? _dragFrom;
    private bool _dragging;
    private bool _showTiles = true, _showHeart = true;

    public RouteMapCanvas(List<TrackPoint> track, IReadOnlyList<FocusArea> areas, (double Low, double High)? heart)
    {
        _track = track;
        _heart = heart;
        _world = track.Select(ToWorld).ToArray();
        ClipToBounds = true;
        Focusable = true;

        var distance = RouteFocus.CumulativeMeters(track);
        var step = new[] { 1000.0, 2000, 5000, 10000, 20000, 50000 }.FirstOrDefault(s => distance[^1] / s <= 10, 100000);
        for (int i = 1, next = 1; i < track.Count; i++)
            while (distance[i] >= next * step) { _distanceMarks.Add((_world[i], $"{next * step / 1000:0}")); next++; }

        // Sides are settled once, from the route's shape, so boxes do not jump about while panning.
        var placed = areas.Select((area, i) =>
        {
            var middle = (distance[area.StartIndex] + distance[area.EndIndex]) / 2;
            var at = area.StartIndex;
            while (at < area.EndIndex && distance[at] < middle) at++;
            return (area, number: i + 1, anchor: _world[at]);
        }).OrderBy(p => p.anchor.X).ToList();
        for (var i = 0; i < placed.Count; i++)
            _callouts.Add(new Callout(placed[i].area, placed[i].number, i < (placed.Count + 1) / 2, placed[i].anchor));
        _callouts.Sort((a, b) => a.Anchor.Y.CompareTo(b.Anchor.Y));

        _tiles.Changed += InvalidateVisual;
    }

    public bool ShowTiles { get => _showTiles; set { _showTiles = value; InvalidateVisual(); } }
    public bool ShowHeart { get => _showHeart; set { _showHeart = value; InvalidateVisual(); } }

    public void ShowWholeRoute() { _moved = false; _selected = null; FitRoute(); InvalidateVisual(); }
    public void ZoomBy(double levels) => ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), levels);

    // ---- Coordinates ----

    private static Point ToWorld(TrackPoint p)
    {
        var sin = Math.Clamp(Math.Sin(p.Lat * Math.PI / 180), -0.9999, 0.9999);
        return new Point((p.Lon + 180) / 360, 0.5 - Math.Log((1 + sin) / (1 - sin)) / (4 * Math.PI));
    }
    private double WorldPixels => TileSize * Math.Pow(2, _zoom);
    private Point ToScreen(Point world) => new((world.X - _center.X) * WorldPixels + Bounds.Width / 2, (world.Y - _center.Y) * WorldPixels + Bounds.Height / 2);
    private Point FromScreen(Point screen) => new((screen.X - Bounds.Width / 2) / WorldPixels + _center.X, (screen.Y - Bounds.Height / 2) / WorldPixels + _center.Y);

    private double BoxWidth => Math.Clamp(Bounds.Width * 0.25, 130, 220);
    private double SideMargin(bool left) => _callouts.Any(c => c.Left == left) ? BoxWidth + Edge + 34 : 30;

    private void FitRoute() { Fit(0, _world.Length - 1, 17); _fitZoom = _zoom; }

    /// <summary>Centre part of the route in the space between the two columns of boxes.</summary>
    private void Fit(int from, int to, double maxZoom)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var points = _world.AsSpan(from, to - from + 1);
        double minX = 1, maxX = 0, minY = 1, maxY = 0;
        foreach (var p in points) { minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y); }
        double left = SideMargin(true), right = SideMargin(false);
        var width = Math.Max(80, Bounds.Width - left - right);
        var height = Math.Max(80, Bounds.Height - 70);
        var scale = Math.Min(width / Math.Max(maxX - minX, 1e-9), height / Math.Max(maxY - minY, 1e-9));
        _zoom = Math.Clamp(Math.Log2(scale / TileSize), MinZoom, maxZoom);
        _center = new Point((minX + maxX) / 2 - (left - right) / 2 / WorldPixels, (minY + maxY) / 2);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (!_moved) FitRoute();
        InvalidateVisual();
    }

    // ---- Interaction ----

    private void ZoomAt(Point screen, double levels)
    {
        var before = FromScreen(screen);
        _zoom = Math.Clamp(_zoom + levels, MinZoom, MaxZoom);
        var after = FromScreen(screen);
        _center += before - after;
        _moved = true;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // Plain scrolling belongs to the page the map sits in.
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        ZoomAt(e.GetPosition(this), e.Delta.Y * 0.5);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var at = e.GetPosition(this);
        if (_callouts.FirstOrDefault(c => c.Bounds.Contains(at)) is { } hit)
        {
            if (_selected == hit.Number) { ShowWholeRoute(); return; }
            _selected = hit.Number;
            _moved = true;
            Fit(hit.Area.StartIndex, hit.Area.EndIndex, 17);
            InvalidateVisual();
        }
        else if (e.ClickCount == 2) ZoomAt(at, 1);
        else _dragFrom = at;
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_dragFrom is { } from)
        {
            var delta = at - from;
            if (!_dragging && Math.Abs(delta.X) + Math.Abs(delta.Y) < 4) return;
            _dragging = _moved = true;
            _center -= delta / WorldPixels;
            _dragFrom = at;
            InvalidateVisual();
        }
        else Cursor = new Cursor(_callouts.Any(c => c.Bounds.Contains(at)) ? StandardCursorType.Hand : StandardCursorType.Arrow);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); _dragFrom = null; _dragging = false; }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); _dragFrom = null; _dragging = false; }

    // ---- Drawing ----

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        context.FillRectangle(Ground, all);
        if (_showTiles) { DrawTiles(context); context.FillRectangle(Dim, all); }

        var screen = _world.Select(ToScreen).ToArray();
        foreach (var c in _callouts) DrawLine(context, Halo, screen, c.Area.StartIndex, c.Area.EndIndex);
        DrawLine(context, Casing, screen, 0, screen.Length - 1);
        if (_showHeart && _heart is { } heart) DrawHeart(context, screen, heart);
        else DrawLine(context, Plain, screen, 0, screen.Length - 1);

        DrawArrows(context, screen);
        foreach (var (at, label) in _distanceMarks)
        {
            var p = ToScreen(at);
            context.DrawEllipse(Dark, new Pen(Muted, 1), p, 9, 9);
            Center(context, Text(label, 9, TextBrush, Bold), p);
        }
        context.DrawEllipse(Brushes.White, new Pen(Dark, 2), screen[0], 7, 7);
        context.DrawEllipse(Dark, new Pen(Brushes.White, 2), screen[^1], 7, 7);
        DrawCallouts(context);

        var note = _showTiles ? _tiles.Unavailable ? "Street map unavailable. Check your connection." : "© OpenStreetMap contributors" : null;
        if (note is not null)
        {
            var text = Text(note, 10, TextBrush, Regular);
            var at = new Point((Bounds.Width - text.Width) / 2, Bounds.Height - text.Height - 4);
            context.FillRectangle(new SolidColorBrush(Color.Parse("#B3081012")), new Rect(at.X - 6, at.Y - 2, text.Width + 12, text.Height + 6), 4);
            context.DrawText(text, at);
        }
    }

    private void DrawTiles(DrawingContext context)
    {
        var zoom = (int)Math.Clamp(Math.Round(_zoom + Math.Log2(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1)), 0, MaxZoom);
        var count = 1 << zoom;
        Point min = FromScreen(default), max = FromScreen(new Point(Bounds.Width, Bounds.Height));
        int Index(double world) => Math.Clamp((int)Math.Floor(world * count), 0, count - 1);
        var keys = new HashSet<MapTiles.Key>();
        for (var x = Index(min.X); x <= Index(max.X); x++)
            for (var y = Index(min.Y); y <= Index(max.Y); y++) keys.Add(new MapTiles.Key(zoom, x, y));
        _wanted = keys;

        foreach (var key in keys)
        {
            var target = new Rect(ToScreen(new Point(key.X / (double)count, key.Y / (double)count)), ToScreen(new Point((key.X + 1.0) / count, (key.Y + 1.0) / count)));
            if (_tiles.Get(key, k => _wanted.Contains(k)) is { } bitmap) { context.DrawImage(bitmap, target.Inflate(0.3)); continue; }
            // Until it arrives, enlarge the matching part of a coarser tile already on hand.
            for (var up = 1; up <= 5 && up <= zoom; up++)
            {
                if (_tiles.Peek(new MapTiles.Key(zoom - up, key.X >> up, key.Y >> up)) is not { } parent) continue;
                var part = parent.Size.Width / (1 << up);
                context.DrawImage(parent, new Rect((key.X & ((1 << up) - 1)) * part, (key.Y & ((1 << up) - 1)) * part, part, part), target.Inflate(0.3));
                break;
            }
        }
    }

    private void DrawHeart(DrawingContext context, Point[] screen, (double Low, double High) range)
    {
        int Bucket(double? bpm) => bpm is { } v ? (int)Math.Round(Math.Clamp((v - range.Low) / (range.High - range.Low), 0, 1) * HeartBuckets) : -1;
        IBrush Colour(int bucket) => new SolidColorBrush(bucket < 0 ? RouteMapView.NoHeart : RouteMapView.HeartColor(bucket / (double)HeartBuckets));
        int Segment(int i) => Bucket((_track[i - 1].HeartRateBpm, _track[i].HeartRateBpm) switch { ({ } a, { } b) => (a + b) / 2, var (a, b) => a ?? b });

        // Neighbouring segments of one colour are drawn as one line.
        for (var i = 1; i < screen.Length;)
        {
            int from = i - 1, bucket = Segment(i);
            while (++i < screen.Length && Segment(i) == bucket) { }
            DrawLine(context, Line(Colour(bucket), 5), screen, from, i - 1);
        }

        if (_zoom - _fitZoom < DetailZoomIn) return;
        var visible = Enumerable.Range(0, screen.Length).Where(i => new Rect(Bounds.Size).Contains(screen[i])).ToList();
        var step = Math.Max(1, visible.Count / 300);
        for (var i = 0; i < visible.Count; i += step)
            context.DrawEllipse(Colour(Bucket(_track[visible[i]].HeartRateBpm)), new Pen(Brushes.White, 1), screen[visible[i]], 4, 4);
    }

    /// <summary>
    /// Evenly spaced arrows showing the way of travel. They sit just left of it, so going out and coming back
    /// along one road gives two separate rows. Same rules as src/renderer/directionArrows.ts.
    /// </summary>
    private void DrawArrows(DrawingContext context, Point[] screen)
    {
        const double spacing = 60, offset = 13, reach = 8, clear = 17;
        var along = new double[screen.Length];
        for (var i = 1; i < screen.Length; i++) along[i] = along[i - 1] + Point.Distance(screen[i - 1], screen[i]);
        var segment = 1;
        Point At(double distance)
        {
            while (segment < screen.Length - 1 && along[segment] < distance) segment++;
            while (segment > 1 && along[segment - 1] > distance) segment--;
            var length = along[segment] - along[segment - 1];
            return screen[segment - 1] + (screen[segment] - screen[segment - 1]) * (length > 0 ? (distance - along[segment - 1]) / length : 0);
        }

        var view = new Rect(Bounds.Size).Inflate(20);
        var taken = _distanceMarks.Select(m => ToScreen(m.At)).Append(screen[0]).Append(screen[^1]).ToList();
        for (var d = spacing / 2; d < along[^1]; d += spacing)
        {
            var middle = At(d);
            if (!view.Contains(middle)) continue;
            Point from = At(Math.Max(0, d - reach)), to = At(Math.Min(along[^1], d + reach));
            var length = Point.Distance(from, to);
            if (length < reach) continue; // doubling back on itself: no clear direction here
            var way = (to - from) / length;
            var at = new Point(middle.X + way.Y * offset, middle.Y - way.X * offset);
            if (taken.Any(p => Point.Distance(p, at) < clear)) continue;
            taken.Add(at);
            using (context.PushTransform(new Matrix(way.X, way.Y, -way.Y, way.X, at.X, at.Y))) context.DrawGeometry(Brushes.White, ArrowLine, Arrow);
        }
    }

    private void DrawCallouts(DrawingContext context)
    {
        foreach (var left in new[] { true, false }) PlaceBoxes(_callouts.Where(c => c.Left == left).ToList(), left);

        var view = new Rect(Bounds.Size);
        foreach (var c in _callouts)
        {
            var at = ToScreen(c.Anchor);
            if (!view.Contains(at)) continue; // scrolled out of sight: nothing to point at
            var edge = new Point(c.Left ? c.Bounds.Right : c.Bounds.Left, c.Bounds.Center.Y);
            var elbow = edge.WithX(edge.X + (c.Left ? 16 : -16));
            foreach (var pen in new[] { LeaderCasing, Leader }) { context.DrawLine(pen, edge, elbow); context.DrawLine(pen, elbow, at); }
        }
        foreach (var c in _callouts)
        {
            var at = ToScreen(c.Anchor);
            if (view.Contains(at)) DrawBadge(context, at, c.Number);
        }
        foreach (var c in _callouts)
        {
            var active = _selected == c.Number;
            context.DrawRectangle(active ? BoxActive : Box, active ? BoxLineActive : BoxLine, c.Bounds, 8, 8);
            var y = c.Bounds.Y + BoxPadding;
            DrawBadge(context, new Point(c.Bounds.X + BoxPadding + 9, y + 9), c.Number);
            foreach (var (text, indent) in BoxText(c)) { context.DrawText(text, new Point(c.Bounds.X + BoxPadding + indent, y)); y += text.Height + 4; }
        }
    }

    private (FormattedText Text, double Indent)[] BoxText(Callout c)
    {
        var width = BoxWidth - BoxPadding * 2;
        // Keep each figure and its unit together: lines may only break between figures.
        var metrics = $"At {(c.Area.StartMeters / 1000).ToString("0.0", CultureInfo.InvariantCulture)} km · {c.Area.Metrics}"
            .Replace(" · ", "\n").Replace(' ', '\u00A0').Replace("/", "\u2060/\u2060").Replace("\n", "\u00A0· ");
        return
        [
            (Text(c.Area.Title, 12.5, TextBrush, Bold, width - 26), 26),
            (Text(metrics, 11, FocusBrush, Regular, width), 0),
            (Text(c.Area.Advice, 11, Muted, Regular, width), 0),
        ];
    }

    /// <summary>Stack one column of boxes, each as near to its stretch as the others allow.</summary>
    private void PlaceBoxes(List<Callout> column, bool left)
    {
        var x = left ? Edge : Bounds.Width - Edge - BoxWidth;
        var heights = column.Select(c => BoxText(c).Sum(t => t.Text.Height + 4) - 4 + BoxPadding * 2).ToList();

        // Boxes that would overlap are merged into a block centred on the average of where they want to be.
        var blocks = new List<(int First, double Offsets, double Height, int Count)>();
        double Top((int First, double Offsets, double Height, int Count) b) => b.Offsets / b.Count;
        for (var i = 0; i < column.Count; i++)
        {
            var block = (First: i, Offsets: ToScreen(column[i].Anchor).Y - heights[i] / 2, Height: heights[i], Count: 1);
            while (blocks.Count > 0 && Top(blocks[^1]) + blocks[^1].Height + BoxGap > Top(block))
            {
                var above = blocks[^1];
                blocks.RemoveAt(blocks.Count - 1);
                block = (above.First, above.Offsets + block.Offsets - block.Count * (above.Height + BoxGap), above.Height + BoxGap + block.Height, above.Count + block.Count);
            }
            blocks.Add(block);
        }

        // Then keep every box inside the map: push down from the top edge, and up from the bottom one.
        var tops = new double[column.Count];
        foreach (var b in blocks)
            for (int i = b.First, n = 0; n < b.Count; i++, n++) tops[i] = n == 0 ? Top(b) : tops[i - 1] + heights[i - 1] + BoxGap;
        for (var i = 0; i < tops.Length; i++) tops[i] = Math.Max(tops[i], i == 0 ? Edge : tops[i - 1] + heights[i - 1] + BoxGap);
        for (var i = tops.Length - 1; i >= 0; i--) tops[i] = Math.Min(tops[i], (i == tops.Length - 1 ? Bounds.Height - Edge : tops[i + 1] - BoxGap) - heights[i]);
        for (var i = 0; i < tops.Length; i++) column[i].Bounds = new Rect(x, tops[i], BoxWidth, heights[i]);
    }

    private static Pen Line(IBrush brush, double width) => new(brush, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

    private static void DrawLine(DrawingContext context, IPen pen, Point[] points, int from, int to)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(points[from], false);
            for (var i = from + 1; i <= to; i++) path.LineTo(points[i]);
            path.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
    }

    private static void DrawBadge(DrawingContext context, Point at, int number)
    {
        context.DrawEllipse(FocusBrush, new Pen(Dark, 1.5), at, 9.5, 9.5);
        Center(context, Text($"{number}", 11, Dark, Bold), at);
    }
    private static void Center(DrawingContext context, FormattedText text, Point at) => context.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
    private static FormattedText Text(string text, double size, IBrush brush, Typeface face, double maxWidth = double.PositiveInfinity)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush);
        if (double.IsFinite(maxWidth)) formatted.MaxTextWidth = maxWidth;
        return formatted;
    }
}
