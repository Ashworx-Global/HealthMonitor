using System.Security.Cryptography;

namespace HealthMonitor.Core;

/// <summary>Finds a Garmin watch that shows up as a drive. Equivalent of src/main/device/watch.ts.</summary>
public static class WatchDevice
{
    /// <summary>The first mounted drive that holds a watch's GARMIN folder, or null.</summary>
    public static async Task<string?> FindAsync(IEnumerable<string>? roots = null)
    {
        // Each drive gets its own time limit, so a stale network mount cannot hold up the search.
        var checks = (roots ?? Roots()).Select(async root =>
        {
            var check = Task.Run(() => IsWatch(root));
            return await Task.WhenAny(check, Task.Delay(1500)) == check && await check ? root : null;
        });
        return (await Task.WhenAll(checks)).FirstOrDefault(root => root is not null);
    }

    private static bool IsWatch(string root) =>
        Directory.Exists(Path.Combine(root, "GARMIN", "Activity")) || Directory.Exists(Path.Combine(root, "GARMIN", "Settings"));

    private static List<string> Roots()
    {
        if (OperatingSystem.IsWindows()) return Enumerable.Range('A', 26).Select(c => $"{(char)c}:\\").ToList();
        if (OperatingSystem.IsMacOS()) return Folders("/Volumes");
        // /media and /run/media usually have one folder per user in between.
        string[] perUser = ["/media", "/run/media"];
        return [.. perUser.SelectMany(Folders).SelectMany(d => Folders(d).Prepend(d)), .. Folders("/mnt")];
    }

    private static List<string> Folders(string path)
    {
        try { return Directory.EnumerateDirectories(path).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
}

/// <summary>
/// Imports a watch: backs up each FIT file, converts it into the archive's day.json files, and refreshes
/// each changed day's summary.md. Equivalent of src/main/import/importer.ts. The watch is only ever read.
/// </summary>
public static class WatchImporter
{
    public sealed record Result(int Imported, int Unchanged, List<DateOnly> Days, List<string> Problems, int Commentaries, List<string> AiProblems);

    private static readonly string[] WatchFolders = ["Activity", "Sleep", "Monitor", "Metrics", "SUMMARY", "Totals", "Records", "HSA"];
    /// <summary>A first import can touch hundreds of days. Only the newest ones get AI commentary straight away.</summary>
    private const int MaxCommentaries = 7;

    public static List<string> FindFiles(string watchRoot) => WatchFolders
        .Select(folder => Path.Combine(watchRoot, "GARMIN", folder)).Where(Directory.Exists)
        .SelectMany(Directory.EnumerateFiles).Where(f => f.EndsWith(".fit", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();

    public static async Task<Result> ImportAsync(IReadOnlyList<string> files, ArchiveStore archive, TimeZoneInfo zone, AiSettings? ai, IProgress<string>? progress = null, HttpClient? http = null)
    {
        int imported = 0, unchanged = 0, commentaries = 0;
        var problems = new List<string>();
        var aiProblems = new List<string>();
        var days = new SortedSet<DateOnly>();
        var backedUp = archive.BackedUpFiles();
        for (var i = 0; i < files.Count; i++)
        {
            progress?.Report($"Backing up and converting file {i + 1} of {files.Count}");
            try
            {
                var bytes = await File.ReadAllBytesAsync(files[i]);
                var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                if (backedUp.TryGetValue(hash, out var size) && size == bytes.Length) { unchanged++; continue; }
                foreach (var day in await ImportFileAsync(files[i], bytes, hash, archive, zone)) days.Add(day);
                backedUp[hash] = bytes.Length;
                imported++;
            }
            catch (Exception ex) { problems.Add($"{Path.GetFileName(files[i])}: {ex.Message}"); }
        }

        var commentFrom = days.Reverse().Take(MaxCommentaries).ToHashSet();
        foreach (var day in days.Reverse())
        {
            progress?.Report($"Analysing {day:d MMMM}");
            try
            {
                var data = await archive.LoadOrCreateAsync(day);
                var history = await archive.HistoryBeforeAsync(day);
                string? commentary = null;
                if (ai is not null && aiProblems.Count == 0 && commentFrom.Contains(day))
                {
                    var insight = await DayInsights.RequestAsync(data, history, ai, http);
                    commentary = insight.Text;
                    if (insight.Text is not null) commentaries++; else aiProblems.Add(insight.Problem!);
                }
                await archive.SaveSummaryAsync(day, DaySummary.Update(await archive.LoadSummaryAsync(day), DaySummary.BuildFacts(data, history), commentary));
            }
            catch (Exception ex) { problems.Add($"Summary for {day:yyyy-MM-dd}: {ex.Message}"); }
        }
        return new Result(imported, unchanged, [.. days], problems, commentaries, aiProblems);
    }

    /// <summary>Back up and convert one file. Returns the days it added data to.</summary>
    private static async Task<List<DateOnly>> ImportFileAsync(string path, byte[] bytes, string hash, ArchiveStore archive, TimeZoneInfo zone)
    {
        DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var name = Path.GetFileName(path);
        DecodedFit decoded;
        try { decoded = FitImporter.Decode(bytes, name, Path.GetFileName(Path.GetDirectoryName(path)) ?? "import"); }
        catch
        {
            // Keep a copy even when it cannot be converted: the watch deletes old files, and a later version may read it.
            await archive.BackUpAsync(null, hash, name, bytes);
            throw;
        }

        var changed = decoded.Activities.Select(a => DayOf(a.StartedAt))
            .Concat(decoded.Health.Select(h => DayOf(h.Timestamp))).Concat(decoded.Observations.Select(o => DayOf(o.Timestamp))).Distinct().ToList();
        foreach (var day in changed)
            await archive.MergeAsync(day, decoded.Activities.Where(a => DayOf(a.StartedAt) == day), decoded.Health.Where(h => DayOf(h.Timestamp) == day),
                decoded.Source, decoded.Observations.Where(o => DayOf(o.Timestamp) == day));
        // The backup goes last: its presence marks the file as done, so an interrupted import is simply repeated.
        // Files without dated readings (such as Totals) are kept under the day the watch wrote them.
        foreach (var day in changed.DefaultIfEmpty(DayOf(File.GetLastWriteTimeUtc(path)))) await archive.BackUpAsync(day, hash, name, bytes);
        return changed;
    }
}
