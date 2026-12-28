using System.Security.Cryptography;
using System.Text.Json;

namespace HealthMonitor.Core;

/// <summary>
/// The Android companion app that ships inside the desktop app's install folder (companion/HealthMonitor-Companion.apk, with a
/// companion.json beside it saying which version it is). Paired phones are offered it when they sync, so the phone app is
/// kept current from the computer instead of through a store.
/// </summary>
public sealed record BundledApk(string Path, string Sha256, long Size, int VersionCode, string VersionName, DateTimeOffset BuiltAt)
{
    public const string FileName = "HealthMonitor-Companion.apk", InfoName = "companion.json";
    private static readonly object Gate = new();
    private static (string Path, DateTime Modified, BundledApk Apk)? _cache;

    /// <summary>The APK bundled in <paramref name="installFolder"/>/companion, or null when this build has none (a developer build).</summary>
    public static BundledApk? Find(string installFolder)
    {
        try
        {
            var folder = System.IO.Path.Combine(installFolder, "companion");
            var apk = System.IO.Path.Combine(folder, FileName);
            var info = System.IO.Path.Combine(folder, InfoName);
            if (!File.Exists(apk) || !File.Exists(info)) return null;
            var modified = File.GetLastWriteTimeUtc(apk);
            lock (Gate)
            {
                // Hashing a 10 MB file on every status check from every phone would be wasteful; it only changes when the file does.
                if (_cache is { } c && c.Path == apk && c.Modified == modified) return c.Apk;
                using var doc = JsonDocument.Parse(File.ReadAllText(info));
                var r = doc.RootElement;
                using var stream = File.OpenRead(apk);
                var found = new BundledApk(apk, Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(), new FileInfo(apk).Length,
                    r.GetProperty("versionCode").GetInt32(), r.GetProperty("versionName").GetString() ?? "", new DateTimeOffset(modified, TimeSpan.Zero));
                _cache = (apk, modified, found);
                return found;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }
}
