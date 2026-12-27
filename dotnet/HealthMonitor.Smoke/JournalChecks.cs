using System.Text.Json;
using HealthMonitor.Core;

/// <summary>Self-checks for the journal (markdown, export, statistics, markers): <c>dotnet run --project HealthMonitor.Smoke -- journal</c>.</summary>
static class JournalChecks
{
    private static int _failed, _passed;

    private static void Eq<T>(T actual, T expected, string name)
    {
        var a = JsonSerializer.Serialize(actual); var e = JsonSerializer.Serialize(expected);
        if (a == e) { _passed++; return; }
        _failed++; Console.WriteLine($"FAIL {name}\n  expected {e}\n  actual   {a}");
    }

    private static JournalMeta Written(int words = 50, int? before = null, int? after = null) => new() { Words = words, FeelingBefore = before, FeelingAfter = after };

    public static int Run()
    {
        // Blocks
        var blocks = MarkdownLite.Parse("# Title\n\nFirst line\nsecond line\n\n- one\n  - nested\n- [ ] todo\n- [x] done\n1. first\n2) second\n> quoted\n---\n```\ncode **not bold**\n```");
        Eq(blocks.Select(b => b.Kind).ToArray(), new[] { MdKind.Heading, MdKind.Paragraph, MdKind.Bullet, MdKind.Bullet, MdKind.Task, MdKind.Task, MdKind.Numbered, MdKind.Numbered, MdKind.Quote, MdKind.Rule, MdKind.Code }, "block kinds");
        Eq((blocks[0].Level, blocks[0].Spans[0].Text), (1, "Title"), "heading level and text");
        Eq(blocks[1].Spans.Single().Text, "First line\nsecond line", "paragraph keeps its line break");
        Eq((blocks[2].Level, blocks[3].Level), (0, 1), "list nesting by indent");
        Eq((blocks[4].Checked, blocks[5].Checked), (false, true), "task checkboxes");
        Eq((blocks[6].Number, blocks[7].Number), (1, 2), "numbered list numbers, with . or )");
        Eq(blocks[^1].Text, "code **not bold**", "code block is verbatim");
        Eq(MarkdownLite.Parse("####### seven").Single().Kind, MdKind.Paragraph, "seven hashes is not a heading");
        Eq(MarkdownLite.Parse("a\r\n\r\nb").Count, 2, "windows line endings");

        // Inline
        var inline = MarkdownLite.Inline("plain **bold** *it* ~~gone~~ `code` [site](https://x.io) [[Note|alias]] #calm_day");
        Eq(inline.Where(s => s.Bold).Select(s => s.Text).ToArray(), new[] { "bold" }, "bold");
        Eq(inline.Where(s => s.Italic).Select(s => s.Text).ToArray(), new[] { "it" }, "italic");
        Eq(inline.Where(s => s.Strike).Select(s => s.Text).ToArray(), new[] { "gone" }, "strikethrough");
        Eq(inline.Where(s => s.Code).Select(s => s.Text).ToArray(), new[] { "code" }, "inline code");
        Eq(inline.Where(s => s.Link is not null).Select(s => (s.Text, s.Link)).ToArray(), new[] { ("site", (string?)"https://x.io") }, "link");
        Eq(inline.Where(s => s.Wiki).Select(s => s.Text).ToArray(), new[] { "alias" }, "wiki link shows its alias");
        Eq(inline.Where(s => s.Tag).Select(s => s.Text).ToArray(), new[] { "#calm_day" }, "tag");
        Eq(string.Concat(MarkdownLite.Inline("snake_case_name and 2 * 3").Select(s => s.Text)), "snake_case_name and 2 * 3", "underscores inside words and spaced asterisks stay literal");
        Eq(string.Concat(MarkdownLite.Inline(@"\*not italic\*").Select(s => s.Text)), "*not italic*", "escapes");
        Eq(MarkdownLite.Inline("**a *b* c**").Select(s => (s.Text, s.Bold, s.Italic)).ToArray(), new[] { ("a ", true, false), ("b", true, true), (" c", true, false) }, "bold and italic nest");

        // Words
        Eq(MarkdownLite.WordCount("# Hello world\n- [ ] one two\n- [x] three"), 5, "word count ignores markers and checkbox x");
        Eq(MarkdownLite.WordCount(""), 0, "empty has no words");
        Eq(MarkdownLite.WordCount("don't stop-me 42"), 3, "contractions, hyphens and numbers count once");

        // Export
        var meta = new JournalMeta { FeelingBefore = 2, FeelingAfter = 4, Sessions = [new JournalSession { StartedAt = DateTimeOffset.Parse("2026-12-27T07:00:00Z"), DurationSeconds = 330 }] };
        var health = new TimelinePoint("2026-12-27", true, 51, 12.9, 2393, null, 57, null, null);
        var note = JournalExport.Render("2026-12-27", "Felt good.\r\n", meta, health, ["Cycling 51 min"]);
        Eq(note.StartsWith("---\ndate: 2026-12-27\ntags:\n  - journal\nwords: 2\n"), true, "export starts with date, tag and words properties");
        Eq(new[] { "writing_minutes: 5.5", "feeling_before: 2", "feeling_after: 4", "activity_minutes: 51", "steps: 2393", "resting_hr: 57", "  - \"Cycling 51 min\"" }.All(note.Contains), true, "export carries ratings and the day's readings");
        Eq(note.Contains("stress_avg"), false, "a missing reading is left out, not written as zero");
        Eq(note.EndsWith("---\n\nFelt good.\n"), true, "body follows the properties, with normal line endings");
        Eq(JournalExport.Render("2026-12-27", "x", new JournalMeta()).Contains("writing_minutes"), false, "no writing time, no property");
        Eq(JournalExport.FileName("2026-12-27"), "2026-12-27.md", "daily-note file name");

        // Statistics: wrote 12-23, 24, 25, skipped 26, wrote 27 (today)
        var journals = new Dictionary<string, JournalMeta>
        {
            ["2026-12-23"] = Written(before: 2, after: 3), ["2026-12-24"] = Written(before: 2, after: 4), ["2026-12-25"] = Written(before: 3, after: 3),
            ["2026-12-27"] = Written(before: 1, after: 4), ["2026-12-26"] = Written(0),
        };
        var stats = JournalInsights.Stats(journals, "2026-12-27");
        Eq((stats.DaysLast28, stats.Streak, stats.LongestStreak, stats.TotalDays, stats.TotalWords), (4, 1, 3, 4, 200), "counts, streak and longest streak");
        Eq((stats.RatedDays, stats.CalmerDays, stats.AverageChange), (4, 3, 1.5), "calmer days and average change from the writer's own ratings");
        Eq(JournalInsights.Stats(journals, "2026-12-28").Streak, 1, "yesterday keeps the streak alive");
        Eq(JournalInsights.Stats(journals, "2026-12-29").Streak, 0, "two days off ends the streak");
        Eq(JournalInsights.Stats(new Dictionary<string, JournalMeta>(), "2026-12-27").AverageChange, (double?)null, "no ratings, no average");
        Eq(JournalInsights.Stats(new Dictionary<string, JournalMeta> { ["2026-12-27"] = Written(5, before: 2) }, "2026-12-27").RatedDays, 0, "one rating alone is not a before and after");

        // Markers
        var markers = JournalInsights.Markers(journals);
        Eq(markers.Select(m => (m.Day, m.Severity, m.Title)).OrderBy(m => m.Day).ToArray(),
            new[] { ("2026-12-24", Severity.Good, "Felt calmer after writing (2 to 4)"), ("2026-12-25", Severity.Good, "3 days in a row of journaling"), ("2026-12-27", Severity.Good, "Felt calmer after writing (1 to 4)") }, "streak and calmer-after markers");
        Eq(JournalInsights.Markers(new Dictionary<string, JournalMeta> { ["2026-12-23"] = Written(), ["2026-12-24"] = Written() }).Count, 0, "two days is not yet a streak");
        Eq(Insights.FindMarkers([], journals).Count, 3, "journal markers appear even with no imported days");

        // Timeline
        var points = Insights.TimelinePoints([new DayData { Day = "2026-12-24" }], "2026-12-23", "2026-12-26",
            new Dictionary<string, JournalMeta> { ["2026-12-23"] = Written(), ["2026-12-24"] = new JournalMeta { Words = 20, Sessions = [new JournalSession { StartedAt = DateTimeOffset.UnixEpoch, DurationSeconds = 600 }] } });
        Eq(points.Select(p => p.JournalMinutes).ToArray(), new double?[] { 1, 10, null, null }, "journal minutes per day: short entries show as 1, none stays null (also on unarchived days)");

        Console.WriteLine($"journal checks: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}
