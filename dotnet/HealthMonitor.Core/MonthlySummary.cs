using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HealthMonitor.Core;

public sealed class MonthlySummary
{
    public int SchemaVersion { get; init; } = 1;
    public required string Month { get; init; } // yyyy-MM
    public required DateTimeOffset GeneratedAt { get; init; }
    public List<string> BasedOnDays { get; init; } = [];
    public List<string> BasedOnReports { get; init; } = [];
    public required string Summary { get; init; }
    public List<string> Suggestions { get; init; } = [];
}

/// <summary>
/// An AI summary of one calendar month with suggestions, kept as data/monthly/yyyy-MM.json in the archive. Sent: one line of
/// totals per day, and the values read from related medical reports. Never sent: GPS, files, report names or their text.
/// </summary>
public static class MonthlySummaries
{
    private const int MaxReports = 5;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private const string SystemPrompt =
        "Write a cautious, non-medical monthly summary of the supplied health aggregates and suggestions for areas to improve. " +
        "Rules: write NO digits or numbers at all (describe trends in words such as \"higher\", \"fewer\", \"steady\"); " +
        "mention no days or reports that are not in the input; make no diagnoses; treat uploaded-report values as unverified, not lab-confirmed facts. " +
        "Reply with only a JSON object, no code fences: {\"summary\":\"...\",\"suggestions\":[\"...\",\"...\"],\"days\":[\"YYYY-MM-DD\"],\"reports\":[\"report-id\"]} " +
        "where days and reports list what your summary and suggestions rely on (reports may be empty).";

    private static string FileFor(ArchiveStore archive, DateOnly month) => Path.Combine(archive.ArchiveRoot, "data", "monthly", month.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".json");

    /// <summary>The saved summary, and whether days or reports have changed since it was written.</summary>
    public static async Task<(MonthlySummary? Summary, bool Stale)> LoadAsync(ArchiveStore archive, DateOnly month)
    {
        var file = FileFor(archive, month);
        if (!File.Exists(file)) return (null, false);
        MonthlySummary? saved;
        try { saved = JsonSerializer.Deserialize<MonthlySummary>(await File.ReadAllTextAsync(file), Options); }
        catch (JsonException) { return (null, false); } // it can be made again
        if (saved is null) return (null, false);
        var data = Path.Combine(archive.ArchiveRoot, month.ToString("yyyy", CultureInfo.InvariantCulture), month.ToString("MM", CultureInfo.InvariantCulture));
        var days = Directory.Exists(data) ? Directory.EnumerateFiles(data, "day.json", SearchOption.AllDirectories) : [];
        var newer = days.Any(f => File.GetLastWriteTimeUtc(f) > saved.GeneratedAt) || (await archive.ListMedicalReportsAsync()).Any(r => r.UploadedAt > saved.GeneratedAt && InMonth(r, month));
        return (saved, newer);
    }

