using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HealthMonitor.Core;
using HealthMonitor.Desktop;

/// <summary>Checks on the desktop app's screens, without a display: <c>dotnet run --project HealthMonitor.Smoke -- views</c>.</summary>
static class ViewChecks
{
    private static int _failed, _passed;

    private static void Check(bool ok, string name, string detail = "")
    {
        if (ok) { _passed++; return; }
        _failed++; Console.WriteLine($"FAIL {name}{(detail.Length > 0 ? $"\n  {detail}" : "")}");
    }

    /// <summary>Lets the screen's own loading finish. Blocking on it instead would hang.</summary>
    private static bool RunUntil(Func<bool> done)
    {
        for (var i = 0; i < 500; i++)
        {
            Dispatcher.UIThread.RunJobs();
            if (done()) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    public static int Run()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; // values are shown in the computer's number format
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();

        var scratch = Path.Combine(Path.GetTempPath(), "hm-views-" + Guid.NewGuid().ToString("N"));
        try
        {
            // A made-up report that was stored the last time the app ran
            Directory.CreateDirectory(scratch);
            var file = Path.Combine(scratch, "made-up-report.txt");
            File.WriteAllText(file, "Example clinic\nDate: 2026-01-15\nCholesterol: 4.6 mmol/L\nHaematocrit: 42 %\nRatio: 3.1\n");
            var archive = new ArchiveStore(Path.Combine(scratch, "archive"));
            Task.Run(() => archive.ImportMedicalReportAsync(file)).GetAwaiter().GetResult();

            // As at app start: the reports are read before the screen is in a window
            var view = new MedicalRecordsView(archive);
            var list = view.FindControl<ItemsControl>("ReportsList")!;
            Check(RunUntil(() => list.ItemCount > 0), "a stored report is listed");
            var window = new Window { Width = 900, Height = 700, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var texts = list.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrEmpty(t.Text)).ToList();
            var invisible = texts.Where(t => t.Foreground is not ISolidColorBrush { Color.A: > 0 }).Select(t => t.Text).ToList();
            Check(invisible.Count == 0, "every text of a stored report has a colour straight after start", $"{invisible.Count} of {texts.Count} have none: {string.Join(" | ", invisible)}");
            foreach (var expected in new[] { "made-up-report.txt", "Cholesterol", "4.6 mmol/L", "42%", "3.1" })
                Check(texts.Any(t => t.Text == expected), $"\"{expected}\" is shown", string.Join(" | ", texts.Select(t => t.Text)));
            window.Close();
        }
        finally { if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true); }

        Underlines();

        Console.WriteLine($"view checks: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>The lines under mistakes in the journal's editor.</summary>
    private static void Underlines()
    {
        const string text = "Teh first line\nand teh second";
        var editor = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = text, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top };
        var marks = new WritingMarks(editor);
        var window = new Window { Width = 600, Height = 300, Content = new Panel { Children = { editor, marks } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        WritingIssue At(int start, int length) => new(start, text.Substring(start, length), IssueKind.Spelling, "", () => []);
        marks.Show(text, [At(0, 3), At(19, 3)]);
        var places = marks.Places().ToList();
        Check(places.Count == 2, "each mistake is underlined once", $"{places.Count} lines");
        if (places.Count == 2)
        {
            Check(places[1].Box.Top > places[0].Box.Top, "a mistake on the second line is underlined there");
            Check(places[1].Box.Left > places[0].Box.Left, "the underline starts at its word, not at the line");
            Check(places.All(p => p.Box.Width > 1 && p.Box.Width < 200), "only the word is underlined, not the line");
        }
        Check(!marks.IsHitTestVisible, "clicks go through to the text");
        editor.Text = "Hello.\n" + text;
        Dispatcher.UIThread.RunJobs();
        var moved = marks.Places().ToList();
        Check(moved.Count == 2 && moved[0].Issue.Start == 7 && moved[0].Box.Top > places[0].Box.Top, "the underline moves with its word");
        editor.Text = "";
        Dispatcher.UIThread.RunJobs();
        Check(!marks.Places().Any(), "nothing is underlined in an empty box");
        window.Close();
    }
}
