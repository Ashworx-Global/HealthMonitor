using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HealthMonitor.Core;

/// <summary>
/// Local-first archive: one JSON file per day at &lt;archiveRoot&gt;/yyyy/MM/dd/data/day.json,
/// the layout the first version of this app used.
/// </summary>
public sealed class ArchiveStore(string archiveRoot)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ArchiveRoot { get; } = archiveRoot;

    private string DayFolder(DateOnly day) =>
        Path.Combine(ArchiveRoot, day.Year.ToString("D4"), day.Month.ToString("D2"), day.Day.ToString("D2"));

    private string DayFilePath(DateOnly day) => Path.Combine(DayFolder(day), "data", "day.json");

    public async Task<DayData> LoadOrCreateAsync(DateOnly day, CancellationToken ct = default)
    {
        var path = DayFilePath(day);
        if (!File.Exists(path))
            return new DayData { Day = day.ToString("yyyy-MM-dd") };

        await using var stream = File.OpenRead(path);
        var data = await JsonSerializer.DeserializeAsync<DayData>(stream, JsonOptions, ct);
        return data is null ? new DayData { Day = day.ToString("yyyy-MM-dd") } : SampleFitGenerator.DropIfReal(data);
    }

    public async Task SaveAsync(DateOnly day, DayData data, CancellationToken ct = default)
    {
        var dataFolder = Path.Combine(DayFolder(day), "data");
        Directory.CreateDirectory(dataFolder);
        var path = DayFilePath(day);
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        await using (var stream = File.Create(tempPath))
            await JsonSerializer.SerializeAsync(stream, data, JsonOptions, ct);
        File.Move(tempPath, path, overwrite: true);
        // Some drives keep times to two seconds only, so a quick second change of the same length would look like none.
        _read.TryRemove(day, out _); Interlocked.Increment(ref _saves);
    }

    /// <summary>Every day folder under the archive root that has a day.json, newest first.</summary>
    public IEnumerable<DateOnly> ListDays()
    {
        if (!Directory.Exists(ArchiveRoot)) yield break;
        var days = new List<DateOnly>();
        foreach (var yearDir in Directory.EnumerateDirectories(ArchiveRoot))
        {
            if (!int.TryParse(Path.GetFileName(yearDir), out var year)) continue;
            foreach (var monthDir in Directory.EnumerateDirectories(yearDir))
            {
                if (!int.TryParse(Path.GetFileName(monthDir), out var month)) continue;
                foreach (var dayDir in Directory.EnumerateDirectories(monthDir))
                {
                    if (!int.TryParse(Path.GetFileName(dayDir), out var dayNum)) continue;
                    if (!File.Exists(Path.Combine(dayDir, "data", "day.json"))) continue;
                    if (month is < 1 or > 12 || dayNum is < 1 or > 31) continue;
                    days.Add(new DateOnly(year, month, dayNum));
                }
            }
        }
        days.Sort((a, b) => b.CompareTo(a));
        foreach (var d in days) yield return d;
    }

    private readonly ConcurrentDictionary<DateOnly, (string Stamp, DayData Data)> _read = new();

    /// <summary>
    /// Every day, oldest first, for the views over the whole archive. Runs off the calling thread and reads only the files that changed
    /// since the last time, so the days are shared: look at them, do not change them. To change a day use <see cref="UpdateDayAsync"/>.
    /// </summary>
    public Task<List<DayData>> LoadAllDaysAsync(CancellationToken ct = default) => Task.Run(async () =>
    {
        var all = new List<DayData>();
        foreach (var day in ListDays().Reverse())
        {
            var stamp = StampOf(DayFilePath(day));
            if (!_read.TryGetValue(day, out var kept) || kept.Stamp != stamp) _read[day] = kept = (stamp, await LoadOrCreateAsync(day, ct));
            all.Add(kept.Data);
        }
        return all;
    }, ct);

    private int _saves;

    private static string StampOf(string file) => new FileInfo(file) is { Exists: true } f ? $"{f.LastWriteTimeUtc.Ticks}:{f.Length}" : "-";

    /// <summary>Changes when a day's readings, food or summary do, whoever changed them.</summary>
    public string DayStamp(DateOnly day) => $"{StampOf(DayFilePath(day))} {StampOf(SummaryFile(day))}";

    /// <summary>Changes when anything the app shows does: a day, a journal, a summary or the goals. Looks at dates and sizes, and opens nothing.</summary>
    public Task<string> StampAsync() => Task.Run(() =>
    {
        var hash = new HashCode(); var files = 0;
        void Add(string file) { files++; hash.Add(file, StringComparer.Ordinal); hash.Add(StampOf(file), StringComparer.Ordinal); }
        foreach (var day in ListDays().Union(ListJournalDays()).Order()) { Add(DayFilePath(day)); Add(JournalFile(day)); Add(SummaryFile(day)); }
        if (Directory.Exists(ArchiveRoot)) foreach (var file in Directory.EnumerateFiles(ArchiveRoot, "*.json").Order(StringComparer.Ordinal)) Add(file);
        return $"{files}:{hash.ToHashCode()}:{Volatile.Read(ref _saves)}";
    });

    /// <summary>Merges a decoded activity/metric batch into the day it belongs to and saves it.</summary>
    public async Task<DayData> MergeAsync(DateOnly day, IEnumerable<Activity> activities, IEnumerable<HealthMetric> health, SourceRef source, IEnumerable<Observation>? observations = null, CancellationToken ct = default)
    {
        using var _ = await LockAsync(ct);
        var data = await LoadOrCreateAsync(day, ct);
        var existingIds = data.Activities.Select(a => a.Id).ToHashSet();
        data.Activities.AddRange(activities.Where(a => !existingIds.Contains(a.Id)));
        // The watch keeps adding to the same monitoring file, so a newer copy repeats readings that are already here.
        var readings = data.Health.Select(h => (h.Kind, h.Timestamp, h.Value)).ToHashSet();
        data.Health.AddRange(health.Where(h => readings.Add((h.Kind, h.Timestamp, h.Value))));
        var events = data.Observations.Select(o => (o.Kind, o.Timestamp)).ToHashSet();
        data.Observations.AddRange((observations ?? []).Where(o => events.Add((o.Kind, o.Timestamp))));
        if (data.Sources.All(s => s.Sha256 != source.Sha256)) data.Sources.Add(source);
        SampleFitGenerator.DropIfReal(data);
        await SaveAsync(day, data, ct);
        return data;
    }

    public async Task<DayData> AddCompanionEntryAsync(DateOnly day, CompanionEntry entry, CancellationToken ct = default)
    {
        using var _ = await LockAsync(ct);
        var data = await LoadOrCreateAsync(day, ct);
        if (data.CompanionEntries.All(e => e.Id != entry.Id)) data.CompanionEntries.Add(entry);
        await SaveAsync(day, data, ct);
        return data;
    }

    /// <summary>Adds or replaces a night's sleep by id. Returns "created", "updated" or "unchanged".</summary>
    public async Task<string> UpsertSleepAsync(DateOnly day, SleepSession session, CancellationToken ct = default)
    {
        using var _ = await LockAsync(ct);
        var data = await LoadOrCreateAsync(day, ct);
        var existing = data.Sleep.FindIndex(s => s.Id == session.Id);
        if (existing >= 0 && System.Text.Json.JsonSerializer.Serialize(data.Sleep[existing]) == System.Text.Json.JsonSerializer.Serialize(session)) return "unchanged";
        if (existing >= 0) data.Sleep[existing] = session; else data.Sleep.Add(session);
        await SaveAsync(day, data, ct);
        return existing >= 0 ? "updated" : "created";
    }

    /// <summary>Adds a workout logged on the phone as an activity with its sets, or replaces it when it was corrected on the phone. Returns "created", "updated" or "unchanged".</summary>
    public async Task<string> AddPhoneWorkoutAsync(DateOnly day, Activity activity, CancellationToken ct = default)
    {
        using var _ = await LockAsync(ct);
        var data = await LoadOrCreateAsync(day, ct);
        var existing = data.Activities.FindIndex(a => a.Id == activity.Id);
        if (existing >= 0 && (!FromPhone(data.Activities[existing]) || JsonSerializer.Serialize(data.Activities[existing]) == JsonSerializer.Serialize(activity))) return "unchanged";
        if (existing >= 0) data.Activities[existing] = activity; else data.Activities.Add(activity);
        await SaveAsync(day, data, ct);
        return existing >= 0 ? "updated" : "created";
    }

    /// <summary>Like <see cref="AddCompanionEntryAsync"/> but says whether anything was added.</summary>
    public async Task<string> AddCompanionEntryIfNewAsync(DateOnly day, CompanionEntry entry, CancellationToken ct = default)
    {
        using var _ = await LockAsync(ct);
        var data = await LoadOrCreateAsync(day, ct);
        if (data.CompanionEntries.Any(e => e.Id == entry.Id)) return "unchanged";
        data.CompanionEntries.Add(entry);
        await SaveAsync(day, data, ct);
        return "created";
    }

    private static bool FromPhone(Activity activity) => activity.Source is "phone" or "companion";

    /// <summary>
    /// Removes a workout or food entry the phone deleted. Only what came from a phone can be removed this way. Looks a day either
    /// side too, in case the time zone setting changed since it arrived. Returns the day it was on, or null if it is not here.
    /// </summary>
    public async Task<DateOnly?> RemovePhoneItemAsync(DateOnly day, string id, bool workout, CancellationToken ct = default)
    {
        foreach (var candidate in new[] { day, day.AddDays(-1), day.AddDays(1) })
            if (await UpdateDayAsync(candidate, data => (workout
                    ? data.Activities.RemoveAll(a => a.Id == id && FromPhone(a))
                    : data.CompanionEntries.RemoveAll(e => e.Id == id && e.Kind == "nutrition")) > 0, ct)) return candidate;
        return null;
    }

    private readonly SemaphoreSlim _writing = new(1, 1);

    /// <summary>One load-change-save at a time, so a phone sync during a watch import cannot overwrite its changes.</summary>
    private async Task<IDisposable> LockAsync(CancellationToken ct)
    {
        await _writing.WaitAsync(ct);
        return new Release(_writing);
    }

    private sealed class Release(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    /// <summary>Original files already kept in the archive: SHA-256 and size.</summary>
    public Dictionary<string, long> BackedUpFiles()
    {
        var files = new Dictionary<string, long>();
        foreach (var folder in ListRawFolders())
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
                if (file.Name.Length > 65 && file.Name[64] == '-' && file.Extension != ".tmp") files[file.Name[..64]] = file.Length;
        return files;
    }

    private IEnumerable<string> ListRawFolders()
    {
        if (!Directory.Exists(ArchiveRoot)) return [];
        // Not ListDays: a day can hold only backed-up files, with nothing in them to show.
        return Directory.EnumerateDirectories(ArchiveRoot, "raw", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3 });
    }

    /// <summary>Keep an original file, byte for byte, as raw/&lt;SHA-256&gt;-&lt;name&gt; under its day, or under unreadable/ without one.</summary>
    public async Task BackUpAsync(DateOnly? day, string hash, string name, byte[] bytes, CancellationToken ct = default)
    {
        var folder = Path.Combine(day is { } d ? DayFolder(d) : Path.Combine(ArchiveRoot, "unreadable"), "raw");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{hash}-{name}");
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(temp, bytes, ct);
        if (Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(temp, ct))) != hash)
        {
            File.Delete(temp);
            throw new IOException("the backup copy did not match the original");
        }
        File.Move(temp, path, overwrite: true);
    }

    private string SummaryFile(DateOnly day) => Path.Combine(DayFolder(day), "summary.md");

    public async Task<string?> LoadSummaryAsync(DateOnly day, CancellationToken ct = default)
    {
        if (!File.Exists(SummaryFile(day))) return null;
        var summary = await File.ReadAllTextAsync(SummaryFile(day), ct);
        if (!SampleFitGenerator.IsMentionedIn(summary)) return summary;
        var data = await LoadOrCreateAsync(day, ct);
        // Written while the made-up run was still here: its totals and commentary describe that run too, so redo the facts.
        return SampleFitGenerator.HasRealData(data) ? DaySummary.Update(summary, DaySummary.BuildFacts(data, await HistoryBeforeAsync(day, ct)), "") : summary;
    }

    public async Task SaveSummaryAsync(DateOnly day, string summary, CancellationToken ct = default)
    {
        Directory.CreateDirectory(DayFolder(day));
        var temp = $"{SummaryFile(day)}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(temp, summary, ct);
        File.Move(temp, SummaryFile(day), overwrite: true);
    }

    /// <summary>The seven archived days before this one, oldest first.</summary>
    public async Task<List<DayData>> HistoryBeforeAsync(DateOnly day, CancellationToken ct = default)
    {
        var history = new List<DayData>();
        foreach (var earlier in ListDays().Where(d => d < day).Take(7).Reverse()) history.Add(await LoadOrCreateAsync(earlier, ct));
        return history;
    }

    private static readonly HashSet<string> MedicalTextExtensions = [".txt", ".md"];
    private string MedicalRoot => Path.Combine(ArchiveRoot, "medical");
    private string MedicalReportDir(string id) => Path.Combine(MedicalRoot, id);
    private string MedicalReportFile(string id) => Path.Combine(MedicalReportDir(id), "report.json");

    /// <summary>
    /// Copies an uploaded medical report into the archive (backed up the same way everything else
    /// is) and extracts whatever text it has. PDFs are parsed with iText7's text layer extractor
    /// (see MedicalExtractor.ExtractPdfText). There is no OCR, so a scanned or photographed PDF
    /// comes back as "no extractable text".
    /// </summary>
    public async Task<MedicalReport> ImportMedicalReportAsync(string sourcePath, CancellationToken ct = default)
    {
        var bytes = await File.ReadAllBytesAsync(sourcePath, ct);
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        var id = Guid.NewGuid().ToString();
        var dir = MedicalReportDir(id);
        Directory.CreateDirectory(dir);
        File.Copy(sourcePath, Path.Combine(dir, $"source{ext}"));

        string? extractedText = null;
        var parse = MedicalParseStatus.Ok;
        string? error = null;
        try
        {
            if (MedicalTextExtensions.Contains(ext)) extractedText = (await File.ReadAllTextAsync(sourcePath, ct)).Trim();
            else if (ext == ".pdf") extractedText = await Task.Run(() => MedicalExtractor.ExtractPdfText(sourcePath), ct);
            else extractedText = null;
            if (string.IsNullOrEmpty(extractedText)) { extractedText = null; parse = MedicalParseStatus.NoText; }
        }
        catch (Exception ex) { parse = MedicalParseStatus.Error; error = ex.Message; }

        var report = new MedicalReport
        {
            Id = id,
            OriginalName = Path.GetFileName(sourcePath),
            Sha256 = hash,
            UploadedAt = DateTimeOffset.UtcNow,
            ReportDate = extractedText is not null ? MedicalExtractor.FindReportDate(extractedText) : null,
            ExtractedText = extractedText,
            DataPoints = extractedText is not null ? MedicalExtractor.ExtractDataPoints(extractedText) : [],
            Parse = parse,
            Error = error,
        };
        var tempPath = $"{MedicalReportFile(id)}.{Guid.NewGuid():N}.tmp";
        await using (var stream = File.Create(tempPath))
            await JsonSerializer.SerializeAsync(stream, report, JsonOptions, ct);
        File.Move(tempPath, MedicalReportFile(id), overwrite: true);
        return report;
    }

    public async Task<List<MedicalReport>> ListMedicalReportsAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(MedicalRoot)) return [];
        var reports = new List<MedicalReport>();
        foreach (var dir in Directory.EnumerateDirectories(MedicalRoot))
        {
            var path = Path.Combine(dir, "report.json");
            if (!File.Exists(path)) continue;
            await using var stream = File.OpenRead(path);
            var report = await JsonSerializer.DeserializeAsync<MedicalReport>(stream, JsonOptions, ct);
            if (report is not null) reports.Add(report);
        }
        reports.Sort((a, b) => b.UploadedAt.CompareTo(a.UploadedAt));
        return reports;
    }

    public Task RemoveMedicalReportAsync(string id, CancellationToken ct = default)
    {
        var dir = MedicalReportDir(id);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        return Task.CompletedTask;
    }

    // ---- Journal: the text is a plain markdown file beside the day's data, so it can be opened or copied without this app. ----

    private string JournalFile(DateOnly day) => Path.Combine(DayFolder(day), "journal.md");
    private string JournalMetaFile(DateOnly day) => Path.Combine(DayFolder(day), "data", "journal.json");

    public async Task<(string Markdown, JournalMeta Meta)> LoadJournalAsync(DateOnly day, CancellationToken ct = default)
    {
        var text = File.Exists(JournalFile(day)) ? await File.ReadAllTextAsync(JournalFile(day), ct) : "";
        JournalMeta? meta = null;
        if (File.Exists(JournalMetaFile(day)))
        {
            try { await using var stream = File.OpenRead(JournalMetaFile(day)); meta = await JsonSerializer.DeserializeAsync<JournalMeta>(stream, JsonOptions, ct); }
            catch (JsonException) { /* a damaged notes file must not stop the journal opening; the text itself is in journal.md */ }
        }
        meta ??= new JournalMeta();
        meta.Words = MarkdownLite.WordCount(text);
        return (text, meta);
    }

    /// <summary>Saves the day's text and details. A day with no text and no ratings has its journal files removed.</summary>
    public async Task SaveJournalAsync(DateOnly day, string markdown, JournalMeta meta, CancellationToken ct = default)
    {
        meta.Words = MarkdownLite.WordCount(markdown);
        meta.UpdatedAt = DateTimeOffset.Now;
        if (string.IsNullOrWhiteSpace(markdown) && meta.FeelingBefore is null && meta.FeelingAfter is null)
        {
            if (File.Exists(JournalFile(day))) File.Delete(JournalFile(day));
            if (File.Exists(JournalMetaFile(day))) File.Delete(JournalMetaFile(day));
            return;
        }
        Directory.CreateDirectory(Path.Combine(DayFolder(day), "data"));
        var temp = $"{JournalFile(day)}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(temp, markdown, ct);
        File.Move(temp, JournalFile(day), overwrite: true);
        var metaTemp = $"{JournalMetaFile(day)}.{Guid.NewGuid():N}.tmp";
        await using (var stream = File.Create(metaTemp)) await JsonSerializer.SerializeAsync(stream, meta, JsonOptions, ct);
        File.Move(metaTemp, JournalMetaFile(day), overwrite: true);
    }

    /// <summary>Every day that has a journal file, newest first. Journal days do not need to have imported data.</summary>
    public List<DateOnly> ListJournalDays()
    {
        var found = new List<DateOnly>();
        if (!Directory.Exists(ArchiveRoot)) return found;
        foreach (var file in Directory.EnumerateFiles(ArchiveRoot, "journal.md", SearchOption.AllDirectories))
        {
            var parts = Path.GetDirectoryName(file)!.Split(Path.DirectorySeparatorChar);
            if (parts.Length >= 3 && int.TryParse(parts[^3], out var y) && int.TryParse(parts[^2], out var m) && int.TryParse(parts[^1], out var d)
                && y is > 1900 and < 3000 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m))
                found.Add(new DateOnly(y, m, d));
        }
        return found.OrderByDescending(d => d).ToList();
    }

    /// <summary>The details of every written journal, keyed by day (yyyy-MM-dd), for the timeline and statistics.</summary>
    public async Task<Dictionary<string, JournalMeta>> LoadAllJournalMetaAsync(CancellationToken ct = default)
    {
        var all = new Dictionary<string, JournalMeta>();
        foreach (var day in ListJournalDays())
            all[day.ToString("yyyy-MM-dd")] = (await LoadJournalAsync(day, ct)).Meta;
        return all;
    }

    private string JournalSettingsFile => Path.Combine(ArchiveRoot, "journal-settings.json");

    /// <summary>The folder journal notes are exported to, or null if none has been chosen yet.</summary>
    public async Task<string?> LoadJournalExportFolderAsync(CancellationToken ct = default)
    {
        if (!File.Exists(JournalSettingsFile)) return null;
        try { return JsonSerializer.Deserialize<JournalSettings>(await File.ReadAllTextAsync(JournalSettingsFile, ct), JsonOptions)?.ExportFolder; }
        catch (JsonException) { return null; }
    }

    public async Task SaveJournalExportFolderAsync(string folder, CancellationToken ct = default)
    {
        Directory.CreateDirectory(ArchiveRoot);
        await File.WriteAllTextAsync(JournalSettingsFile, JsonSerializer.Serialize(new JournalSettings { ExportFolder = folder }, JsonOptions), ct);
    }

    private sealed class JournalSettings { public string? ExportFolder { get; init; } }

    private string GoalsFile => Path.Combine(ArchiveRoot, "goals.json");

    /// <summary>Your daily goals, or the defaults for any that were never saved.</summary>
    public async Task<Goals> LoadGoalsAsync(CancellationToken ct = default)
    {
        if (!File.Exists(GoalsFile)) return Goals.Default;
        try
        {
            var g = JsonSerializer.Deserialize<Goals>(await File.ReadAllTextAsync(GoalsFile, ct), JsonOptions) ?? Goals.Default;
            // goals.json used to hold only the steps goal; a missing or nonsense value falls back to the default.
            return new Goals { StepsGoal = g.StepsGoal > 0 ? g.StepsGoal : DayScorecard.DefaultStepsGoal, ActiveMinutes = Math.Max(0, g.ActiveMinutes), WaterMl = Math.Max(0, g.WaterMl), SleepHours = Math.Max(0, g.SleepHours), CaloriesBudget = Math.Max(0, g.CaloriesBudget) };
        }
        catch (JsonException) { return Goals.Default; }
    }

    public async Task SaveGoalsAsync(Goals goals, CancellationToken ct = default)
    {
        Directory.CreateDirectory(ArchiveRoot);
        var temp = GoalsFile + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(goals, JsonOptions), ct);
        File.Move(temp, GoalsFile, overwrite: true);
    }

    /// <summary>The daily step goal you chose, or the default when none was saved.</summary>
    public async Task<int> LoadStepsGoalAsync(CancellationToken ct = default) => (await LoadGoalsAsync(ct)).StepsGoal;

    public async Task SaveStepsGoalAsync(int goal, CancellationToken ct = default)
    {
        var g = await LoadGoalsAsync(ct);
        await SaveGoalsAsync(new Goals { StepsGoal = goal, ActiveMinutes = g.ActiveMinutes, WaterMl = g.WaterMl, SleepHours = g.SleepHours, CaloriesBudget = g.CaloriesBudget }, ct);
    }

    private string PersonalDictionaryFile => Path.Combine(ArchiveRoot, "journal-dictionary.txt");

    /// <summary>Words you told the spelling helper to accept (names, places, terms of your own), one per line.</summary>
    public async Task<List<string>> LoadPersonalWordsAsync(CancellationToken ct = default)
    {
        if (!File.Exists(PersonalDictionaryFile)) return [];
        try { return (await File.ReadAllLinesAsync(PersonalDictionaryFile, ct)).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (IOException) { return []; }
    }

    public async Task AddPersonalWordAsync(string word, CancellationToken ct = default)
    {
        word = word.Trim();
        if (word.Length == 0) return;
        var words = await LoadPersonalWordsAsync(ct);
        if (words.Contains(word, StringComparer.OrdinalIgnoreCase)) return;
        words.Add(word);
        Directory.CreateDirectory(ArchiveRoot);
        var temp = PersonalDictionaryFile + ".tmp";
        await File.WriteAllLinesAsync(temp, words.OrderBy(w => w, StringComparer.OrdinalIgnoreCase), ct);
        File.Move(temp, PersonalDictionaryFile, overwrite: true);
    }

    /// <summary>Changes one day under the same lock as imports and phone syncs. Saves only when <paramref name="change"/> says it changed something.</summary>
    public async Task<bool> UpdateDayAsync(DateOnly day, Func<DayData, bool> change, CancellationToken ct = default)
    {
        using var _ = await LockAsync(ct);
        var data = await LoadOrCreateAsync(day, ct);
        if (!change(data)) return false;
        await SaveAsync(day, data, ct);
        return true;
    }

    /// <summary>Rewrites the facts in a day's summary.md, keeping your own notes. Null commentary keeps the AI commentary already there.</summary>
    public async Task RefreshSummaryAsync(DateOnly day, string? commentary = null, CancellationToken ct = default) =>
        await SaveSummaryAsync(day, DaySummary.Update(await LoadSummaryAsync(day, ct), DaySummary.BuildFacts(await LoadOrCreateAsync(day, ct), await HistoryBeforeAsync(day, ct)), commentary), ct);

    /// <summary>Every backed-up watch file, for rebuilding days from the originals.</summary>
    public List<string> ArchivedFitFiles() => ListRawFolders().SelectMany(Directory.EnumerateFiles)
        .Where(f => f.EndsWith(".fit", StringComparison.OrdinalIgnoreCase)).DistinctBy(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToList();
}
