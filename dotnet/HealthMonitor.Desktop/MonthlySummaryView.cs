using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>The AI summary of the month being looked at. Only made when the button is pressed, because that is when data is sent.</summary>
public sealed class MonthlySummaryView : UserControl
{
    private readonly MainWindow _owner;
    private readonly DateOnly _month;
    private readonly StackPanel _body = new() { Spacing = 10 };
    private readonly Button _button = new() { Classes = { "hm-secondary" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { Classes = { "hm-subtle" }, TextWrapping = TextWrapping.Wrap, IsVisible = false };

    public MonthlySummaryView(MainWindow owner, DateOnly month)
    {
        _owner = owner; _month = month;
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(new StackPanel { Children =
        {
            new TextBlock { Classes = { "hm-kicker" }, Text = "MONTHLY SUMMARY" },
            new TextBlock { Classes = { "hm-h2" }, Margin = new Thickness(0, 7, 0, 0), Text = month.ToString("MMMM yyyy", CultureInfo.CurrentCulture) },
        } });
        Grid.SetColumn(_button, 1); head.Children.Add(_button);
        _button.Click += async (_, _) => await RequestAsync();
        Content = new Border { Classes = { "hm-panel" }, Margin = new Thickness(0, 18, 0, 0), Child = new StackPanel { Spacing = 12, Children =
        {
            head, _status, _body,
            new TextBlock { Classes = { "hm-subtle" }, FontSize = 11, TextWrapping = TextWrapping.Wrap, Text = "Written by the AI service you chose in Settings, without numbers, and not medical advice. Pressing the button sends it this month's daily totals and the values read from up to five related medical reports. Report names and text, routes and files are never sent." },
        } } };
        _ = ShowAsync();
    }

    private async Task ShowAsync()
    {
        MonthlySummary? summary; bool stale;
        try { (summary, stale) = await MonthlySummaries.LoadAsync(_owner.Archive, _month); }
        catch (Exception ex) { Status($"The saved summary could not be read: {ex.Message}"); return; }
        _button.Content = summary is null ? "Write a summary" : "Write it again";
        _body.Children.Clear();
        if (summary is null) { _body.Children.Add(Paragraph("No summary has been written for this month yet.")); return; }
        _body.Children.Add(Paragraph(summary.Summary));
        if (summary.Suggestions.Count > 0)
        {
            _body.Children.Add(new TextBlock { Text = "Areas to improve", FontWeight = FontWeight.SemiBold, Foreground = Palette.Text });
            foreach (var s in summary.Suggestions) _body.Children.Add(Paragraph($"• {s}"));
        }
        _body.Children.Add(new TextBlock { Classes = { "hm-subtle" }, TextWrapping = TextWrapping.Wrap, Text = $"Written {summary.GeneratedAt.LocalDateTime:g}, relying on {summary.BasedOnDays.Count} day(s) and {summary.BasedOnReports.Count} report(s)." + (stale ? " Data has been added since, so it may be out of date." : "") });
    }

    private static TextBlock Paragraph(string text) => new() { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Text2 };
    private void Status(string? text) { _status.Text = text; _status.IsVisible = text is not null; }

    private async Task RequestAsync()
    {
        if (_owner.Settings.Ai is not { } ai) { _owner.OpenSettings("ai"); return; }
        _button.IsEnabled = false;
        Status("Asking the AI service. This can take a minute.");
        try
        {
            var (_, problem) = await MonthlySummaries.RequestAsync(_owner.Archive, _month, ai);
            Status(problem);
            if (problem is null) { await ShowAsync(); _owner.Backup.Soon(); }
        }
        catch (Exception ex) { Status($"The summary could not be written: {ex.Message}"); }
        finally { _button.IsEnabled = true; }
    }
}
