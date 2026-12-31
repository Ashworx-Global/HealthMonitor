namespace HealthMonitor.Core;

/// <summary>Decodes the watch files already kept in the archive again, so days gain whatever this version can read and an older one could not.</summary>
public static class ArchiveRebuild
{
    public sealed record Result(int Files, List<DateOnly> Updated, List<string> Problems);

    public static async Task<Result> RunAsync(ArchiveStore archive, TimeZoneInfo zone, IProgress<string>? progress = null)
    {
        DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var files = archive.ArchivedFitFiles();
        var updated = new SortedSet<DateOnly>();
        var problems = new List<string>();
        for (var i = 0; i < files.Count; i++)
        {
            progress?.Report($"Reading archived file {i + 1} of {files.Count}");
            var name = Path.GetFileName(files[i]);
            // Archived as "<SHA-256>-<original name>".
            if (name.Length > 65 && name[64] == '-') name = name[65..];
            try
            {
                var decoded = FitImporter.Decode(await File.ReadAllBytesAsync(files[i]), name, "import");
                foreach (var day in decoded.Activities.Select(a => DayOf(a.StartedAt)).Concat(decoded.Health.Select(h => DayOf(h.Timestamp))).Concat(decoded.Observations.Select(o => DayOf(o.Timestamp))).Distinct().ToList())
                {
                    var before = await archive.LoadOrCreateAsync(day);
                    // If the time zone was changed since the import, a reading near midnight may already be on the day before or after.
                    var beside = new[] { await archive.LoadOrCreateAsync(day.AddDays(-1)), await archive.LoadOrCreateAsync(day.AddDays(1)) };
                    var elsewhere = beside.SelectMany(d => d.Activities).Select(a => a.Id).ToHashSet();
                    var readings = beside.SelectMany(d => d.Health).Select(h => (h.Kind, h.Timestamp, h.Value)).ToHashSet();
                    var events = beside.SelectMany(d => d.Observations).Select(o => (o.Kind, o.Timestamp)).ToHashSet();
                    var data = await archive.MergeAsync(day,
                        decoded.Activities.Where(a => DayOf(a.StartedAt) == day && !elsewhere.Contains(a.Id)),
                        decoded.Health.Where(h => DayOf(h.Timestamp) == day && !readings.Contains((h.Kind, h.Timestamp, h.Value))),
                        before.Sources.FirstOrDefault(s => s.Sha256 == decoded.Source.Sha256) ?? decoded.Source,
                        decoded.Observations.Where(o => DayOf(o.Timestamp) == day && !events.Contains((o.Kind, o.Timestamp))));
                    var routes = await archive.UpdateDayAsync(day, d => AddMissingRoutes(d, decoded.Activities));
                    if (routes || data.Activities.Count > before.Activities.Count || data.Health.Count > before.Health.Count || data.Observations.Count > before.Observations.Count) updated.Add(day);
                }
            }
            catch (Exception ex) { problems.Add($"{name}: {ex.Message}"); }
        }
        foreach (var day in updated)
        {
            progress?.Report($"Summarising {day:d MMMM yyyy}");
            try { await archive.RefreshSummaryAsync(day); }
            catch (Exception ex) { problems.Add($"Summary for {day:yyyy-MM-dd}: {ex.Message}"); }
        }
        return new Result(files.Count, [.. updated], problems);
    }

    /// <summary>Activities imported before routes were read get theirs. Anything attached since, such as gym sets, is kept.</summary>
    private static bool AddMissingRoutes(DayData day, List<Activity> decoded)
    {
        var changed = false;
        for (var i = 0; i < day.Activities.Count; i++)
        {
            var old = day.Activities[i];
            if (old.Track is { Count: > 0 } || decoded.Find(a => a.Id == old.Id) is not { Track.Count: > 0 } fresh) continue;
            fresh.Workout = old.Workout;
            day.Activities[i] = fresh;
            changed = true;
        }
        return changed;
    }
}
