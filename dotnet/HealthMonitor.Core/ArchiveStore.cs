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
}
