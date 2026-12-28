using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>Badge drawing shared by the day header and the collection: a coloured disc with a star, dimmed when none are earned.</summary>
public static class BadgeArt
{
    private static readonly Geometry Star = Geometry.Parse("M12 3l2.7 5.8 6.3.8-4.6 4.4 1.2 6.3L12 17.2 6.4 20.3l1.2-6.3L3 9.6l6.3-.8z");

    public static Color ColorOf(BadgeTier tier) => tier switch
    {
        BadgeTier.Bronze => Color.Parse("#CD7F32"),
        BadgeTier.Silver => Color.Parse("#C4CCD4"),
        BadgeTier.Gold => Color.Parse("#F2C14E"),
        BadgeTier.Platinum => Color.Parse("#7FE0F5"),
        _ => Color.Parse("#34484B"),
    };

    public static Control Medal(BadgeTier tier, double size, bool dim = false)
    {
        var color = ColorOf(tier);
        var disc = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = new SolidColorBrush(color, dim ? 0.25 : 1), BorderBrush = new SolidColorBrush(Colors.White, dim ? 0.1 : 0.35), BorderThickness = new Thickness(1.5) };
        var star = new Avalonia.Controls.Shapes.Path { Data = Star, Fill = new SolidColorBrush(Color.Parse("#0B1416"), dim ? 0.35 : 0.8), Stretch = Stretch.Uniform, Width = size * 0.55, Height = size * 0.55, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        return new Panel { Width = size, Height = size, Children = { disc, star } };
    }
}

/// <summary>"Your badges": how many of each tier you have collected and how long your current run is.</summary>
public sealed class BadgesView : UserControl
{
    public BadgesView(BadgeCollection collection)
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(new TextBlock { Classes = { "hm-kicker" }, Text = "YOUR BADGES", VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(new TextBlock
        {
            Text = collection.Total == 0 ? "None yet" : $"{collection.Total} earned · streak {collection.CurrentStreak} day{(collection.CurrentStreak == 1 ? "" : "s")} · best {collection.BestStreak}",
            FontSize = 12, Foreground = ChartKit.Muted, VerticalAlignment = VerticalAlignment.Center, [Grid.ColumnProperty] = 1,
        });

        var row = new WrapPanel { ItemSpacing = 10, LineSpacing = 10 };
        foreach (var tier in new[] { BadgeTier.Bronze, BadgeTier.Silver, BadgeTier.Gold, BadgeTier.Platinum })
        {
            var count = collection.Counts.GetValueOrDefault(tier);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
            {
                new TextBlock { Text = $"{tier}  ×{count}", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = count > 0 ? ChartKit.TextBrush : ChartKit.Subtle },
                new TextBlock { Text = Badges.Describe(tier), FontSize = 11, Foreground = ChartKit.Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 130 },
            } };
            row.Children.Add(new Border { Classes = { "hm-row" }, Padding = new Thickness(12, 9), Width = 215, Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { BadgeArt.Medal(tier, 34, dim: count == 0), text } } });
        }
        Content = new StackPanel { Children = { header, row } };
    }
}
