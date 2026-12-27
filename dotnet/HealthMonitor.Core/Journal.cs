using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>One stretch of writing: when it started and how long the writer was actually typing (idle gaps are not counted).</summary>
public sealed class JournalSession
{
    public required DateTimeOffset StartedAt { get; init; }
    public double DurationSeconds { get; set; }
}

/// <summary>
/// What is stored next to a day's journal text: how many words, the writing sessions, and how the writer rated
/// their state before and after (1 = tense, 5 = calm). The ratings are the writer's own and optional.
/// </summary>
public sealed class JournalMeta
{
    public int Words { get; set; }
    public List<JournalSession> Sessions { get; init; } = [];
    public int? FeelingBefore { get; set; }
    public int? FeelingAfter { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public double WritingMinutes => Sessions.Sum(s => s.DurationSeconds) / 60;
    [System.Text.Json.Serialization.JsonIgnore] public bool HasEntry => Words > 0;
}

public enum MdKind { Heading, Paragraph, Bullet, Numbered, Task, Quote, Code, Rule }

/// <summary>A run of inline text with its formatting. <see cref="Wiki"/> is an Obsidian [[link]], <see cref="Tag"/> a #tag.</summary>
public sealed record MdSpan(string Text, bool Bold = false, bool Italic = false, bool Strike = false, bool Code = false, string? Link = null, bool Wiki = false, bool Tag = false);

/// <summary>One block of a markdown document. <see cref="Level"/> is the heading level (1-6) or the list nesting depth.</summary>
public sealed record MdBlock(MdKind Kind, int Level, List<MdSpan> Spans, bool Checked = false, int Number = 0, string? Text = null);

/// <summary>
/// A small markdown reader for the journal preview: headings, paragraphs, bullet, numbered and task lists, quotes, fenced
/// code, rules, and inline bold, italic, strikethrough, code, links, [[wiki links]] and #tags. It reads the same syntax
/// Obsidian does for these, and anything it does not know is shown as plain text.
/// </summary>
public static partial class MarkdownLite
{
    [GeneratedRegex(@"^(#{1,6})\s+(.*?)\s*#*\s*$")] private static partial Regex HeadingRe();
    [GeneratedRegex(@"^\s*([-*_])(\s*\1){2,}\s*$")] private static partial Regex RuleRe();
    [GeneratedRegex(@"^(\s*)[-*+]\s+\[([ xX])\]\s+(.*)$")] private static partial Regex TaskRe();
    [GeneratedRegex(@"^(\s*)[-*+]\s+(.*)$")] private static partial Regex BulletRe();
    [GeneratedRegex(@"^(\s*)(\d{1,9})[.)]\s+(.*)$")] private static partial Regex NumberedRe();
    [GeneratedRegex(@"^\s{0,3}>\s?(.*)$")] private static partial Regex QuoteRe();
    [GeneratedRegex(@"^\[([^\]\n]+)\]\(([^)\s]+)\)")] private static partial Regex LinkRe();
    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}'’\-]*")] private static partial Regex WordRe();
    [GeneratedRegex(@"^\s*[-*+]\s+\[[ xX]\]", RegexOptions.Multiline)] private static partial Regex TaskMarkRe();

    private static int Depth(string indent) => indent.Replace("\t", "  ").Length / 2;