    public static async Task<(MonthlySummary? Summary, string? Problem)> RequestAsync(ArchiveStore archive, DateOnly month, AiSettings ai, HttpClient? http = null)
    {
        var days = new List<DayData>();
        foreach (var day in archive.ListDays().Where(d => d.Year == month.Year && d.Month == month.Month).Order()) days.Add(await archive.LoadOrCreateAsync(day));
        if (days.Count == 0) return (null, "There is no data in this month to summarise");
        var lines = days.Select(DayLine).ToList();
        var all = await archive.ListMedicalReportsAsync();
        // This month's reports, then others that share words with this month's data.
        var reports = all.Where(r => InMonth(r, month)).Concat(TextSearch.Rank(string.Join('\n', lines), all, r => $"{r.ExtractedText}")).DistinctBy(r => r.Id).Take(MaxReports).ToList();

        var started = DateTimeOffset.UtcNow; // data that arrives while the AI is thinking makes the summary out of date
        var (content, problem) = await AiClient.AskAsync(SystemPrompt, $"# Days\n{string.Join('\n', lines)}\n\n# Medical reports\n{(reports.Count == 0 ? "None." : string.Join('\n', reports.Select(ReportLine)))}", ai, http);
        if (content is null) return (null, problem);
        using var json = AiClient.JsonIn(content);
        if (json is null) return (null, "The AI reply did not contain the requested JSON");
        List<string>? Texts(string name) => json.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array && v.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String) ? v.EnumerateArray().Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0).ToList() : null;
        var text = json.RootElement.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()!.Trim() : "";
        if (text.Length == 0) return (null, "The AI reply had no summary");
        if (Texts("suggestions") is not { } suggestions) return (null, "The AI reply had no list of suggestions");
        if (suggestions.Prepend(text).Any(t => t.Any(char.IsDigit))) return (null, "The AI summary contained numbers, which cannot be checked against your data, so it was discarded");
        if (Texts("days") is not { } cited || !cited.All(d => days.Any(x => x.Day == d))) return (null, "The AI summary cited days that are not in your data, so it was discarded");
        if (Texts("reports") is not { } used || !used.All(r => reports.Any(x => x.Id == r))) return (null, "The AI summary cited a report that is not in your data, so it was discarded");

        var summary = new MonthlySummary { Month = month.ToString("yyyy-MM", CultureInfo.InvariantCulture), GeneratedAt = started, BasedOnDays = cited, BasedOnReports = used, Summary = text, Suggestions = suggestions };
        var file = FileFor(archive, month);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = $"{file}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(summary, Options));
        File.Move(temp, file, overwrite: true);
        return (summary, null);
    }

    private static bool InMonth(MedicalReport report, DateOnly month)
    {
        var date = report.ReportDate ?? DateOnly.FromDateTime(report.UploadedAt.LocalDateTime);
        return date.Year == month.Year && date.Month == month.Month;
    }

    private static string DayLine(DayData day)
    {
        static string N(double value, string format = "0") => value.ToString(format, CultureInfo.InvariantCulture);
        var parts = day.Activities.Select(a => $"{a.Sport} {N(a.DurationSeconds / 60)}min{(a.DistanceMeters is { } d ? $" {N(d / 1000, "0.0")}km" : "")}{(a.AvgHeartRateBpm is { } h ? $" {N(h)}bpm" : "")}").ToList();
        var health = DailyHealth.From(day);
        if (health.Steps is { } steps) parts.Add($"{N(steps)} steps");
        if (health.RestingHeartRate is { } resting) parts.Add($"resting {N(resting)}bpm");
        if (health.StressAverage is { } stress) parts.Add($"stress {N(stress)}");
        var food = FoodLog.Totals(day);
        if (food.Items > food.WithoutCalories) parts.Add($"ate {N(food.Kcal)}kcal{(food.WithoutCalories > 0 ? " or more" : "")}");
        if (food.WaterMl > 0) parts.Add($"water {N(food.WaterMl)}ml");
        return $"- {day.Day}: {(parts.Count > 0 ? string.Join(", ", parts) : "no recorded activity")}";
    }

    private static string ReportLine(MedicalReport report) =>
        $"- {report.Id} ({report.ReportDate ?? DateOnly.FromDateTime(report.UploadedAt.LocalDateTime):yyyy-MM-dd}): {(report.DataPoints.Count == 0 ? "no automatically-extracted values" : string.Join(", ", report.DataPoints.Take(6).Select(p => $"{p.Metric} {p.Value.ToString(CultureInfo.InvariantCulture)}{p.Unit}")))}";
}

/// <summary>
/// Finds texts that share words with a query, entirely on this computer. Words and three-letter pieces are counted, so
/// "cholesterol" still meets "cholest". Computed when asked: a personal archive has too few reports to need a stored index.
/// </summary>
public static class TextSearch
{
    /// <summary>The items that have anything in common with the query, best match first.</summary>
    public static List<T> Rank<T>(string query, IEnumerable<T> items, Func<T, string> text)
    {
        var wanted = Weights(query);
        return items.Select(item => (item, score: Similarity(wanted, Weights(text(item))))).Where(x => x.score > 0).OrderByDescending(x => x.score).Select(x => x.item).ToList();
    }

    private static Dictionary<string, double> Weights(string text)
    {
        var counts = new Dictionary<string, double>();
        void Add(string token) => counts[token] = counts.GetValueOrDefault(token) + 1;
        var clean = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormKD).ToLowerInvariant())
            if (char.IsLetterOrDigit(c)) clean.Append(c);
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) clean.Append(' ');
        foreach (var word in clean.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Add(word);
            for (var i = 0; i + 3 <= word.Length; i++) Add("~" + word.Substring(i, 3));
        }
        return counts;
    }

    private static double Similarity(Dictionary<string, double> a, Dictionary<string, double> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        var shared = a.Sum(p => p.Value * b.GetValueOrDefault(p.Key));
        return shared / Math.Sqrt(a.Values.Sum(v => v * v) * b.Values.Sum(v => v * v));
    }
}
