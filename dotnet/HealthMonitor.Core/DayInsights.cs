using System.Text.Json;

namespace HealthMonitor.Core;

/// <summary>
/// Optional AI commentary on one day. Only daily
/// totals are sent, never GPS, files or identifiers, and a reply with numbers or unknown dates is discarded.
/// </summary>
public static class DayInsights
{
    public sealed record Insight(string? Text, string? Problem);

    private const string SystemPrompt =
        "Write cautious, evidence-based, non-medical commentary about comparable trends in the supplied daily health aggregates. " +
        "Rules: write NO digits or numbers at all (describe trends in words such as \"higher\", \"fewer\", \"steady\"); " +
        "mention no dates that are not in the input; make no diagnoses; make no claims about sleep unless sleep data is present. " +
        "Reply with only a JSON object, no code fences: {\"commentary\":\"...\",\"dates\":[\"YYYY-MM-DD\"]} where dates lists the input days your commentary relies on.";

    public static async Task<Insight> RequestAsync(DayData day, IReadOnlyList<DayData> history, AiSettings ai, HttpClient? http = null)
    {
        var (content, problem) = await AiClient.AskAsync(SystemPrompt, JsonSerializer.Serialize(new { day = SafeDay(day), history = history.Select(SafeDay) }, AiClient.JsonOptions), ai, http);
        return content is null ? new(null, problem) : Check(content, KnownDays(day, history));
    }

    private static HashSet<string> KnownDays(DayData day, IReadOnlyList<DayData> history) => history.Select(d => d.Day).Append(day.Day).ToHashSet();

    /// <summary>The only view of a day that may leave this computer.</summary>
    internal static object SafeDay(DayData day)
    {
        var health = DailyHealth.From(day);
        var food = FoodLog.Totals(day);
        return new
        {
            day = day.Day,
            activities = day.Activities.Select(a => new { sport = a.Sport, a.DurationSeconds, a.DistanceMeters, a.AvgHeartRateBpm, a.Calories, a.AscentMeters, strengthSets = a.Workout?.TotalSets, strengthVolumeKg = a.Workout?.VolumeKg }),
            health = new
            {
                steps = health.Steps,
                heartRate = health.HeartRate is { } h ? new { average = h.Average, min = h.Min, max = h.Max } : null,
                restingHeartRate = health.RestingHeartRate,
                stressAverage = health.StressAverage,
                intensityMinutes = health.IntensityMinutes is { } m ? new { moderate = m.Moderate, vigorous = m.Vigorous, total = m.Total } : null,
            },
            // Totals only, never what was eaten.
            food = food.Items == 0 ? null : new { kcal = food.Items > food.WithoutCalories ? Math.Round(food.Kcal) : (double?)null, itemsWithoutCalories = food.WithoutCalories, proteinG = food.AnyNutrients ? Math.Round(food.Protein) : (double?)null, itemsWithoutProtein = food.Items - food.WithNutrients, waterMl = food.WaterMl },
        };
    }

    private static Insight Check(string content, HashSet<string> knownDays)
    {
        using var json = AiClient.JsonIn(content);
        if (json is null) return new(null, "The AI reply did not contain the requested JSON");
        var text = json.RootElement.TryGetProperty("commentary", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
        var dates = json.RootElement.TryGetProperty("dates", out var d) && d.ValueKind == JsonValueKind.Array ? d.EnumerateArray().Select(x => x.ToString()).ToList() : [];
        return CheckCommentary(text, dates, knownDays);
    }

    /// <summary>Accepts commentary only when it can be trusted: short, free of numbers that cannot be checked, and citing known days.</summary>
    internal static Insight CheckCommentary(string text, IReadOnlyList<string> dates, IReadOnlySet<string> knownDays)
    {
        text = text.Trim();
        if (text.Length == 0) return new(null, "The AI reply had no commentary");
        if (text.Length > 1200) return new(null, "The AI commentary was too long and was discarded");
        if (text.Any(char.IsDigit)) return new(null, "The AI commentary contained numbers, which cannot be checked against your data, so it was discarded");
        if (dates.Count == 0 || !dates.All(knownDays.Contains)) return new(null, "The AI commentary cited dates that are not in your data, so it was discarded");
        return new($"{text}\n\nEvidence dates: {string.Join(", ", dates)}.", null);
    }
}
