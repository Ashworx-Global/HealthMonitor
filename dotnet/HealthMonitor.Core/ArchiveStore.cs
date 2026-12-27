using System.Text.Json;
using System.Text.Json.Serialization;

namespace HealthMonitor.Core;

/// <summary>
/// Local-first archive: one JSON file per day at &lt;archiveRoot&gt;/yyyy/MM/dd/data/day.json,
/// mirroring the layout the original Electron app uses.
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
        return data ?? new DayData { Day = day.ToString("yyyy-MM-dd") };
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

    /// <summary>Merges a decoded activity/metric batch into the day it belongs to and saves it.</summary>
    public async Task<DayData> MergeAsync(DateOnly day, IEnumerable<Activity> activities, IEnumerable<HealthMetric> health, SourceRef source, CancellationToken ct = default)
    {
        var data = await LoadOrCreateAsync(day, ct);
        var existingIds = data.Activities.Select(a => a.Id).ToHashSet();
        data.Activities.AddRange(activities.Where(a => !existingIds.Contains(a.Id)));
        data.Health.AddRange(health);
        if (data.Sources.All(s => s.Sha256 != source.Sha256)) data.Sources.Add(source);
        await SaveAsync(day, data, ct);
        return data;
    }

    public async Task<DayData> AddCompanionEntryAsync(DateOnly day, CompanionEntry entry, CancellationToken ct = default)
    {
        var data = await LoadOrCreateAsync(day, ct);
        if (data.CompanionEntries.All(e => e.Id != entry.Id)) data.CompanionEntries.Add(entry);
        await SaveAsync(day, data, ct);
        return data;
    }

    private static readonly HashSet<string> MedicalTextExtensions = [".txt", ".md"];
    private string MedicalRoot => Path.Combine(ArchiveRoot, "medical");
    private string MedicalReportDir(string id) => Path.Combine(MedicalRoot, id);
    private string MedicalReportFile(string id) => Path.Combine(MedicalReportDir(id), "report.json");

    /// <summary>
    /// Copies an uploaded medical report into the archive (backed up the same way everything else
    /// is) and extracts whatever text it has. PDFs are parsed with iText7's text layer extractor
    /// (see MedicalExtractor.ExtractPdfText) — the .NET equivalent of the real app's pdfjs-dist
    /// usage. Like the real app, a scanned/photographed PDF with no text layer (and no OCR, on
    /// either side) still comes back as "no extractable text".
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

    private string HevyConfigFile => Path.Combine(ArchiveRoot, "hevy-config.json");

    /// <summary>
    /// The saved Hevy API key, if the user has entered one before — just enough persistence for
    /// this one real, working feature (this PoC has no general settings-persistence layer; see
    /// README). Stored as plain JSON next to the rest of the archive, the same as everything else
    /// here: this is a local-first personal archive, not a multi-user or networked store.
    /// </summary>
    public async Task<string?> LoadHevyApiKeyAsync(CancellationToken ct = default)
    {
        if (!File.Exists(HevyConfigFile)) return null;
        await using var stream = File.OpenRead(HevyConfigFile);
        var config = await JsonSerializer.DeserializeAsync<HevyConfig>(stream, JsonOptions, ct);
        return config?.ApiKey;
    }

    public async Task SaveHevyApiKeyAsync(string apiKey, CancellationToken ct = default)
    {
        Directory.CreateDirectory(ArchiveRoot);
        var tempPath = $"{HevyConfigFile}.{Guid.NewGuid():N}.tmp";
        await using (var stream = File.Create(tempPath))
            await JsonSerializer.SerializeAsync(stream, new HevyConfig { ApiKey = apiKey }, JsonOptions, ct);
        File.Move(tempPath, HevyConfigFile, overwrite: true);
    }

    private sealed class HevyConfig
    {
        public string? ApiKey { get; init; }
    }
}
