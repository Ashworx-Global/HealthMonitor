using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// "Health timeline": all the readings on one date axis with the days worth a look marked on it, then a ranked list of
/// areas to work on and what is going well. Markers come from <see cref="Insights.FindMarkers"/> (recorded activities and
/// verified watch readings only; prompts for attention, not medical advice).
/// </summary>
public sealed class TimelineView : UserControl
{
    private static readonly (string Value, string Label)[] Ranges = [("30", "30 days"), ("90", "90 days"), ("365", "Year"), ("all", "All")];
    private static readonly Dictionary<InsightArea, string> AreaLabel = new() { [InsightArea.Training] = "Training", [InsightArea.Recovery] = "Recovery", [InsightArea.Stress] = "Stress", [InsightArea.Heart] = "Heart" };

    private const double CalloutHeight = 92;
    private readonly MainWindow _owner;
    private readonly IReadOnlyList<DayData> _days;
    private readonly DashboardState _state;
    private readonly IReadOnlyDictionary<string, JournalMeta> _journals;
    private readonly List<Marker> _markers;

    public TimelineView(MainWindow owner, IReadOnlyList<DayData> days, DashboardState state, IReadOnlyDictionary<string, JournalMeta> journals)
    {
        _journals = journals; _owner = owner; _days = days.OrderBy(d => d.Day, StringComparer.Ordinal).ToList(); _state = state;
        _markers = Insights.FindMarkers(_days, _journals);
        Build();
    }

    private void Toggle(string? day) { _state.TimelineFocus = _state.TimelineFocus == day ? null : day; Build(); }

