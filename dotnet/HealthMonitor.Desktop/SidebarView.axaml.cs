using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace HealthMonitor.Desktop;

/// <summary>
/// Month calendar of the archive — the Avalonia equivalent of the real app's
/// <c>CalendarNav.tsx</c>: a 7-column grid, days with archived data highlighted, selected day
/// picked out, month navigation. Sport icons and the "N active days" activity count are
/// simplified (no sport-icon set yet, see README) but the layout and interaction match.
/// </summary>
public partial class SidebarView : UserControl
{
    private static readonly string[] Weekdays = ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"];

    private readonly MainWindow _owner;
    private DateOnly _month;

    public SidebarView(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;

        var days = _owner.Archive.ListDays().ToList();
        var latest = days.Count > 0 ? days[0] : DateOnly.FromDateTime(DateTime.UtcNow);
        _month = new DateOnly(latest.Year, latest.Month, 1);

        PrevButton.Click += (_, _) => { _month = _month.AddMonths(-1); Draw(); };
        NextButton.Click += (_, _) => { _month = _month.AddMonths(1); Draw(); };

        ArchiveRootLabel.Text = $"Root: {_owner.Archive.ArchiveRoot}";
        Refresh();
    }

    /// <summary>Redraws the calendar at the selected day's month.</summary>
    public void Refresh()
    {
        if (_owner.SelectedDay is { } selected) _month = new DateOnly(selected.Year, selected.Month, 1);
        Draw();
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
                Content = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = d.ToString(), FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                        new StackPanel
                        {
                            Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 3, Margin = new Avalonia.Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
                            Children =
                            {
                                // Green: readings or activities imported for the day. Lilac: you wrote a journal entry.
                                new Ellipse { Width = 4, Height = 4, Fill = hasData ? Brush.Parse("#5ED3B5") : Brushes.Transparent },
                                new Ellipse { Width = 4, Height = 4, Fill = journalSet.Contains(date) ? Brush.Parse("#B79CFF") : Brushes.Transparent },
                            },
                        },
                    },
                },
            };
            if (hasData || journalSet.Contains(date)) btn.Classes.Add("has-data");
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
