using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>Draws parsed markdown (<see cref="MarkdownLite"/>) as Avalonia controls, for the journal's live preview.</summary>
public static class MarkdownPreview
{
    private static readonly double[] HeadingSizes = [26, 22, 18, 16, 14.5, 13.5];
    private static readonly IBrush CodeBackground = Brush.Parse("#0F2A2E");

    public static Control Render(string markdown)
    {
        var stack = new StackPanel { Spacing = 7 };
        var blocks = MarkdownLite.Parse(markdown);
        if (blocks.Count == 0)
            stack.Children.Add(new TextBlock { Text = "Your formatted entry appears here as you write.", Foreground = ChartKit.Subtle, FontStyle = FontStyle.Italic, FontSize = 13 });
        foreach (var block in blocks) stack.Children.Add(Block(block));
        return stack;
    }

    private static Control Block(MdBlock block)
    {
        switch (block.Kind)
        {
            case MdKind.Heading:
                return Text(block.Spans, HeadingSizes[block.Level - 1], FontWeight.Bold, ChartKit.TextBrush, new Thickness(0, block.Level <= 2 ? 6 : 2, 0, 0));
            case MdKind.Bullet:
            case MdKind.Numbered:
            case MdKind.Task:
            {
                var marker = block.Kind == MdKind.Bullet ? (block.Level % 2 == 0 ? "•" : "◦")
                    : block.Kind == MdKind.Numbered ? block.Number + "." : block.Checked ? "☑" : "☐";
                var markerBlock = new TextBlock { Text = marker, Width = 22, FontSize = 14, Foreground = block.Kind == MdKind.Task && block.Checked ? ChartKit.Vital : ChartKit.Muted, TextAlignment = block.Kind == MdKind.Numbered ? TextAlignment.Right : TextAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                var body = Text(block.Spans, 14, FontWeight.Normal, block.Kind == MdKind.Task && block.Checked ? ChartKit.Muted : ChartKit.TextBrush, default, strike: block.Kind == MdKind.Task && block.Checked);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(block.Level * 20, 0, 0, 0) };
                Grid.SetColumn(body, 1);
                row.Children.Add(markerBlock); row.Children.Add(body);
                return row;
            }
            case MdKind.Quote:
                return new Border
                {
                    BorderBrush = ChartKit.Vital, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 2, 0, 2),
                    Child = Text(block.Spans, 14, FontWeight.Normal, ChartKit.Muted, default, italic: true),
                };
            case MdKind.Code:
                return new Border
                {
                    Background = CodeBackground, CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 9),
                    Child = new TextBlock { Text = block.Text, FontFamily = new FontFamily("monospace"), FontSize = 12.5, Foreground = ChartKit.Warn, TextWrapping = TextWrapping.Wrap },
                };
            case MdKind.Rule:
                return new Border { Height = 1, Background = ChartKit.Line, Margin = new Thickness(0, 8) };
            default:
                return Text(block.Spans, 14, FontWeight.Normal, ChartKit.TextBrush, default);
        }
    }

    private static TextBlock Text(List<MdSpan> spans, double size, FontWeight weight, IBrush brush, Thickness margin, bool italic = false, bool strike = false)
    {
        var inlines = new InlineCollection();
        foreach (var span in spans)
        {
            var run = new Run(span.Text);
            if (span.Bold) run.FontWeight = FontWeight.Bold;
            if (span.Italic || italic) run.FontStyle = FontStyle.Italic;
            if (span.Strike || strike) run.TextDecorations = TextDecorations.Strikethrough;
            if (span.Code) { run.FontFamily = new FontFamily("monospace"); run.Foreground = ChartKit.Warn; run.Background = CodeBackground; }
            else if (span.Link is not null) { run.Foreground = ChartKit.Vital; run.TextDecorations = TextDecorations.Underline; }
            else if (span.Wiki) { run.Foreground = ChartKit.Vital; run.FontWeight = FontWeight.SemiBold; }
            else if (span.Tag) run.Foreground = ChartKit.Stress;
            inlines.Add(run);
        }
        return new TextBlock { Inlines = inlines, FontSize = size, FontWeight = weight, Foreground = brush, TextWrapping = TextWrapping.Wrap, Margin = margin, LineHeight = size * 1.5 };
    }
}
