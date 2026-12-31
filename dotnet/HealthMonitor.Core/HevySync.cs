using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>
/// Brings gym workouts from Hevy into the archive, from its API or a CSV export. A workout is attached to the watch session
/// it overlaps, so a gym visit is one entry with heart rate from the watch and sets from Hevy. Safe to repeat.
/// </summary>
public static partial class HevySync
{
    public sealed record Result(int Workouts, int Deleted, List<DateOnly> Days, List<string> Problems);

    /// <summary>Kept in the archive as hevy-sync.json: where the last sync got to, and which CSV files were read.</summary>
    private sealed class State
    {
        public DateTimeOffset? Since { get; set; }
        public Dictionary<string, string> CsvFiles { get; init; } = [];
    }

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    /// <summary>One at a time: a folder check during an API sync would work from the same list of days.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Everything on the first sync, then only what changed. <paramref name="everything"/> starts over.</summary>
    public static async Task<Result> SyncAsync(ArchiveStore archive, TimeZoneInfo zone, string key, bool everything = false, IProgress<string>? progress = null, string baseUrl = HevyApi.BaseUrl)
    {
        await Gate.WaitAsync();
        try
        {
            var state = LoadState(archive);
            var started = DateTimeOffset.UtcNow;
            var (workouts, deleted) = await HevyApi.FetchAsync(key, everything ? null : state.Since, baseUrl, progress);
            var result = await ApplyAsync(archive, zone, workouts, deleted, progress);
            // After a problem, ask for the same changes again next time. The overlap allows for clocks that disagree.
            if (result.Problems.Count == 0) { state.Since = started.AddMinutes(-5); SaveState(archive, state); }
            return result;
        }
        finally { Gate.Release(); }
    }

    public static async Task<Result> ImportCsvAsync(ArchiveStore archive, TimeZoneInfo zone, string file, IProgress<string>? progress = null)
    {
        await Gate.WaitAsync();
        try { return await ApplyAsync(archive, zone, HevyCsv.Read(await File.ReadAllTextAsync(file), zone), [], progress); }
        finally { Gate.Release(); }
    }

