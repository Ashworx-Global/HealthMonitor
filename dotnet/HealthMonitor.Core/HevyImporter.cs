using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HealthMonitor.Core;

/// <summary>Thrown for a Hevy API failure the caller should show to the user (bad key, network error, etc.).</summary>
public sealed class HevyApiException(string message) : Exception(message);

/// <summary>
/// Real Hevy API import — the equivalent of the real app's Hevy sync (out of scope there as
/// "API client or CSV parser"; this PoC builds the API client). Calls Hevy's public REST API
/// (developers.hevy.com) directly: GET /v1/workouts, paginated (max 10 per page per Hevy's own
/// limit), authenticated with the "api-key" header a Hevy Pro user gets from
/// Settings → Developer in the Hevy app. Maps each Hevy workout onto this PoC's existing
/// Activity/StrengthWorkout model (the same shape <see cref="SampleHevyGenerator"/> produces),
/// grouped by UTC day and merged into the archive the same way a FIT import is.
/// </summary>
public static class HevyImporter
{
    private const string BaseUrl = "https://api.hevyapp.com";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public sealed record ImportResult(int WorkoutsImported, DateOnly? EarliestDay, DateOnly? LatestDay);

    /// <summary>
    /// Fetches every workout on the account (up to <paramref name="maxPages"/> pages of 10, Hevy's
    /// own page-size cap) and merges them into the archive, one <see cref="ArchiveStore.MergeAsync"/>
    /// call per day touched.
    /// </summary>
    public static async Task<ImportResult> ImportAsync(ArchiveStore archive, string apiKey, int maxPages = 50, CancellationToken ct = default) =>
        await ImportAsync(archive, apiKey, BaseUrl, maxPages, ct);

    /// <summary>Overload taking an explicit base URL, so tests can point this at a local mock instead of the real Hevy API.</summary>
    public static async Task<ImportResult> ImportAsync(ArchiveStore archive, string apiKey, string baseUrl, int maxPages, CancellationToken ct = default)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.Add("api-key", apiKey);

        var byDay = new Dictionary<DateOnly, List<Activity>>();
        var page = 1;
        var pageCount = 1;
        while (page <= pageCount && page <= maxPages)
        {
            using var response = await http.GetAsync($"/v1/workouts?page={page}&pageSize=10", ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new HevyApiException("Hevy rejected this API key (401 Unauthorized). Check it under Hevy → Settings → Developer.");
            if (!response.IsSuccessStatusCode)
                throw new HevyApiException($"Hevy returned {(int)response.StatusCode} {response.StatusCode}.");

            var body = await response.Content.ReadFromJsonAsync<HevyWorkoutsResponse>(JsonOptions, ct)
                ?? throw new HevyApiException("Empty response from Hevy.");
            pageCount = body.PageCount;

            foreach (var w in body.Workouts)
            {
                var activity = MapWorkout(w);
                var day = DateOnly.FromDateTime(activity.StartedAt.UtcDateTime);
                if (!byDay.TryGetValue(day, out var list)) byDay[day] = list = [];
                list.Add(activity);
            }
            page++;
        }

        foreach (var (day, activities) in byDay)
        {
            var source = new SourceRef { Sha256 = Guid.NewGuid().ToString("N"), OriginalName = "Hevy API import", Kind = "hevy-api" };
            await archive.MergeAsync(day, activities, [], source, ct: ct);
        }

        return new ImportResult(
            byDay.Values.Sum(l => l.Count),
            byDay.Count > 0 ? byDay.Keys.Min() : null,
            byDay.Count > 0 ? byDay.Keys.Max() : null);
    }

    private static Activity MapWorkout(HevyWorkout w)
    {
        var start = DateTimeOffset.Parse(w.StartTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        var end = DateTimeOffset.Parse(w.EndTime, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

        var exercises = w.Exercises.Select(e => new StrengthExercise
        {
            Title = e.Title,
            Notes = e.Notes,
            Sets = e.Sets.Select(s => new StrengthSet
            {
                Index = (int)s.Index,
                Type = s.Type,
                WeightKg = s.WeightKg,
                Reps = s.Reps is { } r ? (int)r : null,
                DistanceMeters = s.DistanceMeters,
                DurationSeconds = s.DurationSeconds,
                Rpe = s.Rpe,
            }).ToList(),
        }).ToList();

        var workout = new StrengthWorkout
        {
            WorkoutId = w.Id,
            Title = w.Title,
            Description = w.Description,
            Exercises = exercises,
        };

        return new Activity
        {
            Id = $"hevy:{w.Id}",
            Sport = "Strength training",
            StartedAt = start,
            DurationSeconds = Math.Max(0, (end - start).TotalSeconds),
            Source = "hevy",
            Workout = workout,
        };
    }

    private sealed class HevyWorkoutsResponse
    {
        [JsonPropertyName("page")] public int Page { get; set; }
        [JsonPropertyName("page_count")] public int PageCount { get; set; } = 1;
        [JsonPropertyName("workouts")] public List<HevyWorkout> Workouts { get; set; } = [];
    }

    private sealed class HevyWorkout
    {
        [JsonPropertyName("id")] public required string Id { get; set; }
        [JsonPropertyName("title")] public required string Title { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
        [JsonPropertyName("start_time")] public required string StartTime { get; set; }
        [JsonPropertyName("end_time")] public required string EndTime { get; set; }
        [JsonPropertyName("exercises")] public List<HevyExercise> Exercises { get; set; } = [];
    }

    private sealed class HevyExercise
    {
        [JsonPropertyName("title")] public required string Title { get; set; }
        [JsonPropertyName("notes")] public string? Notes { get; set; }
        [JsonPropertyName("sets")] public List<HevySet> Sets { get; set; } = [];
    }

    private sealed class HevySet
    {
        [JsonPropertyName("index")] public double Index { get; set; }
        [JsonPropertyName("type")] public required string Type { get; set; }
        [JsonPropertyName("weight_kg")] public double? WeightKg { get; set; }
        [JsonPropertyName("reps")] public double? Reps { get; set; }
        [JsonPropertyName("distance_meters")] public double? DistanceMeters { get; set; }
        [JsonPropertyName("duration_seconds")] public double? DurationSeconds { get; set; }
        [JsonPropertyName("rpe")] public double? Rpe { get; set; }
    }
}
