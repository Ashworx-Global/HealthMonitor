using System.Globalization;
using System.Net;
using System.Text.Json;

namespace HealthMonitor.Core;

/// <summary>Thrown for a Hevy problem the user should be told about (bad key, network error, wrong file).</summary>
public sealed class HevyException(string message) : Exception(message);

/// <summary>A workout from Hevy with the exact bytes it came as, which are kept in the archive.</summary>
public sealed record HevyWorkout(StrengthWorkout Workout, byte[] Raw, string FileName, string Kind);

/// <summary>Hevy's public API (Hevy Pro accounts): https://api.hevyapp.com/docs. The key is only ever sent to Hevy.</summary>
public static class HevyApi
{
    public const string BaseUrl = "https://api.hevyapp.com";
    /// <summary>The API refuses larger pages.</summary>
    private const int PageSize = 10;
    private const int MaxPages = 2000;

    /// <summary>All workouts, or with <paramref name="since"/> only those changed or deleted after that moment.</summary>
    public static async Task<(List<HevyWorkout> Workouts, List<string> Deleted)> FetchAsync(string key, DateTimeOffset? since, string baseUrl = BaseUrl, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(30) };
        if (!http.DefaultRequestHeaders.TryAddWithoutValidation("api-key", key.Trim())) throw new HevyException("That is not a usable Hevy API key");
        var workouts = new Dictionary<string, HevyWorkout>();
        var deleted = new HashSet<string>();
        var (path, list) = since is { } s ? ($"/v1/workouts/events?since={Uri.EscapeDataString(s.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))}&", "events") : ("/v1/workouts?", "workouts");
        var pages = 1;
        for (var page = 1; page <= pages && page <= MaxPages; page++)
        {
            using var body = await GetAsync(http, $"{path}page={page}&pageSize={PageSize}", ct);
            // Hevy answers 404 for a page past the end.
            if (body is null) { if (page == 1 && since is null) throw new HevyException("Hevy returned HTTP 404 for the workout list"); break; }
            try
            {
                if (body.RootElement.TryGetProperty("page_count", out var count)) pages = count.GetInt32();
                progress?.Report($"Reading Hevy page {page} of {pages}");
                foreach (var item in body.RootElement.GetProperty(list).EnumerateArray())
                {
                    if (since is null) { var w = Map(item); workouts[w.Workout.WorkoutId] = w; continue; }
                    // Events come newest first, so the first one seen for a workout is what counts.
                    var type = item.GetProperty("type").GetString();
                    var id = type == "deleted" ? item.GetProperty("id").GetString()! : type == "updated" ? item.GetProperty("workout").GetProperty("id").GetString()! : null;
                    if (id is null || workouts.ContainsKey(id) || deleted.Contains(id)) continue;
                    if (type == "deleted") deleted.Add(id); else workouts[id] = Map(item.GetProperty("workout"));
                }
            }
            catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException) { throw new HevyException("Hevy sent a reply that is not in the expected form"); }
        }
        return ([.. workouts.Values], [.. deleted]);
    }

    private static async Task<JsonDocument?> GetAsync(HttpClient http, string path, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(path, ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new HevyException("Hevy rejected the API key. It needs a Hevy Pro account; create a key under Hevy → Settings → Developer.");
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new HevyException("Hevy is limiting requests. Try again in a few minutes.");
            if (!response.IsSuccessStatusCode) throw new HevyException($"Hevy returned HTTP {(int)response.StatusCode}");
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        }
        catch (HttpRequestException ex) { throw new HevyException($"Could not reach Hevy: {ex.Message}"); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new HevyException("Hevy did not answer within 30 seconds"); }
        catch (JsonException) { throw new HevyException("Hevy sent a reply that is not JSON"); }
    }

    private static HevyWorkout Map(JsonElement w)
    {
        static string? Text(JsonElement from, string name) => from.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
        static double? Number(JsonElement from, string name) => from.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        static DateTimeOffset Time(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        var id = w.GetProperty("id").GetString()!;
        var workout = new StrengthWorkout
        {
            WorkoutId = id, Title = Text(w, "title") ?? "Workout", Description = Text(w, "description"), Origin = "api",
            StartedAt = Time(w.GetProperty("start_time").GetString()!), EndedAt = Time(w.GetProperty("end_time").GetString()!),
            Exercises = w.GetProperty("exercises").EnumerateArray().Select(e => new StrengthExercise
            {
                Title = Text(e, "title") ?? "Exercise", Notes = Text(e, "notes"),
                Sets = e.GetProperty("sets").EnumerateArray().Select((s, i) => new StrengthSet
                {
                    Index = (int)(Number(s, "index") ?? i), Type = Text(s, "type") ?? "normal", WeightKg = Number(s, "weight_kg"), Reps = (int?)Number(s, "reps"),
                    DistanceMeters = Number(s, "distance_meters"), DurationSeconds = Number(s, "duration_seconds"), Rpe = Number(s, "rpe"),
                }).ToList(),
            }).ToList(),
        };
        return new HevyWorkout(workout, System.Text.Encoding.UTF8.GetBytes(w.GetRawText()), $"hevy-{string.Concat(id.Where(c => char.IsLetterOrDigit(c) || c == '-'))}.json", "hevy-api");
    }
}
