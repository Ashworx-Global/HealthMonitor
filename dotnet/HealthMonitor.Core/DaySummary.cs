using System.Globalization;

namespace HealthMonitor.Core;

/// <summary>One day's health readings condensed. Missing data stays null; it is never reported as zero.</summary>
public sealed record DailyHealth(double? Steps, (double Average, double Min, double Max, int Samples)? HeartRate, double? RestingHeartRate, double? StressAverage, (double Moderate, double Vigorous, double Total)? IntensityMinutes)
{
    /// <summary>The day's totals, worked out from its readings.</summary>
    public static DailyHealth From(DayData day)
    {
        List<HealthMetric> Readings(string kind) => day.Health.Where(h => h.Kind == kind).DistinctBy(h => (h.ActivityType, h.Timestamp)).ToList();
        // Steps are running totals per activity type, so take each type's peak and add them. Older imports did
        // not keep the type; adding those up could count steps twice, so they only contribute their peak.
        var steps = Readings("steps");
        double? stepTotal = steps.Count == 0 ? null
            : steps.Any(s => s.ActivityType is null) ? steps.Max(s => s.Value)
            : steps.GroupBy(s => s.ActivityType).Sum(g => g.Max(s => s.Value));
        var heart = Readings("heart_rate").Select(h => h.Value).ToList();
        var resting = Readings("resting_heart_rate").Concat(Readings("current_day_resting_heart_rate")).OrderBy(h => h.Timestamp).LastOrDefault();
        var stress = Readings("stress");
        double moderate = Readings("moderate_intensity_minutes").Sum(h => h.Value), vigorous = Readings("vigorous_intensity_minutes").Sum(h => h.Value);
        return new DailyHealth(stepTotal,
            heart.Count > 0 ? (Math.Round(heart.Average()), heart.Min(), heart.Max(), heart.Count) : null,
            resting?.Value,
            stress.Count > 0 ? Math.Round(stress.Average(h => h.Value), 1) : null,
            moderate + vigorous > 0 ? (moderate, vigorous, moderate + 2 * vigorous) : null);
    }
}

/// <summary>
/// The day's summary.md: facts from the archive plus optional AI commentary, between markers, so that
/// text written outside them is kept.
/// </summary>
public static class DaySummary
{
    private const string Start = "<!-- garmin-data:start -->", End = "<!-- garmin-data:end -->", AiHeading = "## AI commentary (not medical advice)";
    private static readonly string[] Condensed = ["steps", "heart_rate", "resting_heart_rate", "current_day_resting_heart_rate", "stress", "moderate_intensity_minutes", "vigorous_intensity_minutes"];

