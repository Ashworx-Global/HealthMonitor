using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>The AI service chosen in the main app. KeyRef names an environment variable; the key itself is never stored.</summary>
public sealed record AiSettings(string Endpoint, string Model, string KeyRef);

/// <summary>
/// Optional AI commentary on one day. Equivalent of src/main/summary/ai.ts, with the same limits: only daily
/// totals are sent, never GPS, files or identifiers, and a reply with numbers or unknown dates is discarded.
/// </summary>
public static partial class DayInsights
{
    public sealed record Insight(string? Text, string? Problem);

    private const string SystemPrompt =
        "Write cautious, evidence-based, non-medical commentary about comparable trends in the supplied daily health aggregates. " +
        "Rules: write NO digits or numbers at all (describe trends in words such as \"higher\", \"fewer\", \"steady\"); " +
        "mention no dates that are not in the input; make no diagnoses; make no claims about sleep unless sleep data is present. " +
        "Reply with only a JSON object, no code fences: {\"commentary\":\"...\",\"dates\":[\"YYYY-MM-DD\"]} where dates lists the input days your commentary relies on.";

    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(120) };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static async Task<Insight> RequestAsync(DayData day, IReadOnlyList<DayData> history, AiSettings ai, HttpClient? http = null)
    {
        if (await ReadVariableAsync(ai.KeyRef) is not { } key) return new(null, $"Environment variable {ai.KeyRef} is not set");
        var messages = new object[]
        {
            new { role = "system", content = SystemPrompt },
            new { role = "user", content = JsonSerializer.Serialize(new { day = SafeDay(day), history = history.Select(SafeDay) }, JsonOptions) },
        };
        async Task<HttpResponseMessage> SendAsync(bool jsonMode)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, ai.Endpoint);
            request.Headers.Authorization = new("Bearer", key);
            // A string body has a known length; some servers refuse a chunked one.
            request.Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, object?> { ["model"] = ai.Model, ["temperature"] = 0.2, ["messages"] = messages, ["response_format"] = jsonMode ? new { type = "json_object" } : null }
                .Where(p => p.Value is not null).ToDictionary(), JsonOptions), System.Text.Encoding.UTF8, "application/json");
            return await (http ?? SharedHttp).SendAsync(request);
        }
        try
        {
            var response = await SendAsync(true);
            // Some models reject JSON mode; the prompt alone asks for JSON, so retry without it.
            if ((int)response.StatusCode == 400) { response.Dispose(); response = await SendAsync(false); }
            using (response)
            {
                if (!response.IsSuccessStatusCode) return new(null, $"The AI service returned HTTP {(int)response.StatusCode}");
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var content = body.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
                return Check(content, history.Select(d => d.Day).Append(day.Day).ToHashSet());
            }
        }
        catch (TaskCanceledException) { return new(null, "The AI service took too long to answer"); }
        catch (HttpRequestException ex) { return new(null, $"Could not reach the AI service: {ex.Message}"); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException) { return new(null, "The AI service's reply was not in the expected form"); }
    }

    /// <summary>The only view of a day that may leave this computer.</summary>
    private static object SafeDay(DayData day)
    {
        var health = DailyHealth.From(day);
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
        };
    }

    private static Insight Check(string content, HashSet<string> knownDays)
    {
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        if (start < 0 || end <= start) return new(null, "The AI reply did not contain the requested JSON");
        using var json = JsonDocument.Parse(content[start..(end + 1)]);
        var text = json.RootElement.TryGetProperty("commentary", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()!.Trim() : "";
        if (text.Length == 0) return new(null, "The AI reply had no commentary");
        if (text.Length > 1200) return new(null, "The AI commentary was too long and was discarded");
        if (text.Any(char.IsDigit)) return new(null, "The AI commentary contained numbers, which cannot be checked against your data, so it was discarded");
        var dates = json.RootElement.TryGetProperty("dates", out var d) && d.ValueKind == JsonValueKind.Array ? d.EnumerateArray().Select(x => x.ToString()).ToList() : [];
        if (dates.Count == 0 || !dates.All(knownDays.Contains)) return new(null, "The AI commentary cited dates that are not in your data, so it was discarded");
        return new($"{text}\n\nEvidence dates: {string.Join(", ", dates)}.", null);
    }

    /// <summary>Apps started from a launcher or IDE often miss variables set in ~/.profile, so ask the login shell too.</summary>
    private static async Task<string?> ReadVariableAsync(string name)
    {
        if (!VariableName().IsMatch(name)) return null;
        if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value) return value;
        if (OperatingSystem.IsWindows()) return null;
        var shell = Environment.GetEnvironmentVariable("SHELL") is { } s && s.StartsWith('/') ? s : "/bin/sh";
        try
        {
            // The name is checked above, so it cannot inject shell syntax.
            using var process = Process.Start(new ProcessStartInfo(shell, ["-l", "-c", $"printf '%s' \"${{{name}}}\""]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { return (await process.StandardOutput.ReadToEndAsync(limit.Token)).Trim() is { Length: > 0 } found ? found : null; }
            catch (OperationCanceledException) { process.Kill(); return null; }
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    [GeneratedRegex("^[A-Z_][A-Z_0-9]*$")]
    private static partial Regex VariableName();
}
