using System.Text.Json;

namespace HealthMonitor.Core;

/// <summary>Copies activities, gym workouts, health readings and day summaries out of the main (Electron) app's archive. That archive is only ever read.</summary>
public static class MainAppArchive
{
    public sealed record Result(int Imported, int AlreadyHere, int Readings, List<string> Problems, DateOnly? Latest);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>What the main app's settings say. Every value is null when that app has not been set up here.</summary>
    public sealed record Settings(string? ArchiveRoot, TimeZoneInfo? TimeZone, AiSettings? Ai);

    public static async Task<Settings> LoadSettingsAsync()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "garmin-data", "settings.json");
        if (!File.Exists(file)) return new Settings(null, null, null);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(file));
        string? Text(string name) => json.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
        var zone = Text("timeZone") is { } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var found) ? found : null;
        var ai = json.RootElement.TryGetProperty("ai", out var item) ? item.Deserialize<AiSettings>(JsonOptions) : null;
        return new Settings(Text("archiveRoot"), zone, ai is { Endpoint.Length: > 0, Model: not null, KeyRef: not null } ? ai : null);
    }

    /// <summary>The archive to import from: the folder in the main app's settings, else a GarminData folder in Google Drive, else null.</summary>
    public static string? FindRoot(string? configured, string? home = null) =>
        Directory.Exists(configured) ? configured : GoogleDrive.FindArchive(home);

    /// <summary>Safe to repeat: what is already in <paramref name="target"/> is left alone. Progress reports days done out of the total.</summary>
    public static async Task<Result> ImportAsync(string mainRoot, ArchiveStore target, IProgress<(int Done, int Total)>? progress = null)
    {
        int imported = 0, already = 0, readings = 0, done = 0;
        var problems = new List<string>();
        DateOnly? latest = null;
        var days = new ArchiveStore(mainRoot).ListDays().ToList();
        var gate = new Lock();
        // The archive is often on a cloud drive, where each file is slow but several at once are fine. Days are separate files, so they cannot clash.
        await Parallel.ForEachAsync(days, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (day, _) =>
        {
            try
            {
                var (added, known, health) = await ImportDayAsync(mainRoot, target, day);
                lock (gate)
                {
                    imported += added; already += known; readings += health;
                    if (added + known > 0 && (latest is null || day > latest)) latest = day;
                }
            }
            catch (Exception ex) { lock (gate) problems.Add($"{day:yyyy-MM-dd}: {ex.Message}"); }
            progress?.Report((Interlocked.Increment(ref done), days.Count));
        });
        return new Result(imported, already, readings, problems, latest);
    }

    private static async Task<(int Added, int Known, int Readings)> ImportDayAsync(string mainRoot, ArchiveStore target, DateOnly day)
    {
        var folder = Path.Combine(mainRoot, $"{day:yyyy}", $"{day:MM}", $"{day:dd}");
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "data", "day.json")));
        var data = await target.LoadOrCreateAsync(day);
        var changed = false;
        int added = 0, known = 0;
        var decoded = new Dictionary<string, List<Activity>>();
        foreach (var item in json.RootElement.GetProperty("activities").EnumerateArray())
        {
            var main = item.Deserialize<Activity>(JsonOptions)!;
            main.Workout ??= CompanionWorkout(item);
            if (data.Activities.Find(a => a.Id == main.Id) is { } existing)
            {
                known++;
                if (existing.Workout is null && main.Workout is not null) { existing.Workout = main.Workout; changed = true; }
                continue;
            }
            // Both apps identify a watch activity as "<file's SHA-256>:<session number>", and originals are kept as raw/<SHA-256>-<name>.
            // Decoding the original again brings the GPS route with it.
            var hash = main.Id.Split(':')[0];
            if (hash.Length == 64 && !decoded.ContainsKey(hash))
            {
                var file = Directory.EnumerateFiles(Path.Combine(folder, "raw"), $"{hash}-*").FirstOrDefault(f => f.EndsWith(".fit", StringComparison.OrdinalIgnoreCase));
                decoded[hash] = file is null ? [] : (await FitImporter.DecodeAsync(file)).Activities;
            }
            var activity = decoded.GetValueOrDefault(hash)?.Find(a => a.Id == main.Id) ?? main;
            activity.Workout = main.Workout;
            data.Activities.Add(activity);
            added++;
            changed = true;
        }

        var seen = data.Health.Select(Key).ToHashSet();
        var readings = json.RootElement.GetProperty("health").Deserialize<List<HealthMetric>>(JsonOptions)!.Where(h => seen.Add(Key(h))).ToList();
        data.Health.AddRange(readings);
        // Earlier imports left out the activity type, which adding up steps needs.
        var types = json.RootElement.GetProperty("health").Deserialize<List<HealthMetric>>(JsonOptions)!.Where(h => h.ActivityType is not null).GroupBy(Key).ToDictionary(g => g.Key, g => g.First().ActivityType);
        foreach (var reading in data.Health.Where(h => h.ActivityType is null && types.ContainsKey(Key(h)))) { reading.ActivityType = types[Key(reading)]; changed = true; }
        if (json.RootElement.TryGetProperty("observations", out var events))
        {
            var here = data.Observations.Select(o => (o.Kind, o.Timestamp)).ToHashSet();
            var missing = events.Deserialize<List<Observation>>(JsonOptions)!.Where(o => here.Add((o.Kind, o.Timestamp))).ToList();
            data.Observations.AddRange(missing);
            changed |= missing.Count > 0;
        }
        var sources = json.RootElement.GetProperty("sources").Deserialize<List<SourceRef>>(JsonOptions)!.Where(s => data.Sources.All(d => d.Sha256 != s.Sha256)).ToList();
        data.Sources.AddRange(sources);
        if (changed || readings.Count > 0 || sources.Count > 0) await target.SaveAsync(day, data);
        var summary = Path.Combine(folder, "summary.md");
        if (File.Exists(summary) && await target.LoadSummaryAsync(day) is null) await target.SaveSummaryAsync(day, await File.ReadAllTextAsync(summary));
        return (added, known, readings.Count);

        static (string, DateTimeOffset, double, string?) Key(HealthMetric h) => (h.Kind, h.Timestamp, h.Value, h.SourceHash);
    }

    /// <summary>Sets logged in the phone companion, which the main app stores under "strength" with its own field names.</summary>
    private static StrengthWorkout? CompanionWorkout(JsonElement activity)
    {
        if (!activity.TryGetProperty("strength", out var strength)) return null;
        return new StrengthWorkout
        {
            WorkoutId = strength.GetProperty("workoutId").GetString()!,
            Title = strength.GetProperty("name").GetString()!,
            Exercises = strength.GetProperty("exercises").EnumerateArray().Select(e => new StrengthExercise
            {
                Title = e.GetProperty("name").GetString()!,
                Sets = e.GetProperty("sets").EnumerateArray().Select((s, i) => new StrengthSet
                {
                    Index = i,
                    Type = s.TryGetProperty("kind", out var kind) ? kind.GetString()! : "normal",
                    WeightKg = s.TryGetProperty("weightKg", out var weight) ? weight.GetDouble() : null,
                    Reps = s.TryGetProperty("reps", out var reps) ? (int)reps.GetDouble() : null,
                }).ToList(),
            }).ToList(),
        };
    }
}