    public static string BuildFacts(DayData day, IReadOnlyList<DayData> history)
    {
        static string N(double value, string format = "0.##") => value.ToString(format, CultureInfo.InvariantCulture);
        var lines = new List<string> { $"# {day.Day}", "", "## Recorded activity" };
        if (day.Activities.Count == 0) lines.Add("No activity recorded in the backed-up files for this day.");
        foreach (var a in day.Activities)
        {
            var detail = new List<string> { a.Sport, $"{N(a.DurationSeconds / 60, "0.0")} min" };
            if (a.DistanceMeters is > 0 and var distance) detail.Add($"{N(distance / 1000, "0.00")} km");
            if (a.AvgHeartRateBpm is { } heart) detail.Add($"{N(heart)} bpm avg HR");
            if (a.Calories is { } calories) detail.Add($"{N(calories)} kcal");
            if (a.AscentMeters is { } ascent) detail.Add($"{N(ascent)} m ascent");
            lines.Add($"- {string.Join(" · ", detail)}");
            if (a.Workout is { } w) lines.Add($"  - {w.Title}: {w.Exercises.Count} exercises, {w.TotalSets} sets, {w.TotalReps} reps, {N(w.VolumeKg, "#,0.#")} kg total volume");
            foreach (var area in RouteFocus.Analyze(a)) lines.Add($"  - Focus area: {area.Title} at {N(area.StartMeters / 1000, "0.0")} km ({area.Metrics})");
        }
        lines.AddRange(["", "## Health"]);
        var daily = DailyHealth.From(day);
        if (daily.Steps is { } steps) lines.Add($"- Steps: {N(steps, "#,0")}");
        if (daily.HeartRate is { } rate) lines.Add($"- Heart rate: {N(rate.Average)} bpm average (range {N(rate.Min)}–{N(rate.Max)} bpm, {rate.Samples} readings)");
        if (daily.RestingHeartRate is { } resting) lines.Add($"- Resting heart rate: {N(resting)} bpm");
        if (daily.StressAverage is { } stress) lines.Add($"- Stress: {N(stress)} average score");
        if (daily.IntensityMinutes is { } minutes) lines.Add($"- Intensity minutes: {N(minutes.Total)} ({N(minutes.Moderate)} moderate, {N(minutes.Vigorous)} vigorous counted double)");
        foreach (var kind in day.Health.Where(h => !Condensed.Contains(h.Kind)).GroupBy(h => h.Kind))
            lines.Add($"- {kind.Key.Replace('_', ' ')}: {kind.Count()} readings, {N(kind.Min(h => h.Value))}–{N(kind.Max(h => h.Value))} {kind.First().Unit}");
        var sleep = day.Observations.Count(o => o.Kind.StartsWith("sleep_level:", StringComparison.Ordinal));
        if (sleep > 0) lines.Add($"- {sleep} sleep-level events decoded (not a verified total sleep duration).");
        if (day.Health.Count == 0 && sleep == 0) lines.Add("- No health readings in the backed-up files.");
        if (FoodLog.Describe(day) is { } food) lines.AddRange(["", "## Food and drink", $"- {food}"]);
        var rides = history.SelectMany(d => d.Activities).Where(a => a.DistanceMeters is > 0 && a.Sport.Equals("cycling", StringComparison.OrdinalIgnoreCase)).Select(a => a.DistanceMeters!.Value).ToList();
        if (rides.Count >= 3) lines.AddRange(["", "## Recent cycling comparison", $"- Previous {rides.Count} comparable rides averaged {N(rides.Average() / 1000, "0.00")} km. This is descriptive, not a training recommendation."]);
        lines.AddRange(["", "## Sources"]);
        lines.AddRange(day.Sources.Select(s => $"- {s.OriginalName} ({s.Kind}; SHA-256: {s.Sha256})"));
        return string.Join('\n', lines) + "\n";
    }

    /// <summary>Replace the managed block. Null commentary keeps any already there; empty removes it.</summary>
    public static string Update(string? previous, string facts, string? commentary)
    {
        commentary ??= Commentary(previous);
        var block = $"{Start}\n{facts.TrimEnd()}{(string.IsNullOrWhiteSpace(commentary) ? "" : $"\n\n{AiHeading}\n{commentary.Trim()}")}\n{End}";
        if (previous is null) return block + "\n";
        return Block(previous) is var (from, to) ? previous[..from] + block + previous[(to + End.Length)..] : $"{previous.TrimEnd()}\n\n{block}\n";
    }

    /// <summary>The summary as plain text for the screen: no markers, headings unmarked, file hashes left out.</summary>
    public static string ForDisplay(string summary)
    {
        var shown = new List<string>();
        var skipping = false;
        foreach (var line in summary.Split('\n'))
        {
            if (line.StartsWith('#')) skipping = line is "## Sources" || line.StartsWith("# ", StringComparison.Ordinal);
            if (line is Start or End) { skipping = false; continue; }
            if (!skipping) shown.Add(line.StartsWith("## ", StringComparison.Ordinal) ? line[3..].ToUpperInvariant() : line.Replace("- ", "• ", StringComparison.Ordinal));
        }
        return string.Join('\n', shown).Trim();
    }

    private static string? Commentary(string? summary)
    {
        if (summary is null || Block(summary) is not var (from, to)) return null;
        var block = summary[from..to];
        var at = block.IndexOf(AiHeading, StringComparison.Ordinal);
        return at >= 0 && block[(at + AiHeading.Length)..].Trim() is { Length: > 0 } text ? text : null;
    }

    private static (int From, int To)? Block(string summary)
    {
        int from = summary.IndexOf(Start, StringComparison.Ordinal), to = summary.IndexOf(End, StringComparison.Ordinal);
        return from >= 0 && to >= from ? (from, to) : null;
    }
}