    private void Build()
    {
        if (_days.Count == 0) { Content = null; return; }
        var first = _days[0].Day;
        var last = _days[^1].Day;
        var from = _state.TimelineRange == "all" ? first : new[] { first, Insights.AddDays(last, -(int.Parse(_state.TimelineRange) - 1)) }.Max()!;
        var points = Insights.TimelinePoints(_days, from, last, _journals);
        var visible = _markers.Where(m => string.CompareOrdinal(m.Day, from) >= 0 && string.CompareOrdinal(m.Day, last) <= 0).ToList();
        var improve = visible.Where(m => m.Severity == Severity.Improve).ToList();
        var good = visible.Where(m => m.Severity == Severity.Good).ToList();

        var ranges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom };
        foreach (var (value, label) in Ranges)
        {
            var button = new Button { Classes = { "hm-tab" }, Content = label };
            button.Classes.Set("active", _state.TimelineRange == value);
            button.Click += (_, _) => { _state.TimelineRange = value; Build(); };
            ranges.Children.Add(button);
        }
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 10) };
        var titles = new StackPanel { Children = { new TextBlock { Classes = { "hm-kicker" }, Text = "PATTERNS / TIMELINE" }, new TextBlock { Classes = { "hm-h2" }, Text = "Health timeline", Margin = new Thickness(0, 7, 0, 0) } } };
        Grid.SetColumn(ranges, 1);
        header.Children.Add(titles); header.Children.Add(ranges);

        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        chips.Children.Add(Chip($"{improve.Count} to work on", ChartKit.Warn));
        chips.Children.Add(Chip($"{good.Count} going well", ChartKit.Good));
        foreach (var area in AreaLabel.Keys)
            if (improve.Count(m => m.Area == area) is > 0 and var n) chips.Children.Add(Chip($"{n} {AreaLabel[area].ToLowerInvariant()}", ChartKit.Line));

        var canvas = new TimelineCanvas { HorizontalAlignment = HorizontalAlignment.Stretch };
        canvas.Set(points, visible, _state.TimelineFocus);
        canvas.DayClicked += Toggle;

        var body = new StackPanel { Spacing = 0 };
        body.Children.Add(header);
        body.Children.Add(new TextBlock { Classes = { "hm-subtle" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
            Text = "Everything we have on one time axis. Amber dots mark days to work on, green dots mark what is going well. Click a dot to focus that day across every track." });
        body.Children.Add(chips);
        // The details sit above the chart in a box of fixed height, so clicking a dot neither hides them below the fold nor moves the chart.
        body.Children.Add(_state.TimelineFocus is { } focus && visible.Where(m => m.Day == focus).ToList() is { Count: > 0 } here
            ? FocusCallout(focus, here)
            : new Border { Classes = { "hm-sunken" }, Margin = new Thickness(0, 0, 0, 10), MinHeight = CalloutHeight, Child = new TextBlock { Text = "Click a dot on the marker lane, or an item in the lists below, to see what happened on that day.", Foreground = ChartKit.Muted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap } });
        body.Children.Add(canvas);

        var limit = _state.TimelineShowAll ? int.MaxValue : 6;
        var lists = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Margin = new Thickness(0, 16, 0, 0) };
        var left = MarkerList("Areas to work on", "Nothing flagged in this period.", improve, limit, ChartKit.Warn);
        var right = MarkerList("Going well", "Nothing to celebrate in this period yet.", good, limit, ChartKit.Good);
        right.Margin = new Thickness(18, 0, 0, 0);
        Grid.SetColumn(right, 1);
        lists.Children.Add(left); lists.Children.Add(right);
        body.Children.Add(lists);

        if (improve.Count > 6 || good.Count > 6)
        {
            var more = new Button { Classes = { "hm-secondary" }, Content = _state.TimelineShowAll ? "Show fewer" : "Show all", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            more.Click += (_, _) => { _state.TimelineShowAll = !_state.TimelineShowAll; Build(); };
            body.Children.Add(more);
        }
        body.Children.Add(new TextBlock { Classes = { "hm-subtle" }, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 12, 0, 0),
            Text = "Markers come from your recorded activities and verified watch readings only, and they are prompts for attention rather than medical advice. Days that were never imported are unknown, not rest days." });

        Content = new Border { Classes = { "hm-panel" }, Margin = new Thickness(0, 18, 0, 0), Child = body };
    }

    private Border Chip(string text, IBrush border) => new()
    {
        BorderBrush = border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(99), Padding = new Thickness(10, 3), Margin = new Thickness(0, 0, 8, 6),
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = ChartKit.Muted },
    };

    private Control FocusCallout(string day, List<Marker> here)
    {
        var text = new StackPanel { Spacing = 5 };
        text.Children.Add(new TextBlock { Text = ChartKit.Date(day).ToString("dddd d MMMM yyyy"), FontWeight = FontWeight.Bold, Foreground = ChartKit.TextBrush });
        foreach (var m in here)
            text.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = ChartKit.Muted, Inlines = [new Avalonia.Controls.Documents.Run($"[{AreaLabel[m.Area]}] ") { Foreground = ChartKit.For(m.Severity), FontWeight = FontWeight.Bold }, new Avalonia.Controls.Documents.Run(m.Title + ". ") { FontWeight = FontWeight.Bold, Foreground = ChartKit.TextBrush }, new Avalonia.Controls.Documents.Run(m.Detail)] });
        var open = new Button { Classes = { "hm-secondary" }, Content = "Open this day", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(14, 0, 0, 0) };
        open.Click += (_, _) => { _owner.ScrollToTop(); _owner.SelectDay(DateOnly.ParseExact(day, "yyyy-MM-dd")); };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(open, 1);
        grid.Children.Add(text); grid.Children.Add(open);
        return new Border { Classes = { "hm-sunken" }, Margin = new Thickness(0, 0, 0, 10), MinHeight = CalloutHeight, Child = grid };
    }

    private StackPanel MarkerList(string title, string empty, List<Marker> markers, int limit, IBrush dot)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(new TextBlock { Text = $"{title}  {markers.Count}", FontWeight = FontWeight.Bold, FontSize = 13, Foreground = ChartKit.TextBrush, Margin = new Thickness(0, 0, 0, 6) });
        if (markers.Count == 0) panel.Children.Add(new TextBlock { Classes = { "hm-subtle" }, Text = empty });
        foreach (var m in markers.Take(limit))
        {
            var row = new Button { Classes = { "hm-row" }, Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 10,
                Children =
                {
                    new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = dot, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0) },
                    new StackPanel { Children =
                    {
                        new TextBlock { Text = m.Title, FontWeight = FontWeight.Bold, FontSize = 12.5, Foreground = ChartKit.TextBrush, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = $"{ChartKit.Date(m.Day):ddd d MMM yyyy} · {AreaLabel[m.Area]}", FontSize = 11, Foreground = ChartKit.Muted },
                    } },
                },
            } };
            row.Classes.Set("active", _state.TimelineFocus == m.Day);
            row.Click += (_, _) => Toggle(m.Day);
            panel.Children.Add(row);
        }
        return panel;
    }
}