    /// <summary>Imports exports that are new or changed in the watched folder. Returns null when there was nothing to do.</summary>
    public static async Task<Result?> ImportFolderAsync(ArchiveStore archive, TimeZoneInfo zone, string folder)
    {
        await Gate.WaitAsync();
        try
        {
            var state = LoadState(archive);
            Result? total = null;
            foreach (var file in Directory.EnumerateFiles(folder).Where(f => f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
            {
                var info = new FileInfo(file);
                // Still being written or downloaded: the next look takes it.
                if (DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromSeconds(3)) continue;
                var stamp = $"{info.Length}|{info.LastWriteTimeUtc.Ticks}";
                if (state.CsvFiles.GetValueOrDefault(file) == stamp) continue;
                Result one;
                try { one = await ApplyAsync(archive, zone, HevyCsv.Read(await File.ReadAllTextAsync(file), zone), [], null); }
                catch (HevyException ex) { one = new Result(0, 0, [], [$"{info.Name}: {ex.Message}"]); }
                state.CsvFiles[file] = stamp;
                total = total is null ? one : new Result(total.Workouts + one.Workouts, 0, total.Days.Union(one.Days).Order().ToList(), [.. total.Problems, .. one.Problems]);
            }
            if (total is not null) SaveState(archive, state);
            return total;
        }
        finally { Gate.Release(); }
    }

    private static async Task<Result> ApplyAsync(ArchiveStore archive, TimeZoneInfo zone, List<HevyWorkout> incoming, List<string> deleted, IProgress<string>? progress)
    {
        if (incoming.Count == 0 && deleted.Count == 0) return new Result(0, 0, [], []);
        DateOnly DayOf(HevyWorkout w) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(w.Workout.StartedAt!.Value, zone).DateTime);
        // Where each workout is now: an edit in Hevy can move one to another day.
        var ids = incoming.Select(w => w.Workout.WorkoutId).Concat(deleted).ToHashSet();
        var goneFrom = new Dictionary<DateOnly, HashSet<string>>();
        foreach (var day in archive.ListDays())
            if (WorkoutsOf(await archive.LoadOrCreateAsync(day)).Where(ids.Contains).ToHashSet() is { Count: > 0 } here) goneFrom[day] = here;

        var byDay = incoming.GroupBy(DayOf).ToDictionary(g => g.Key, g => g.ToList());
        var changed = new List<DateOnly>();
        var problems = new List<string>();
        var removed = 0;
        foreach (var day in byDay.Keys.Union(goneFrom.Keys).Order())
        {
            progress?.Report($"Updating {day:d MMMM yyyy}");
            try
            {
                var arriving = byDay.GetValueOrDefault(day) ?? [];
                var sources = new List<SourceRef>();
                foreach (var w in arriving)
                {
                    var hash = Convert.ToHexStringLower(SHA256.HashData(w.Raw));
                    await archive.BackUpAsync(day, hash, w.FileName, w.Raw);
                    sources.Add(new SourceRef { Sha256 = hash, OriginalName = w.FileName, Kind = w.Kind });
                }
                if (!await archive.UpdateDayAsync(day, data => Reconcile(data, arriving.Select(w => w.Workout).ToList(), goneFrom.GetValueOrDefault(day) ?? [], sources))) continue;
                changed.Add(day);
                await archive.RefreshSummaryAsync(day);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { problems.Add($"{day:yyyy-MM-dd}: {ex.Message}"); }
        }
        removed = goneFrom.Values.SelectMany(x => x).Intersect(deleted).Distinct().Count();
        return new Result(incoming.Count, removed, changed, problems);
    }

    private static bool IsSample(StrengthWorkout w) => w.WorkoutId.StartsWith("sample-hevy-", StringComparison.Ordinal);
    private static IEnumerable<string> WorkoutsOf(DayData day) => day.Activities.Where(a => a.Source is not ("phone" or "companion")).Select(a => a.Workout?.WorkoutId).OfType<string>();

    /// <summary>
    /// Rebuilds the day's gym entries from the Hevy workouts it has, minus <paramref name="replaced"/>, plus <paramref name="arriving"/>.
    /// Workouts logged on the phone are never touched. Returns whether anything changed.
    /// </summary>
    internal static bool Reconcile(DayData day, List<StrengthWorkout> arriving, IReadOnlySet<string> replaced, List<SourceRef> sources)
    {
        var before = JsonSerializer.Serialize(day.Activities);
        var arrivingIds = arriving.Select(w => w.WorkoutId).ToHashSet();
        var ids = new Dictionary<string, string>(); // a workout that stands alone keeps the entry id it had
        var workouts = new List<StrengthWorkout>();
        for (var i = day.Activities.Count - 1; i >= 0; i--)
        {
            var a = day.Activities[i];
            if (a.Workout is not { } w || a.Source is "phone" or "companion" || IsSample(w)) continue;
            var alone = a.Source == "hevy";
            // Sets attached to a watch session by an older version have no origin; leave those alone unless they are being replaced.
            if (!alone && w.Origin is null && !replaced.Contains(w.WorkoutId) && !arrivingIds.Contains(w.WorkoutId)) continue;
            if (alone) { ids[w.WorkoutId] = a.Id; day.Activities.RemoveAt(i); } else a.Workout = null;
            if (replaced.Contains(w.WorkoutId) || arrivingIds.Contains(w.WorkoutId)) continue;
            workouts.Add(w.StartedAt is not null && w.EndedAt is not null ? w : new StrengthWorkout
            {
                WorkoutId = w.WorkoutId, Title = w.Title, Description = w.Description, Exercises = w.Exercises, Origin = w.Origin ?? "api",
                StartedAt = w.StartedAt ?? a.StartedAt, EndedAt = w.EndedAt ?? a.StartedAt.AddSeconds(a.DurationSeconds),
            });
        }
        workouts.AddRange(arriving);
        // The export's copy of a workout the API delivered too. It has minute resolution, so the starts can differ a little.
        workouts.RemoveAll(w => w.Origin == "csv" && workouts.Any(o => o.Origin == "api" && o.Title.Trim().Equals(w.Title.Trim(), StringComparison.OrdinalIgnoreCase) && (o.StartedAt - w.StartedAt)!.Value.Duration() < TimeSpan.FromSeconds(90)));

        foreach (var w in workouts.OrderBy(w => w.StartedAt))
        {
            var seconds = Math.Max(0, (w.EndedAt - w.StartedAt)!.Value.TotalSeconds);
            var session = day.Activities.Where(a => a.Workout is null && a.Source is not ("hevy" or "phone" or "companion") && SameVisit(a, w.StartedAt!.Value, seconds)).MaxBy(a => Overlap(a, w.StartedAt!.Value, seconds));
            if (session is not null) session.Workout = w;
            else day.Activities.Add(new Activity { Id = ids.GetValueOrDefault(w.WorkoutId, $"hevy:{w.WorkoutId}"), Sport = "Strength training", StartedAt = w.StartedAt!.Value, DurationSeconds = seconds, Source = "hevy", Workout = w });
        }
        day.Activities.Sort((a, b) => a.StartedAt.CompareTo(b.StartedAt));
        if (JsonSerializer.Serialize(day.Activities) == before) return false;
        day.Sources.AddRange(sources.Where(s => day.Sources.All(d => d.Sha256 != s.Sha256)));
        return true;
    }

    private static double Overlap(Activity a, DateTimeOffset start, double seconds)
    {
        var from = a.StartedAt > start ? a.StartedAt : start;
        var to = a.StartedAt.AddSeconds(a.DurationSeconds) < start.AddSeconds(seconds) ? a.StartedAt.AddSeconds(a.DurationSeconds) : start.AddSeconds(seconds);
        return Math.Max(0, (to - from).TotalSeconds);
    }

    /// <summary>Same gym visit: a gym-like sport that overlaps by half of the shorter one, or ten minutes.</summary>
    private static bool SameVisit(Activity a, DateTimeOffset start, double seconds) =>
        GymSport().IsMatch(a.Sport) && Overlap(a, start, seconds) is > 0 and var overlap && overlap >= Math.Min(600, 0.5 * Math.Min(a.DurationSeconds, seconds));

    private static string StateFile(ArchiveStore archive) => Path.Combine(archive.ArchiveRoot, "hevy-sync.json");

    private static State LoadState(ArchiveStore archive)
    {
        try { return File.Exists(StateFile(archive)) ? JsonSerializer.Deserialize<State>(File.ReadAllText(StateFile(archive)), Options) ?? new State() : new State(); }
        catch (JsonException) { return new State(); } // costs one full sync, which is safe to repeat
    }

    private static void SaveState(ArchiveStore archive, State state)
    {
        Directory.CreateDirectory(archive.ArchiveRoot);
        var temp = $"{StateFile(archive)}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, Options));
        File.Move(temp, StateFile(archive), overwrite: true);
    }

    // The Forerunner 55 has no strength profile, so a gym visit may be recorded as cardio or other.
    [GeneratedRegex("train|strength|fitness|cardio|gym|hiit|generic|unknown|other|elliptical|stair|row|indoor", RegexOptions.IgnoreCase)]
    private static partial Regex GymSport();
}

/// <summary>
/// A pasted Hevy API key, kept beside the archive in a file only you can read. It must not be in the archive, because the
/// archive is copied to cloud storage; versions up to 0.3.0 kept it there, so it is moved out when found.
/// </summary>
public sealed class HevyKeyStore(string folder, string archiveRoot)
{
    private string KeyFile => Path.Combine(folder, "hevy-key.json");
    private sealed record Saved(string? ApiKey);

    /// <summary>The key from the environment variable named in settings, else the saved one, else null.</summary>
    public async Task<string?> LoadAsync(string? keyRef) =>
        keyRef is { Length: > 0 } && await AiClient.ReadVariableAsync(keyRef) is { } fromVariable ? fromVariable : LoadSaved();

    public string? LoadSaved()
    {
        MoveOutOfArchive();
        return Read(KeyFile);
    }

    public void Save(string key)
    {
        Directory.CreateDirectory(folder);
        var temp = $"{KeyFile}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(temp, options)) JsonSerializer.Serialize(stream, new Saved(key));
        File.Move(temp, KeyFile, overwrite: true);
    }

    public void Forget() { MoveOutOfArchive(); File.Delete(KeyFile); }

    public void MoveOutOfArchive()
    {
        var old = Path.Combine(archiveRoot, ArchiveBackup.OldHevyKeyFile);
        if (!File.Exists(old)) return;
        if (!File.Exists(KeyFile))
        {
            // An unreadable file is left for its owner to look at. Backups skip it either way.
            if (Read(old) is not { } key) return;
            Save(key);
        }
        File.Delete(old);
    }

    private static string? Read(string file)
    {
        try { return File.Exists(file) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) is { ApiKey.Length: > 0 } s ? s.ApiKey : null; }
        catch (JsonException) { return null; }
    }
}
