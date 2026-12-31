using HealthMonitor.Core;

/// <summary>Finding the archive in Google Drive for Mac, using a made-up home folder.</summary>
static class DriveChecks
{
    public static int Run()
    {
        var failures = 0;
        void Check(string what, bool ok) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) failures++; }

        var home = Path.Combine(Path.GetTempPath(), $"hm-drive-{Guid.NewGuid():N}");
        try
        {
            var cloud = Path.Combine(home, "Library", "CloudStorage");
            string Drive(string account) => Path.Combine(cloud, $"GoogleDrive-{account}", "My Drive");
            Directory.CreateDirectory(Path.Combine(cloud, "Dropbox", "My Drive"));
            Check("another cloud service is not taken for Google Drive", GoogleDrive.FindMounts(home).All(m => !m.StartsWith(home)));

            Directory.CreateDirectory(Drive("a@example.com"));
            Directory.CreateDirectory(Path.Combine(Drive("b@example.com"), "GarminData"));
            Check("every signed-in account is found", GoogleDrive.FindMounts(home).Where(m => m.StartsWith(home)).SequenceEqual([Drive("a@example.com"), Drive("b@example.com")]));

            var archive = Path.Combine(Drive("b@example.com"), "GarminData");
            Check("the account that holds the archive is chosen", GoogleDrive.FindArchive(home) == archive);
            Check("the folder in the earlier version's settings wins", MainAppArchive.FindRoot(cloud, home) == cloud);
            Check("a settings folder that is missing falls back to Drive", MainAppArchive.FindRoot(Path.Combine(home, "gone"), home) == archive);
            Check("no settings falls back to Drive", MainAppArchive.FindRoot(null, home) == archive);
        }
        finally { if (Directory.Exists(home)) Directory.Delete(home, recursive: true); }
        Console.WriteLine(failures == 0 ? "All Google Drive checks passed." : $"{failures} Google Drive checks failed.");
        return failures == 0 ? 0 : 1;
    }
}
