using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// Month calendar of the archive — the Avalonia equivalent of the real app's
/// <c>CalendarNav.tsx</c>: a 7-column grid, days with archived data highlighted, selected day
/// picked out, month navigation. Activity days show their sport's icon, days with only readings
/// a dot, and days with a journal entry a pencil (see <see cref="CalendarIcons"/>).
/// </summary>
public partial class SidebarView : UserControl
{
    private static readonly string[] Weekdays = ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"];

    private readonly MainWindow _owner;
    private DateOnly _month;
    private Dictionary<DateOnly, List<Activity>> _activities = [];

    public SidebarView(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;

        var days = _owner.Archive.ListDays().ToList();
        var latest = days.Count > 0 ? days[0] : DateOnly.FromDateTime(DateTime.UtcNow);
        _month = new DateOnly(latest.Year, latest.Month, 1);

        PrevButton.Click += (_, _) => { _month = _month.AddMonths(-1); Draw(); };
        NextButton.Click += (_, _) => { _month = _month.AddMonths(1); Draw(); };

        AddLegend(CalendarIcons.Make(DayIcon.Cycling, 11, Brush("HmVital")), "activity");
        AddLegend(CalendarIcons.Make(DayIcon.Strength, 11, Brush("HmVital")), "gym");
        AddLegend(CalendarIcons.Make(DayIcon.Journal, 11, JournalBrush), "journal");
        AddLegend(MakeDot(Brush("HmSubtle")), "health");

        ArchiveRootLabel.Text = $"Root: {_owner.Archive.ArchiveRoot}";
        Refresh();
    }

    /// <summary>Redraws the calendar at the selected day's month.</summary>
    public void Refresh()
    {
        if (_owner.SelectedDay is { } selected) _month = new DateOnly(selected.Year, selected.Month, 1);
        Draw();
    }

    /// <summary>The activities to draw icons for, passed on whenever the dashboard has read the archive.</summary>
    public void ShowActivities(IEnumerable<DayData> days)
    {
        _activities = days.Where(d => d.Activities.Count > 0).ToDictionary(d => DateOnly.ParseExact(d.Day, "yyyy-MM-dd"), d => d.Activities);
        Draw(); // not Refresh: keep the month being looked at
    }

    private static readonly IBrush JournalBrush = Avalonia.Media.Brush.Parse("#B79CFF");
    private static IBrush? Brush(string key) => Avalonia.Application.Current!.FindResource(key) as IBrush;
    private static Ellipse MakeDot(IBrush? fill) => new() { Width = 4, Height = 4, Fill = fill, VerticalAlignment = VerticalAlignment.Center };

    private void AddLegend(Control icon, string text) => Legend.Children.Add(new StackPanel
    {
        Orientation = Orientation.Horizontal, Spacing = 4,
        Children = { icon, new TextBlock { Text = text, FontSize = 10, Foreground = Brush("HmSubtle") } },
    });

    /// <summary>The day number over its icons: the first sport, how many activities when there are several, and the journal pencil.</summary>
    private StackPanel MakeDay(DateOnly date, bool hasData, bool hasJournal)
    {
        var onSelected = date == _owner.SelectedDay ? Brush("HmOnVital") : null;
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, HorizontalAlignment = HorizontalAlignment.Center };
        if (_activities.GetValueOrDefault(date) is { } activities)
        {
            icons.Children.Add(CalendarIcons.Make(CalendarIcons.For(activities[0]), 12, onSelected ?? Brush("HmVital")));
            if (activities.Count > 1)
                icons.Children.Add(new TextBlock { Text = $"{activities.Count}", FontSize = 8, FontWeight = FontWeight.ExtraBold, Foreground = onSelected ?? Brush("HmBorderline"), VerticalAlignment = VerticalAlignment.Center });
        }
        else if (hasData) icons.Children.Add(MakeDot(onSelected ?? Brush("HmSubtle")));
        if (hasJournal) icons.Children.Add(CalendarIcons.Make(DayIcon.Journal, 11, onSelected ?? JournalBrush));
        return new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock { Text = date.Day.ToString(), FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                // Three things side by side only just fit a day, so shrink rather than clip them.
                new Viewbox { Height = 13, StretchDirection = StretchDirection.DownOnly, Child = icons },
            },
        };
    }

    private string DescribeDay(DateOnly date, bool hasData, bool hasJournal)
    {
        var parts = _activities.GetValueOrDefault(date) is { } activities ? activities.Select(a => a.Workout is { } w ? w.Title : a.Sport).ToList()
            : hasData ? ["health data"] : [];
        if (hasJournal) parts.Add("journal entry");
        return $"{date:d MMMM}: {(parts.Count > 0 ? string.Join(", ", parts) : "no data")}";
    }

    private void Draw()
    {
        var days = _owner.Archive.ListDays().ToList();
        var daySet = days.ToHashSet();
        var journalSet = _owner.Archive.ListJournalDays().ToHashSet();
        var today = DateOnly.FromDateTime(DateTime.Today);

        EmptyLabel.IsVisible = days.Count == 0;

        MonthLabel.Text = _month.ToString("MMMM yyyy");
        var activeCount = days.Count(d => d.Year == _month.Year && d.Month == _month.Month);
        SubLabel.Text = activeCount > 0 ? $"{activeCount} active {(activeCount == 1 ? "day" : "days")}" : "No activities";
        var known = days.Concat(journalSet).Append(today).ToList();
        var earliestMonth = new DateOnly(known.Min().Year, known.Min().Month, 1);
        var latestMonth = new DateOnly(known.Max().Year, known.Max().Month, 1); // never past this month: nothing to write about the future
        PrevButton.IsEnabled = _month > earliestMonth;
        NextButton.IsEnabled = _month < latestMonth;

        CalendarGrid.Children.Clear();
        foreach (var wd in Weekdays)
            CalendarGrid.Children.Add(new TextBlock { Classes = { "hm-weekday" }, Text = wd });

        var lead = ((int)new DateTime(_month.Year, _month.Month, 1).DayOfWeek + 6) % 7; // Monday-first
        for (var i = 0; i < lead; i++) CalendarGrid.Children.Add(new Border());

        var daysInMonth = DateTime.DaysInMonth(_month.Year, _month.Month);
        for (var d = 1; d <= daysInMonth; d++)
        {
            var date = new DateOnly(_month.Year, _month.Month, d);
            var hasData = daySet.Contains(date);
            var btn = new Button
            {
                Classes = { "hm-day" },
                Height = 34,
                Margin = new Avalonia.Thickness(1),
                Content = MakeDay(date, hasData, journalSet.Contains(date)),
            };
            if (hasData || journalSet.Contains(date)) btn.Classes.Add("has-data");
            if (_activities.ContainsKey(date)) btn.Classes.Add("has-activity");
            ToolTip.SetTip(btn, DescribeDay(date, hasData, journalSet.Contains(date)));
            if (date == _owner.SelectedDay) btn.Classes.Add("selected");
            if (hasData || journalSet.Contains(date) || date <= today)
            {
                var captured = date;
                btn.Click += (_, _) => _owner.SelectDay(captured);
            }
            else
            {
                btn.IsEnabled = false;
                btn.Opacity = 0.3; // days that have not happened yet
            }
            CalendarGrid.Children.Add(btn);
        }
    }
}
