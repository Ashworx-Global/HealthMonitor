using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// Archive-wide (not per-day) list of uploaded medical reports — the Avalonia equivalent of the
/// real app's MedicalRecords.tsx. Shown on the main dashboard below the daily journal, same as
/// the real app's layout. The real app also has a monthly AI summary (MonthlySummary.tsx) that
/// reads these reports; that's out of scope here along with every other AI feature in this PoC.
/// </summary>
public partial class MedicalRecordsView : UserControl
{
    private readonly MainWindow _owner;
    private bool _busy;

    public MedicalRecordsView(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;
        UploadButton.Click += OnUploadClicked;
        _ = RefreshAsync();
    }

    private async void OnUploadClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_busy) return;
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Upload medical report",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Reports (PDF, text, Markdown)") { Patterns = ["*.pdf", "*.txt", "*.md"] },
            ],
        });
        var file = files.Count > 0 ? files[0] : null;
        if (file?.TryGetLocalPath() is not { } path) return;

        _busy = true;
        ErrorBanner.IsVisible = false;
        try
        {
            await _owner.Archive.ImportMedicalReportAsync(path);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"Upload failed: {ex.Message}";
            ErrorBanner.IsVisible = true;
        }
        finally { _busy = false; }
    }

    private async System.Threading.Tasks.Task RefreshAsync()
    {
        var reports = await _owner.Archive.ListMedicalReportsAsync();
        ReportsList.ItemsSource = reports.Select(MakeReportRow).ToList();
        EmptyBorder.IsVisible = reports.Count == 0;
    }

    private static string ParseLabel(MedicalParseStatus status) => status switch
    {
        MedicalParseStatus.Ok => "Parsed",
        MedicalParseStatus.NoText => "No extractable text",
        MedicalParseStatus.Error => "Could not be read",
        _ => status.ToString(),
    };

    private Border MakeReportRow(MedicalReport report)
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var titleStack = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = report.OriginalName, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = this.FindResource("HmText") as IBrush },
                new TextBlock
                {
                    FontSize = 11, Foreground = this.FindResource("HmMuted") as IBrush, Margin = new Avalonia.Thickness(0, 2, 0, 0),
                    Text = $"Uploaded {report.UploadedAt.LocalDateTime:d}" + (report.ReportDate is { } rd ? $" · dated {rd:yyyy-MM-dd}" : ""),
                },
            },
        };
        Grid.SetColumn(titleStack, 0);

        var actions = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        actions.Children.Add(new Border
        {
            Classes = { "hm-pill", "muted" },
            Child = new TextBlock { Text = ParseLabel(report.Parse), FontSize = 11, Foreground = this.FindResource(report.Parse == MedicalParseStatus.Ok ? "HmText2" : "HmOutOfRange") as IBrush },
        });
        var removeButton = new Button { Classes = { "hm-secondary" }, Content = "Remove", FontSize = 12 };
        removeButton.Click += async (_, _) =>
        {
            await _owner.Archive.RemoveMedicalReportAsync(report.Id);
            await RefreshAsync();
        };
        actions.Children.Add(removeButton);
        Grid.SetColumn(actions, 1);
        head.Children.Add(titleStack); head.Children.Add(actions);

        var body = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(0, 10, 0, 0) };
        if (report.Error is { } err)
            body.Children.Add(new TextBlock { Text = err, Classes = { "hm-subtle" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        else if (report.DataPoints.Count > 0)
            body.Children.Add(MakeDataPointsTable(report.DataPoints));
        else if (report.Parse == MedicalParseStatus.Ok)
            body.Children.Add(new TextBlock { Text = "Text was extracted but no \"label: value unit\" lines were recognized automatically.", Classes = { "hm-subtle" } });
        body.Children.Add(new TextBlock { Text = "Extracted automatically, not verified — check against the original file.", Classes = { "hm-subtle" }, FontStyle = FontStyle.Italic });

        return new Border
        {
            Classes = { "hm-entry" },
            Margin = new Avalonia.Thickness(0, 0, 0, 10),
            Child = new StackPanel { Children = { head, body } },
        };
    }

    private Grid MakeDataPointsTable(List<MedicalDataPoint> points)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", points.Count))) };
        for (var row = 0; row < points.Count; row++)
        {
            var p = points[row];
            var name = new TextBlock { Text = p.Metric, FontSize = 12, Foreground = this.FindResource("HmText2") as IBrush, Margin = new Avalonia.Thickness(0, 0, 10, 4) };
            var value = new TextBlock { Text = $"{p.Value}{p.Unit ?? ""}", FontSize = 12, FontWeight = FontWeight.Medium, Foreground = this.FindResource("HmText") as IBrush, Margin = new Avalonia.Thickness(0, 0, 0, 4) };
            Grid.SetColumn(name, 0); Grid.SetRow(name, row);
            Grid.SetColumn(value, 1); Grid.SetRow(value, row);
            grid.Children.Add(name); grid.Children.Add(value);
        }
        return grid;
    }
}
