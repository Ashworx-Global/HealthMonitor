using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// "At a glance" on a day's summary: steps, time active, overnight and journal side by side, with a tick for what was
/// on track. Missing readings say so quietly; they are never drawn as a failure.
/// </summary>
public sealed class DayScoreView : UserControl
{
    private readonly Func<int, Task> _setGoal;
    private readonly int _stepsGoal;

    public DayScoreView(DayScore score, int stepsGoal, Func<int, Task> setGoal, DayBadge? badge = null)
    {
        _stepsGoal = stepsGoal; _setGoal = setGoal;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new TextBlock { Classes = { "hm-kicker" }, Text = "AT A GLANCE", VerticalAlignment = VerticalAlignment.Center });
        var headline = new TextBlock { Text = score.Headline, FontWeight = FontWeight.SemiBold, FontSize = 13, Foreground = score.Scored > 0 && score.Met == score.Scored ? ChartKit.Good : ChartKit.TextBrush, [Grid.ColumnProperty] = 1 };
        header.Children.Add(headline);

        StackPanel? badgeRow = null;
        if (badge is { } b)
        {
            badgeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 0, 0, 10), Children =
            {
                BadgeArt.Medal(b.Tier, 30, dim: b.Tier == BadgeTier.None),
                new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
                {
                    new TextBlock { Text = b.Name, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = b.Tier == BadgeTier.None ? ChartKit.Muted : ChartKit.TextBrush },
                    new TextBlock { Text = b.Next, FontSize = 11.5, Foreground = ChartKit.Muted, TextWrapping = TextWrapping.Wrap },
                } },
            } };
        }

        var cards = new WrapPanel { ItemSpacing = 10, LineSpacing = 10 };
        foreach (var item in score.Items) cards.Children.Add(Card(item));
        var panel = new StackPanel { Children = { header } };
        if (badgeRow is not null) panel.Children.Add(badgeRow);
        panel.Children.Add(cards);
        Content = panel;
    }

    private static (string Glyph, IBrush Brush) Mark(ScoreStatus status) => status switch
    {
        ScoreStatus.Met => ("✓", ChartKit.Good),
        ScoreStatus.Partial => ("◐", ChartKit.Warn),
        ScoreStatus.Missed => ("○", ChartKit.Warn),
        ScoreStatus.NoData => ("—", ChartKit.Subtle),
        _ => ("•", ChartKit.Subtle),
    };

    private Control Card(ScoreItem item)
    {
        var (glyph, brush) = Mark(item.Status);
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(new TextBlock { Text = item.Label.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = ChartKit.Subtle });
        top.Children.Add(new TextBlock { Text = glyph, FontSize = 14, FontWeight = FontWeight.Bold, Foreground = brush, [Grid.ColumnProperty] = 1 });

        var stack = new StackPanel { Spacing = 6, Children = { top, new TextBlock { Text = item.Value, FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = item.Status == ScoreStatus.NoData ? ChartKit.Subtle : ChartKit.TextBrush } } };
        if (item.Progress is { } progress)
        {
            var track = new Border { Height = 5, CornerRadius = new CornerRadius(3), Background = ChartKit.Line };
            var fill = new Border { Height = 5, CornerRadius = new CornerRadius(3), Background = brush, HorizontalAlignment = HorizontalAlignment.Left };
            var bar = new Grid { Children = { track, fill } };
            bar.SizeChanged += (_, e) => fill.Width = Math.Max(0, Math.Min(1, progress)) * e.NewSize.Width;
            stack.Children.Add(bar);
        }
        stack.Children.Add(new TextBlock { Text = item.Detail, FontSize = 11.5, Foreground = ChartKit.Muted, TextWrapping = TextWrapping.Wrap });
        if (item.Key == "steps") stack.Children.Add(GoalRow());
        return new Border { Classes = { "hm-row" }, Width = 215, Padding = new Thickness(12, 10), Child = stack };
    }

    private Control GoalRow()
    {
        var box = new TextBox { Text = _stepsGoal.ToString(), Width = 78, FontSize = 12, Padding = new Thickness(6, 3), MinHeight = 26 };
        ToolTip.SetTip(box, "Your daily step goal. Press Enter to save it.");
        async Task Commit()
        {
            if (int.TryParse(box.Text?.Replace(",", "").Trim(), out var goal) && goal is >= 500 and <= 100000 && goal != _stepsGoal) await _setGoal(goal);
            else box.Text = _stepsGoal.ToString();
        }
        box.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await Commit(); } };
        box.LostFocus += async (_, _) => await Commit();
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Goal", FontSize = 11.5, Foreground = ChartKit.Subtle, VerticalAlignment = VerticalAlignment.Center }, box, new TextBlock { Text = "steps", FontSize = 11.5, Foreground = ChartKit.Subtle, VerticalAlignment = VerticalAlignment.Center } } };
    }
}
