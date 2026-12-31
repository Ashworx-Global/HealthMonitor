using System.Security.Cryptography;
using System.Text.Json;

namespace HealthMonitor.Core;

/// <summary>
/// Copies the archive into a folder that Google Drive for desktop (or any sync tool) uploads. Each copy is checked against
/// the original before it takes its final name. Nothing is ever deleted from the backup, so a mistake here cannot reach it.
/// </summary>
public static class ArchiveBackup
{
    public sealed record Result(int Copied, int Unchanged, List<string> Problems, string Destination);

    /// <summary>Not "GarminData": that is the retired Electron app's archive, whose day files have another format and must not be overwritten.</summary>
    public const string FolderName = "HealthMonitor Backup";
    /// <summary>Holds an API key in archives from version 0.3.0 and earlier.</summary>
    internal const string OldHevyKeyFile = "hevy-config.json";

    private sealed record Seen(long Size, long Modified);

    /// <summary>Each computer gets its own folder, so two of them cannot overwrite each other's days.</summary>
    public static string DestinationIn(string folder, string? computer = null) =>
        Path.Combine(folder, FolderName, string.Concat((computer ?? Environment.MachineName).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-')).Trim('.') is { Length: > 0 } name ? name : "computer");

    /// <param name="stateFile">Remembers which files were copied and checked, so a file on a streaming drive is not downloaded again just to compare it.</param>
    public static async Task<Result> RunAsync(string archiveRoot, string backupFolder, string stateFile, IProgress<string>? progress = null, string? computer = null)
    {
        if (!Directory.Exists(archiveRoot)) throw new DirectoryNotFoundException($"The archive folder was not found: {archiveRoot}");
        // Creating a missing drive folder would quietly make a local folder that never reaches the cloud.
        if (!Directory.Exists(backupFolder)) throw new DirectoryNotFoundException($"The backup folder is not available: {backupFolder}. Is Google Drive running and signed in?");
        var destination = DestinationIn(backupFolder, computer);
        if (Within(destination, archiveRoot) || Within(archiveRoot, destination)) throw new InvalidOperationException("The backup folder and the archive must not be inside each other");

        var known = LoadState(stateFile, destination);
        var files = Directory.EnumerateFiles(archiveRoot, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".tmp", StringComparison.Ordinal) && Path.GetRelativePath(archiveRoot, f) != OldHevyKeyFile).ToList();
        int copied = 0, unchanged = 0;
        var problems = new List<string>();
        for (var i = 0; i < files.Count; i++)
        {
            var name = Path.GetRelativePath(archiveRoot, files[i]);
            try
            {
                var info = new FileInfo(files[i]);
                var now = new Seen(info.Length, info.LastWriteTimeUtc.Ticks);
                var target = Path.Combine(destination, name);
                if (File.Exists(target) && new FileInfo(target).Length == now.Size && (known.GetValueOrDefault(name) == now || await HashAsync(target) == await HashAsync(files[i]))) unchanged++;
                else
                {
                    progress?.Report($"Backing up file {i + 1} of {files.Count}");
                    await CopyAsync(files[i], target);
                    copied++;
                }
                known[name] = now;
            }
            catch (FileNotFoundException) { /* replaced while the list was being worked through; the next backup takes it */ }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problems.Add($"{name}: {ex.Message}"); }
        }
        SaveState(stateFile, destination, known);
        return new Result(copied, unchanged, problems, destination);
    }

    private static async Task CopyAsync(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        var temp = $"{to}.{Guid.NewGuid():N}.tmp";
        try
        {
            // Read once, so a file that is saved again meanwhile cannot make the check fail or mix two versions.
            var bytes = await File.ReadAllBytesAsync(from);
            await File.WriteAllBytesAsync(temp, bytes);
            if (await HashAsync(temp) != Convert.ToHexString(SHA256.HashData(bytes))) throw new IOException("the copy did not match the original");
            File.Move(temp, to, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static async Task<string> HashAsync(string file)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    private static bool Within(string inner, string outer)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(outer), Path.GetFullPath(inner));
        return relative == "." || !Path.IsPathRooted(relative) && relative.Split(Path.DirectorySeparatorChar)[0] != "..";
    }

    private sealed record State(string Destination, Dictionary<string, Seen> Files);

    private static Dictionary<string, Seen> LoadState(string file, string destination)
    {
        try { return File.Exists(file) && JsonSerializer.Deserialize<State>(File.ReadAllText(file)) is { } s && s.Destination == destination ? s.Files : []; }
        catch (Exception ex) when (ex is IOException or JsonException) { return []; } // only costs a slower comparison
    }

    private static void SaveState(string file, string destination, Dictionary<string, Seen> known)
    {
        var temp = $"{file}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new State(destination, known)));
        File.Move(temp, file, overwrite: true);
    }
}
