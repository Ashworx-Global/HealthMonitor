using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>The version of this build. One number for the product, from the VERSION file at the repository root.</summary>
public static class AppVersion
{
    private static readonly Regex Pattern = new(@"^v?(\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.Compiled);

    /// <summary>"v0.10.2", "0.10.2+abc123" and "0.10.2-beta" all read as 0.10.2. Anything else is null.</summary>
    public static Version? Parse(string? text)
    {
        if (text is null || Pattern.Match(text.Trim()) is not { Success: true } m) return null;
        return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
    }

    public static Version Current { get; } =
        Parse(Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion) ?? new Version(0, 0, 0);

    public static string Display(Version v) => $"{v.Major}.{v.Minor}.{v.Build}";
}

public sealed record ReleaseAsset(string Name, string Url, long Size);

/// <summary>A published version on GitHub: its notes and the files attached to it.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Notes, string PageUrl, DateTimeOffset? PublishedAt, IReadOnlyList<ReleaseAsset> Assets)
{
    /// <summary>The desktop package for one platform, named HealthMonitor-&lt;version&gt;-&lt;rid&gt;.zip.</summary>
    public ReleaseAsset? PackageFor(string rid) => Assets.FirstOrDefault(a => a.Name.StartsWith("HealthMonitor-", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith($"-{rid}.zip", StringComparison.OrdinalIgnoreCase));
    /// <summary>What a person downloads to install by hand on this platform: the disk image on a Mac, the zip elsewhere.</summary>
    public ReleaseAsset? InstallerFor(string rid)
    {
        if (!rid.StartsWith("osx-", StringComparison.Ordinal)) return PackageFor(rid);
        return Assets.FirstOrDefault(a => a.Name.StartsWith("HealthMonitor-", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith("-osx-universal.dmg", StringComparison.OrdinalIgnoreCase));
    }
    public ReleaseAsset? Checksums => Assets.FirstOrDefault(a => a.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
}

/// <summary>What a release package says about itself (release.json, written by the release workflow). Without it, this is a developer build and never updates itself.</summary>
public sealed record InstallInfo(string Directory, Version Version, string Rid, string Exe, string? Managed = null)
{
    /// <summary>Is this the Mac app (HealthMonitor.app)? It is replaced as a whole; other installs are a plain folder of files.</summary>
    public bool IsAppBundle => IsBundle(Directory);

    private static bool IsBundle(string path) => path.EndsWith(".app", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Mac app a program folder sits in (X.app for X.app/Contents/Resources/&lt;processor&gt;), or null.</summary>
    private static string? BundleOf(string programFolder)
    {
        var resources = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(programFolder));
        var contents = Path.GetDirectoryName(resources);
        return Path.GetFileName(resources) == "Resources" && Path.GetFileName(contents) == "Contents" && Path.GetDirectoryName(contents) is { } app && IsBundle(app) ? app : null;
    }

    private static string Resources(string app) => Path.Combine(app, "Contents", "Resources");

    /// <summary>Where release.json and the phone app are: beside the program, or in the Mac app's Resources, which both processors' copies share.</summary>
    public static string SharedFolder(string programFolder) => BundleOf(programFolder) is { } app ? Resources(app) : programFolder;

    /// <summary>Reads release.json for a program folder, or for a Mac app given as its .app folder.</summary>
    public static InstallInfo? Load(string directory)
    {
        directory = BundleOf(directory) ?? directory;
        try
        {
            var file = Path.Combine(IsBundle(directory) ? Resources(directory) : directory, "release.json");
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var r = doc.RootElement;
            return AppVersion.Parse(r.GetProperty("version").GetString()) is { } v ? new InstallInfo(directory, v, r.GetProperty("rid").GetString()!, r.GetProperty("exe").GetString()!, r.TryGetProperty("managed", out var m) ? m.GetString() : null) : null;
        }
        catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }
}

/// <summary>
/// Finds new versions on GitHub Releases, downloads them, checks them against the published checksums and swaps them in.
/// The running app cannot overwrite itself, so a small script waits for it to exit, copies the new files over the old
/// (keeping a backup it restores if the copy fails) and starts the new version. Your data lives in the archive folder,
/// never in the install folder, so an update cannot touch it.
/// </summary>
public sealed class UpdateService(HttpClient http, string repository = UpdateService.DefaultRepository, string apiBase = "https://api.github.com")
{
    public const string DefaultRepository = "Ashworx-Global/HealthMonitor";

    public static string CurrentRid()
    {
        var arch = RuntimeInformation.ProcessArchitecture switch { Architecture.Arm64 => "arm64", Architecture.X64 => "x64", var a => a.ToString().ToLowerInvariant() };
        var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        return $"{os}-{arch}";
    }

    /// <summary>"osx-universal" as people know it: "macOS (Intel and Apple silicon)".</summary>
    public static string PlatformName(string rid)
    {
        var parts = rid.Split('-', 2);
        var os = parts[0] switch { "win" => "Windows", "osx" => "macOS", "linux" => "Linux", var other => other };
        var arch = (parts.ElementAtOrDefault(1), parts[0]) switch { ("universal", _) => "Intel and Apple silicon", ("x64", "osx") => "Intel", ("arm64", "osx") => "Apple silicon", ("x64", _) => "64-bit Intel or AMD", ("arm64", _) => "64-bit ARM", var (a, _) => a };
        return arch is null ? os : $"{os} ({arch})";
    }

    private void Headers(HttpRequestMessage request)
    {
        request.Headers.UserAgent.ParseAdd("HealthMonitor-Updater");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
    }

    /// <summary>The newest published release (drafts and pre-releases are not offered), or null when there is none.</summary>
    public async Task<ReleaseInfo?> LatestAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{apiBase}/repos/{repository}/releases/latest");
        Headers(request);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return ParseRelease(await response.Content.ReadAsStringAsync(ct));
    }

    public static ReleaseInfo? ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        if (AppVersion.Parse(tag) is not { } version) return null;
        var assets = r.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(x => new ReleaseAsset(x.GetProperty("name").GetString()!, x.GetProperty("browser_download_url").GetString()!, x.TryGetProperty("size", out var s) ? s.GetInt64() : 0)).ToList()
            : [];
        return new ReleaseInfo(version, tag!, r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "", r.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "",
            r.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(p.GetString(), out var when) ? when : null, assets);
    }

    /// <summary>The latest release if it is newer than <paramref name="current"/>, otherwise null.</summary>
    public async Task<ReleaseInfo?> CheckAsync(Version current, CancellationToken ct = default)
        => await LatestAsync(ct) is { } latest && latest.Version > current ? latest : null;

    /// <summary>Why this install cannot update itself, or null when it can. A developer build, a read-only folder or a platform with no package all say so.</summary>
    public static string? CannotApply(InstallInfo? install, ReleaseInfo? release = null)
    {
        if (install is null) return "This is a development build, which does not update itself. Release downloads do.";
        if (install.Managed == "apt") return "Health Monitor was installed with apt, so apt keeps it up to date: run  sudo apt update && sudo apt upgrade";
        if (release is not null && release.PackageFor(install.Rid) is null) return $"The new version has no package for {install.Rid}.";
        if (install.IsAppBundle && (install.Directory.StartsWith("/Volumes/", StringComparison.Ordinal) || install.Directory.Contains("/AppTranslocation/", StringComparison.Ordinal)))
            return "Drag Health Monitor into your Applications folder and open it from there. It cannot update itself from where it is now.";
        // A Mac app is swapped by renaming it, so it is the folder around it that must be writable.
        var folder = install.IsAppBundle ? Path.GetDirectoryName(install.Directory)! : install.Directory;
        try
        {
            var probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"Health Monitor cannot write to its own folder ({folder}), so it cannot update itself there. Download the new version from the releases page."; }
        return null;
    }

    /// <summary>
    /// Downloads and checks a release, returning the folder holding the new files, ready to swap in. Nothing in the
    /// install folder is touched. Throws if the download is incomplete, fails its checksum or lacks the app.
    /// </summary>
    public async Task<string> DownloadAsync(ReleaseInfo release, InstallInfo install, string workFolder, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var package = release.PackageFor(install.Rid) ?? throw new InvalidOperationException($"No package for {install.Rid} in {release.Tag}.");
        var sums = release.Checksums ?? throw new InvalidOperationException($"{release.Tag} has no SHA256SUMS.txt, so the download cannot be checked and will not be installed.");
        if (Directory.Exists(workFolder)) Directory.Delete(workFolder, recursive: true);
        Directory.CreateDirectory(workFolder);

        using var sumsRequest = new HttpRequestMessage(HttpMethod.Get, sums.Url); Headers(sumsRequest);
        using var sumsResponse = await http.SendAsync(sumsRequest, ct); sumsResponse.EnsureSuccessStatusCode();
        var expected = ExpectedHash(await sumsResponse.Content.ReadAsStringAsync(ct), package.Name)
            ?? throw new InvalidOperationException($"SHA256SUMS.txt does not list {package.Name}.");

        var zip = Path.Combine(workFolder, package.Name);
        string actual;
        using (var request = new HttpRequestMessage(HttpMethod.Get, package.Url))
        {
            Headers(request);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? package.Size;
            using var source = await response.Content.ReadAsStreamAsync(ct);
            using var file = File.Create(zip);
            using var hash = SHA256.Create();
            var buffer = new byte[128 * 1024]; long done = 0; int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                hash.TransformBlock(buffer, 0, read, null, 0);
                done += read;
                if (total > 0) progress?.Report(Math.Min(1, (double)done / total));
            }
            hash.TransformFinalBlock([], 0, 0);
            actual = Convert.ToHexString(hash.Hash!).ToLowerInvariant();
        }
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The download does not match its published checksum, so it was discarded.");

        var staged = Path.Combine(workFolder, "staged");
        ZipFile.ExtractToDirectory(zip, staged);
        File.Delete(zip);
        if (install.IsAppBundle) staged = Directory.GetDirectories(staged, "*.app").FirstOrDefault() ?? throw new InvalidDataException("The package does not contain the Mac app.");
        if (!File.Exists(Path.Combine(staged, install.Exe))) throw new InvalidDataException($"The package does not contain {install.Exe}.");
        if (InstallInfo.Load(staged) is not { } inside || inside.Version != release.Version) throw new InvalidDataException("The package is not the version it claims to be.");
        return staged;
    }

    /// <summary>Finds a file's hash in a sha256sum-style listing ("hash  name" or "hash *name").</summary>
    public static string? ExpectedHash(string listing, string fileName)
    {
        foreach (var line in listing.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = Regex.Match(line, @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
            if (m.Success && m.Groups[2].Value.Trim().Equals(fileName, StringComparison.OrdinalIgnoreCase)) return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    // ---- swapping the new files in ----

    public const string UnixScript = """
        #!/bin/sh
        # Waits for Health Monitor to exit, copies the new version over it and starts it again. Restores a backup if the copy fails.
        PID="$1"; STAGED="$2"; INSTALL="$3"; EXE="$4"
        n=0
        while kill -0 "$PID" 2>/dev/null && [ "$n" -lt 240 ]; do sleep 0.5; n=$((n+1)); done
        BACKUP="$INSTALL.backup.$$"
        # Never start a swap with a package that has no app in it: the old files would be left half-replaced.
        if [ -f "$STAGED/$EXE" ]; then cp -R "$INSTALL" "$BACKUP" || exit 1; else cd "$INSTALL" && nohup "./$EXE" >/dev/null 2>&1 & exit 0; fi
        if cp -R "$STAGED/." "$INSTALL/"; then
          chmod +x "$INSTALL/$EXE"
          rm -rf "$BACKUP" "$STAGED"
        else
          rm -rf "$INSTALL"
          mv "$BACKUP" "$INSTALL"
        fi
        cd "$INSTALL" && nohup "./$EXE" >/dev/null 2>&1 &
        """;

    public const string MacAppScript = """
        #!/bin/sh
        # Waits for Health Monitor to exit, swaps the whole app for the new one and opens it. A signed app must not be changed
        # file by file, so the new copy is made beside the old one and renamed into place. Puts the old app back if that fails.
        PID="$1"; STAGED="$2"; INSTALL="$3"; EXE="$4"
        n=0
        while kill -0 "$PID" 2>/dev/null; do
          [ "$n" -ge 240 ] && exit 1
          sleep 0.5; n=$((n+1))
        done
        start() {
          if [ "$(uname)" = Darwin ]; then
            # Just after the old copy quits, macOS can briefly refuse to open the app again.
            i=0; until /usr/bin/open "$INSTALL" || [ "$i" -ge 10 ]; do sleep 1; i=$((i+1)); done
          else
            nohup "$INSTALL/$EXE" >/dev/null 2>&1 &
          fi
        }
        NEW="$(dirname "$INSTALL")/.healthmonitor-new.$$"; OLD="$(dirname "$INSTALL")/.healthmonitor-old.$$"
        if [ -f "$STAGED/$EXE" ] && cp -R "$STAGED" "$NEW" && mv "$INSTALL" "$OLD"; then
          if mv "$NEW" "$INSTALL"; then rm -rf "$OLD" "$STAGED"; else mv "$OLD" "$INSTALL"; fi
        fi
        rm -rf "$NEW"
        start
        """;

    public const string WindowsScript = """
        @echo off
        rem Waits for Health Monitor to exit, copies the new version over it and starts it again. Restores a backup if the copy fails.
        set PID=%~1
        set STAGED=%~2
        set INSTALL=%~3
        set EXE=%~4
        set /a N=0
        :wait
        tasklist /FI "PID eq %PID%" 2>nul | find "%PID%" >nul
        if not errorlevel 1 (
          set /a N+=1
          if %N% GEQ 120 goto copy
          timeout /t 1 /nobreak >nul
          goto wait
        )
        :copy
        if not exist "%STAGED%\%EXE%" goto launch
        robocopy "%INSTALL%" "%INSTALL%.backup" /E /NFL /NDL /NJH /NJS /NP >nul
        robocopy "%STAGED%" "%INSTALL%" /E /NFL /NDL /NJH /NJS /NP >nul
        if %ERRORLEVEL% GEQ 8 (
          robocopy "%INSTALL%.backup" "%INSTALL%" /E /NFL /NDL /NJH /NJS /NP >nul
        ) else (
          rmdir /S /Q "%STAGED%"
        )
        if exist "%INSTALL%.backup" rmdir /S /Q "%INSTALL%.backup"
        :launch
        start "" /D "%INSTALL%" "%INSTALL%\%EXE%"
        """;

    /// <summary>Starts the swap script detached from this process. The caller must exit the app straight afterwards.</summary>
    public static void LaunchSwap(InstallInfo install, string stagedFolder, int processId)
    {
        var folder = Path.GetDirectoryName(stagedFolder)!;
        if (OperatingSystem.IsWindows())
        {
            var script = Path.Combine(folder, "hm-update.cmd");
            File.WriteAllText(script, WindowsScript.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(false));
            var info = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "/c", script, processId.ToString(), stagedFolder, install.Directory, install.Exe }) info.ArgumentList.Add(arg);
            Process.Start(info);
        }
        else
        {
            var script = Path.Combine(folder, "hm-update.sh");
            File.WriteAllText(script, (install.IsAppBundle ? MacAppScript : UnixScript).Replace("\r\n", "\n"), new UTF8Encoding(false));
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "-c", "if command -v setsid >/dev/null 2>&1; then setsid sh \"$0\" \"$@\" >/dev/null 2>&1 & else nohup sh \"$0\" \"$@\" >/dev/null 2>&1 & fi", script, processId.ToString(), stagedFolder, install.Directory, install.Exe }) info.ArgumentList.Add(arg);
            Process.Start(info);
        }
    }
}

/// <summary>Your update preferences, kept beside the app's other private settings (outside the archive).</summary>
public sealed class UpdatePrefs
{
    /// <summary>Install a new version as soon as the app starts and finds one. Off means a banner offers it instead.</summary>
    public bool AutoInstall { get; set; } = true;
    public DateTimeOffset? LastChecked { get; set; }
    /// <summary>A version you chose to skip; it is not offered again, a newer one is.</summary>
    public string? SkippedVersion { get; set; }

    /// <summary>The last version this copy tried to install. If it is still on offer at start-up, the install failed, so it is not tried again unasked.</summary>
    public string? AttemptedVersion { get; set; }

    public static UpdatePrefs Load(string file)
    {
        try { return JsonSerializer.Deserialize<UpdatePrefs>(File.ReadAllText(file)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this));
        File.Move(temp, file, overwrite: true);
    }
}