    public static List<MdBlock> Parse(string markdown)
    {
        var blocks = new List<MdBlock>();
        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var paragraph = new List<string>();
        void Flush()
        {
            if (paragraph.Count > 0) blocks.Add(new MdBlock(MdKind.Paragraph, 0, Inline(string.Join("\n", paragraph))));
            paragraph.Clear();
        }
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                Flush();
                var code = new List<string>();
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal); i++) code.Add(lines[i]);
                blocks.Add(new MdBlock(MdKind.Code, 0, [], Text: string.Join("\n", code)));
                continue;
            }
            if (string.IsNullOrWhiteSpace(line)) { Flush(); continue; }
            if (HeadingRe().Match(line) is { Success: true } h) { Flush(); blocks.Add(new MdBlock(MdKind.Heading, h.Groups[1].Length, Inline(h.Groups[2].Value))); continue; }
            if (RuleRe().IsMatch(line)) { Flush(); blocks.Add(new MdBlock(MdKind.Rule, 0, [])); continue; }
            if (TaskRe().Match(line) is { Success: true } t) { Flush(); blocks.Add(new MdBlock(MdKind.Task, Depth(t.Groups[1].Value), Inline(t.Groups[3].Value), Checked: t.Groups[2].Value != " ")); continue; }
            if (BulletRe().Match(line) is { Success: true } b) { Flush(); blocks.Add(new MdBlock(MdKind.Bullet, Depth(b.Groups[1].Value), Inline(b.Groups[2].Value))); continue; }
            if (NumberedRe().Match(line) is { Success: true } n) { Flush(); blocks.Add(new MdBlock(MdKind.Numbered, Depth(n.Groups[1].Value), Inline(n.Groups[3].Value), Number: int.Parse(n.Groups[2].Value, CultureInfo.InvariantCulture))); continue; }
            if (QuoteRe().Match(line) is { Success: true } q) { Flush(); blocks.Add(new MdBlock(MdKind.Quote, 0, Inline(q.Groups[1].Value))); continue; }
            paragraph.Add(line.TrimEnd());
        }
        Flush();
        return blocks;
    }

    public static List<MdSpan> Inline(string text)
    {
        var spans = new List<MdSpan>();
        var buffer = new StringBuilder();
        bool bold = false, italic = false, strike = false;
        void Emit(string? link = null, bool code = false, bool wiki = false, bool tag = false)
        {
            if (buffer.Length == 0) return;
            spans.Add(new MdSpan(buffer.ToString(), bold, italic, strike, code, link, wiki, tag));
            buffer.Clear();
        }
        bool Space(int index) => index < 0 || index >= text.Length || char.IsWhiteSpace(text[index]);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && "\\`*_{}[]()#+-.!~>".Contains(text[i + 1])) { buffer.Append(text[++i]); continue; }
            if (c == '`' && text.IndexOf('`', i + 1) is var end and > 0)
            {
                Emit();
                buffer.Append(text, i + 1, end - i - 1);
                Emit(code: true);
                i = end;
                continue;
            }
            if (c == '[' && i + 1 < text.Length && text[i + 1] == '[' && text.IndexOf("]]", i + 2, StringComparison.Ordinal) is var close and > 0)
            {
                Emit();
                var inner = text[(i + 2)..close];
                buffer.Append(inner.Contains('|') ? inner[(inner.IndexOf('|') + 1)..] : inner);
                Emit(wiki: true);
                i = close + 1;
                continue;
            }
            if (c == '[' && LinkRe().Match(text[i..]) is { Success: true } link)
            {
                Emit();
                buffer.Append(link.Groups[1].Value);
                Emit(link: link.Groups[2].Value);
                i += link.Length - 1;
                continue;
            }
            if (c == '*' && i + 1 < text.Length && text[i + 1] == '*') { Emit(); bold = !bold; i++; continue; }
            if (c == '~' && i + 1 < text.Length && text[i + 1] == '~') { Emit(); strike = !strike; i++; continue; }
            if (c is '*' or '_' && !(Space(i - 1) && Space(i + 1)) && (c == '*' || !(i > 0 && char.IsLetterOrDigit(text[i - 1]) && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]))))
            { Emit(); italic = !italic; continue; }
            if (c == '#' && (i == 0 || char.IsWhiteSpace(text[i - 1])) && i + 1 < text.Length && char.IsLetter(text[i + 1]))
            {
                var j = i + 1;
                while (j < text.Length && (char.IsLetterOrDigit(text[j]) || text[j] is '_' or '-' or '/')) j++;
                Emit();
                buffer.Append(text, i, j - i);
                Emit(tag: true);
                i = j - 1;
                continue;
            }
            buffer.Append(c);
        }
        Emit();
        return spans;
    }

    /// <summary>Words the writer typed: letters and numbers, not markup such as list or checkbox markers.</summary>
    public static int WordCount(string markdown) => WordRe().Matches(TaskMarkRe().Replace(markdown, "")).Count;
}

/// <summary>Turns a day's journal into a note for Obsidian (or any markdown app): a note per day with YAML properties.</summary>
public static class JournalExport
{
    public static string FileName(string day) => day + ".md";

