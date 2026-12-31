namespace HealthMonitor.Core;

/// <summary>Finds the folder Google Drive for desktop keeps in step with the cloud. Only looks; never writes.</summary>
public static class GoogleDrive
{
    /// <summary>The "My Drive" folders that exist on this computer. More than one when several Google accounts are signed in.</summary>
    public static List<string> FindMounts(string? home = null)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<string>();
        if (OperatingSystem.IsWindows()) candidates.AddRange([@"G:\My Drive", @"G:\Google Drive"]);
        // Drive for Mac: ~/Library/CloudStorage/GoogleDrive-<account>/My Drive. Older versions used /Volumes.
        var cloud = Path.Combine(home, "Library", "CloudStorage");
        if (Directory.Exists(cloud))
            candidates.AddRange(Directory.EnumerateDirectories(cloud, "GoogleDrive-*").Order(StringComparer.Ordinal).Select(d => Path.Combine(d, "My Drive")));
        if (OperatingSystem.IsMacOS()) candidates.AddRange(["/Volumes/GoogleDrive/My Drive", "/Volumes/My Drive", "/Volumes/Google Drive"]);
        candidates.AddRange([Path.Combine(home, "My Drive"), Path.Combine(home, "Google Drive"), Path.Combine(home, "GoogleDrive")]);
        return candidates.Where(Directory.Exists).ToList();
    }

    /// <summary>The first GarminData archive in a Drive folder, or null.</summary>
    public static string? FindArchive(string? home = null) =>
        FindMounts(home).Select(m => Path.Combine(m, "GarminData")).FirstOrDefault(Directory.Exists);
}