    /// <param name="health">That day's timeline point, so the note can carry the day's readings as properties. Optional.</param>
    public static string Render(string day, string markdown, JournalMeta meta, TimelinePoint? health = null, IEnumerable<string>? activities = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("---\n");
        sb.Append("date: ").Append(day).Append('\n');
        sb.Append("tags:\n  - journal\n");
        sb.Append("words: ").Append(MarkdownLite.WordCount(markdown).ToString(inv)).Append('\n');
        if (meta.WritingMinutes > 0) sb.Append("writing_minutes: ").Append(Math.Round(meta.WritingMinutes, 1).ToString(inv)).Append('\n');
        if (meta.FeelingBefore is { } before) sb.Append("feeling_before: ").Append(before.ToString(inv)).Append('\n');
        if (meta.FeelingAfter is { } after) sb.Append("feeling_after: ").Append(after.ToString(inv)).Append('\n');
        if (health is { Archived: true })
        {
            if (health.ActivityMinutes is > 0) sb.Append("activity_minutes: ").Append(health.ActivityMinutes.Value.ToString("0.#", inv)).Append('\n');
            if (health.Steps is { } steps) sb.Append("steps: ").Append(steps.ToString("0", inv)).Append('\n');
            if (health.RestingHr is { } rest) sb.Append("resting_hr: ").Append(rest.ToString("0", inv)).Append('\n');
            if (health.Stress is { } stress) sb.Append("stress_avg: ").Append(stress.ToString("0.#", inv)).Append('\n');
        }
        var list = activities?.ToList() ?? [];
        if (list.Count > 0) { sb.Append("activities:\n"); foreach (var a in list) sb.Append("  - \"").Append(a.Replace("\"", "'")).Append("\"\n"); }
        sb.Append("---\n\n");
        sb.Append(markdown.Replace("\r\n", "\n").TrimEnd()).Append('\n');
        return sb.ToString();
    }
}

public sealed record JournalStats(int DaysLast28, int Streak, int LongestStreak, int TotalDays, int TotalWords, int RatedDays, int CalmerDays, double? AverageChange);

/// <summary>How regularly the journal is written and, from the writer's own ratings, whether writing seems to help them unwind.</summary>
public static class JournalInsights
{
    private static string K(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static JournalStats Stats(IReadOnlyDictionary<string, JournalMeta> journals, string today)
    {
        var written = journals.Where(kv => kv.Value.HasEntry).Select(kv => kv.Key).ToHashSet();
        var t = DateOnly.ParseExact(today, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var last28 = Enumerable.Range(0, 28).Count(i => written.Contains(K(t.AddDays(-i))));
        // A streak is still alive if you wrote today or yesterday.
        var end = written.Contains(K(t)) ? t : written.Contains(K(t.AddDays(-1))) ? t.AddDays(-1) : (DateOnly?)null;
        var streak = 0;
        for (var d = end; d is not null && written.Contains(K(d.Value)); d = d.Value.AddDays(-1)) streak++;
        var rated = journals.Values.Where(m => m.HasEntry && m.FeelingBefore is not null && m.FeelingAfter is not null).ToList();
        var changes = rated.Select(m => (double)(m.FeelingAfter!.Value - m.FeelingBefore!.Value)).ToList();
        return new JournalStats(last28, streak, Runs(written).Select(r => r.Length).DefaultIfEmpty(0).Max(), written.Count,
            journals.Values.Sum(m => m.Words), rated.Count, changes.Count(c => c > 0), changes.Count > 0 ? Math.Round(changes.Average(), 1) : null);
    }

    /// <summary>Maximal runs of consecutive days with an entry, as (length, last day).</summary>
    public static List<(int Length, string Last)> Runs(IEnumerable<string> writtenDays)
    {
        var days = writtenDays.OrderBy(d => d, StringComparer.Ordinal).ToList();
        var runs = new List<(int, string)>();
        for (var i = 0; i < days.Count;)
        {
            var j = i;
            while (j + 1 < days.Count && DateOnly.ParseExact(days[j + 1], "yyyy-MM-dd", CultureInfo.InvariantCulture) == DateOnly.ParseExact(days[j], "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(1)) j++;
            runs.Add((j - i + 1, days[j]));
            i = j + 1;
        }
        return runs;
    }

    /// <summary>Good-news markers: three or more days in a row of writing, and days the writer rated themselves 2+ points calmer afterwards.</summary>
    public static List<Marker> Markers(IReadOnlyDictionary<string, JournalMeta> journals)
    {
        var markers = new List<Marker>();
        foreach (var (length, last) in Runs(journals.Where(kv => kv.Value.HasEntry).Select(kv => kv.Key)))
            if (length >= 3)
                markers.Add(new(last, Severity.Good, InsightArea.Stress, $"{length} days in a row of journaling",
                    "Many people find that a few minutes of writing each day helps them unwind. It does not need to be long, only regular."));
        foreach (var (day, meta) in journals)
            if (meta.HasEntry && meta.FeelingBefore is { } b && meta.FeelingAfter is { } a && a - b >= 2)
                markers.Add(new(day, Severity.Good, InsightArea.Stress, $"Felt calmer after writing ({b} to {a})",
                    "You rated how you felt before and after writing. Noticing what settles you is the point of tracking it."));
        return markers;
    }
}
