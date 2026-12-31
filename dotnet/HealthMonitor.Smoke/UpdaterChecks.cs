using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using HealthMonitor.Core;

/// <summary>Self-checks for versions, release lookup, verified download, the file swap and the phone-app push: <c>dotnet run --project HealthMonitor.Smoke -- updater</c>.</summary>
static class UpdaterChecks
{
    private static int _failed, _passed;
    private static void Eq<T>(T actual, T expected, string name)
    {
        if (EqualityComparer<T>.Default.Equals(actual, expected)) { _passed++; return; }
        _failed++; Console.WriteLine($"FAIL {name}\n  expected {expected}\n  actual   {actual}");
    }
    private static void Ok(bool condition, string name) => Eq(condition, true, name);

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    /// <summary>A package like the release workflow makes: the app, release.json, and an optional phone app.</summary>
    private static byte[] Package(string version, string rid, string exeBody)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Add(string name, string text, bool exec = false)
            {
                var e = zip.CreateEntry(name);
                if (exec) e.ExternalAttributes = (0b_111_101_101 | 0x8000) << 16;
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false)); w.Write(text);
            }
            Add("app.sh", exeBody, exec: true);
            Add("data.txt", $"files of {version}");
            Add("release.json", $"{{\"version\":\"{version}\",\"rid\":\"{rid}\",\"exe\":\"app.sh\"}}");
        }
        return ms.ToArray();
    }

    public static async Task<int> RunAsync()
    {
        // ---- versions ----
        Eq(AppVersion.Parse("v1.2.3"), new Version(1, 2, 3), "tag with v");
        Eq(AppVersion.Parse("0.2.0+14.abc123"), new Version(0, 2, 0), "build metadata ignored");
        Eq(AppVersion.Parse("1.4-beta"), new Version(1, 4, 0), "short and pre-release forms");
        Eq(AppVersion.Parse("nightly"), null, "not a version");
        Ok(AppVersion.Parse("v0.10.0")! > AppVersion.Parse("v0.9.9")!, "0.10.0 is newer than 0.9.9 (numbers, not text)");
        Ok(AppVersion.Current >= new Version(0, 2, 0), "this build reads its own version from VERSION");

        // ---- reading a release ----
        const string json = """
        {"tag_name":"v0.3.0","body":"What changed","html_url":"https://github.com/o/r/releases/tag/v0.3.0","published_at":"2026-12-28T10:00:00Z",
         "assets":[{"name":"HealthMonitor-0.3.0-linux-x64.zip","browser_download_url":"http://x/l.zip","size":10},
                   {"name":"HealthMonitor-0.3.0-win-x64.zip","browser_download_url":"http://x/w.zip","size":20},
                   {"name":"SHA256SUMS.txt","browser_download_url":"http://x/s.txt","size":5}]}
        """;
        var parsed = UpdateService.ParseRelease(json)!;
        Eq(parsed.Version, new Version(0, 3, 0), "release version");
        Eq(parsed.PackageFor("win-x64")?.Url, "http://x/w.zip", "picks the package for the platform");
        var all = new ReleaseInfo(new Version(1, 0, 0), "v1.0.0", "", "", null, [.. new[] { "HealthMonitor-1.0.0-osx-universal.zip", "HealthMonitor-1.0.0-osx-universal.dmg", "HealthMonitor-1.0.0-win-x64.zip", "HealthMonitor-1.0.0-linux-arm64.zip", "HealthMonitor-Companion-1.0.0.apk" }.Select(n => new ReleaseAsset(n, "http://x/" + n, 1))]);
        Eq(all.InstallerFor("osx-x64")?.Name, "HealthMonitor-1.0.0-osx-universal.dmg", "a Mac is offered the disk image by hand");
        Eq(all.InstallerFor("win-x64")?.Name, "HealthMonitor-1.0.0-win-x64.zip", "Windows is offered its own zip");
        Eq(all.InstallerFor("linux-arm64")?.Name, "HealthMonitor-1.0.0-linux-arm64.zip", "Linux on ARM is offered its own zip");
        Eq(all.InstallerFor("linux-x64"), null, "nothing is offered for a platform the release lacks");
        Eq(UpdateService.PlatformName("osx-universal"), "macOS (Intel and Apple silicon)", "platforms are named in words");
        Eq(UpdateService.PlatformName("win-arm64"), "Windows (64-bit ARM)", "Windows on ARM is named in words");
        Eq(parsed.PackageFor("osx-arm64"), null, "no package for a platform the release lacks");
        Eq(parsed.Checksums?.Name, "SHA256SUMS.txt", "finds the checksums file");
        Eq(UpdateService.ParseRelease("""{"tag_name":"preview","assets":[]}"""), null, "a tag that is not a version is ignored");
        Eq(UpdateService.ExpectedHash($"{new string('a', 64)}  other.zip\n{new string('B', 64)} *HealthMonitor-0.3.0-linux-x64.zip\n", "HealthMonitor-0.3.0-linux-x64.zip"), new string('b', 64), "reads sha256sum listings, binary marker and case");
        Eq(UpdateService.ExpectedHash("nonsense", "x.zip"), null, "unlisted file has no hash");

        var dir = Path.Combine(Path.GetTempPath(), "hm-updater-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // ---- a fake GitHub ----
            var rid = UpdateService.CurrentRid();
            var good = Package("0.3.0", rid, "#!/bin/sh\necho started > \"$(dirname \"$0\")/started.txt\"\n");
            var wrongInside = Package("0.9.9", rid, "x");
            var assets = new Dictionary<string, byte[]>
            {
                ["/dl/good.zip"] = good, ["/dl/lying.zip"] = good, ["/dl/wrong.zip"] = wrongInside,
            };
            var sums = $"{Sha(good)}  HealthMonitor-0.3.0-{rid}.zip\n";
            var badSums = $"{new string('0', 64)}  HealthMonitor-0.3.0-{rid}.zip\n";
            var port = FreePort();
            string current = "good";
            var api = new HttpListener(); api.Prefixes.Add($"http://127.0.0.1:{port}/"); api.Start();
            var serve = Task.Run(async () =>
            {
                while (api.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = await api.GetContextAsync(); } catch { break; }
                    var path = ctx.Request.Url!.AbsolutePath; byte[] body; var type = "application/octet-stream"; var status = 200;
                    string Release(string zip) => $$"""
                        {"tag_name":"v0.3.0","body":"notes","html_url":"https://github.com/o/r/releases/tag/v0.3.0","assets":[
                        {"name":"HealthMonitor-0.3.0-{{rid}}.zip","browser_download_url":"http://127.0.0.1:{{port}}/dl/{{zip}}.zip","size":{{good.Length}}},
                        {"name":"SHA256SUMS.txt","browser_download_url":"http://127.0.0.1:{{port}}/sums-{{zip}}","size":1}]}
                        """;
                    if (path.EndsWith("/releases/latest")) { body = Encoding.UTF8.GetBytes(current == "none" ? "{}" : Release(current)); type = "application/json"; if (current == "none") { status = 404; } }
                    else if (path.StartsWith("/sums-lying")) body = Encoding.UTF8.GetBytes(badSums);
                    else if (path.StartsWith("/sums-")) body = Encoding.UTF8.GetBytes(path.Contains("wrong") ? $"{Sha(wrongInside)}  HealthMonitor-0.3.0-{rid}.zip\n" : sums);
                    else if (assets.TryGetValue(path, out var bytes)) body = bytes;
                    else { body = []; status = 404; }
                    ctx.Response.StatusCode = status; ctx.Response.ContentType = type; ctx.Response.ContentLength64 = body.Length;
                    await ctx.Response.OutputStream.WriteAsync(body); ctx.Response.Close();
                }
            });
            using var http = new HttpClient();
            var service = new UpdateService(http, "o/r", $"http://127.0.0.1:{port}");
            // The service asks api.github.com style paths: /repos/o/r/releases/latest.

            Eq((await service.CheckAsync(new Version(0, 2, 0)))?.Version, new Version(0, 3, 0), "offers a newer release");
            Eq(await service.CheckAsync(new Version(0, 3, 0)), null, "nothing to offer when already current");
            Eq(await service.CheckAsync(new Version(1, 0, 0)), null, "never offers an older release");
            current = "none";
            Eq(await service.LatestAsync(), null, "no releases published is not an error");

            // ---- a developer build and an unwritable folder ----
            Ok(UpdateService.CannotApply(null) is not null, "a development build says why it does not update");
            var install = Path.Combine(dir, "install"); Directory.CreateDirectory(install);
            File.WriteAllText(Path.Combine(install, "app.sh"), "#!/bin/sh\necho old > \"$(dirname \"$0\")/started.txt\"\n");
            File.SetUnixFileMode(Path.Combine(install, "app.sh"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.WriteAllText(Path.Combine(install, "data.txt"), "files of 0.2.0");
            File.WriteAllText(Path.Combine(install, "stale-file.txt"), "left over from before");
            File.WriteAllText(Path.Combine(install, "release.json"), $"{{\"version\":\"0.2.0\",\"rid\":\"{rid}\",\"exe\":\"app.sh\"}}");
            var info = InstallInfo.Load(install)!;
            Eq(info.Version, new Version(0, 2, 0), "reads release.json");
            Eq(UpdateService.CannotApply(info), null, "a writable release install can update");
            Ok(UpdateService.CannotApply(info with { Managed = "apt" })?.Contains("apt upgrade") == true, "an apt-installed copy says apt keeps it up to date");
            Eq(InstallInfo.Load(Path.Combine(dir, "nowhere")), null, "no release.json means a development build");

            // ---- verified download ----
            current = "good";
            var release = (await service.LatestAsync())!;
            var progress = new List<double>();
            var staged = await service.DownloadAsync(release, info, Path.Combine(dir, "work"), new Progress<double>(progress.Add));
            Ok(File.Exists(Path.Combine(staged, "app.sh")), "download is checked and unpacked");
            Eq(File.ReadAllText(Path.Combine(install, "data.txt")), "files of 0.2.0", "downloading touches nothing in the install folder");

            current = "lying";
            var lie = await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadAsync((service.LatestAsync().Result)!, info, Path.Combine(dir, "work2")));
            Ok(lie.Contains("checksum"), "a download that fails its checksum is refused");
            Ok(!Directory.Exists(Path.Combine(dir, "work2", "staged")), "and nothing is unpacked");

            current = "wrong";
            var wrong = await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadAsync((service.LatestAsync().Result)!, info, Path.Combine(dir, "work3")));
            Ok(wrong.Contains("not the version"), "a package that is not the version it claims is refused");

            // ---- swapping the files in (runs the real script) ----
            if (!OperatingSystem.IsWindows())
            {
                UpdateService.LaunchSwap(info, staged, int.MaxValue);   // a process id that does not exist: nothing to wait for
                var started = Path.Combine(install, "started.txt");
                for (var i = 0; i < 100 && !File.Exists(started); i++) await Task.Delay(100);
                Ok(File.Exists(started), "the new version is started after the swap");
                Eq(File.Exists(started) ? File.ReadAllText(started).Trim() : "", "started", "and it is the new executable that ran");
                Eq(File.ReadAllText(Path.Combine(install, "data.txt")), "files of 0.3.0", "files are replaced with the new version's");
                Eq(InstallInfo.Load(install)!.Version, new Version(0, 3, 0), "release.json now says 0.3.0");
                Ok(Directory.GetDirectories(dir, "install.backup.*").Length == 0, "the backup is removed after a good swap");
                Ok(File.Exists(Path.Combine(install, "stale-file.txt")), "files you added to the folder are left alone");

                // A failed copy restores the old version.
                var broken = Path.Combine(dir, "work4", "staged"); Directory.CreateDirectory(broken);
                File.WriteAllText(Path.Combine(broken, "data.txt"), "half a version");   // no app.sh: the script must treat this as a failed update
                File.WriteAllText(Path.Combine(broken, "release.json"), "{}");
                File.Delete(started);
                UpdateService.LaunchSwap(info, broken, int.MaxValue);
                for (var i = 0; i < 100 && !File.Exists(started); i++) await Task.Delay(100);
                Eq(File.ReadAllText(Path.Combine(install, "data.txt")), "files of 0.3.0", "a bad package is rolled back, leaving the working version");
            }

            // ---- the Mac app: found from its program folder, and swapped as a whole (the real script, on Linux too) ----
            if (!OperatingSystem.IsWindows())
            {
                const string exe = "Contents/MacOS/run.sh";
                string App(string at, string version)
                {
                    foreach (var f in new[] { "MacOS", "Resources/x64" }) Directory.CreateDirectory(Path.Combine(at, "Contents", f));
                    File.WriteAllText(Path.Combine(at, exe), $"#!/bin/sh\necho {version} > '{dir}/app-started.txt'\n");
                    File.SetUnixFileMode(Path.Combine(at, exe), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    File.WriteAllText(Path.Combine(at, "Contents", "Info.plist"), $"""<?xml version="1.0"?><plist version="1.0"><dict><key>CFBundleExecutable</key><string>run.sh</string><key>CFBundleIdentifier</key><string>test.hm{Guid.NewGuid():N}</string><key>CFBundlePackageType</key><string>APPL</string><key>LSUIElement</key><true/></dict></plist>""");
                    File.WriteAllText(Path.Combine(at, "Contents", "Resources", "release.json"), $"{{\"version\":\"{version}\",\"rid\":\"osx-universal\",\"exe\":\"{exe}\"}}");
                    return at;
                }
                async Task<string> StartedAsync()
                {
                    var file = Path.Combine(dir, "app-started.txt");
                    for (var i = 0; i < 150 && !(File.Exists(file) && new FileInfo(file).Length > 0); i++) await Task.Delay(100);
                    var text = File.Exists(file) ? File.ReadAllText(file).Trim() : "never"; File.Delete(file); return text;
                }
                var apps = Path.Combine(dir, "Applications");
                var app = App(Path.Combine(apps, "My Health.app"), "0.2.0");   // renamed, and with a space
                File.WriteAllText(Path.Combine(app, "Contents", "Resources", "gone-in-new.txt"), "old");
                var program = Path.Combine(app, "Contents", "Resources", "x64") + Path.DirectorySeparatorChar;
                var mac = InstallInfo.Load(program)!;
                Eq(mac.Directory, app, "the Mac app is found from its program folder");
                Eq(InstallInfo.SharedFolder(program), Path.Combine(app, "Contents", "Resources"), "and its shared files");
                Eq(InstallInfo.SharedFolder(install), install, "other installs keep shared files beside the program");
                Eq(UpdateService.CannotApply(mac), null, "a Mac app in a writable folder can update");
                Ok(UpdateService.CannotApply(mac with { Directory = "/Volumes/Health Monitor/HealthMonitor.app" })?.Contains("Applications") == true, "run from the disk image, it says to drag it to Applications");

                App(Path.Combine(dir, "pack", "HealthMonitor.app"), "0.3.0");
                ZipFile.CreateFromDirectory(Path.Combine(dir, "pack"), Path.Combine(dir, "mac.zip"));
                var macZip = File.ReadAllBytes(Path.Combine(dir, "mac.zip"));
                assets["/dl/mac.zip"] = macZip;
                assets["/mac-sums"] = Encoding.UTF8.GetBytes($"{Sha(macZip)}  HealthMonitor-0.3.0-osx-universal.zip\n");
                var macRelease = new ReleaseInfo(new Version(0, 3, 0), "v0.3.0", "", "", null, [new("HealthMonitor-0.3.0-osx-universal.zip", $"http://127.0.0.1:{port}/dl/mac.zip", macZip.Length), new("SHA256SUMS.txt", $"http://127.0.0.1:{port}/mac-sums", 1)]);
                var macStaged = await service.DownloadAsync(macRelease, mac, Path.Combine(dir, "work5"));
                UpdateService.LaunchSwap(mac, macStaged, int.MaxValue);
                Eq(await StartedAsync(), "0.3.0", "the new Mac app is opened after the swap");
                Eq(InstallInfo.Load(app)!.Version, new Version(0, 3, 0), "under the name it had");
                Ok(!File.Exists(Path.Combine(app, "Contents", "Resources", "gone-in-new.txt")), "nothing of the old app is mixed into the new one");
                Eq(Directory.GetFileSystemEntries(apps).Length, 1, "no leftovers beside it");

                var empty = Path.Combine(dir, "work6", "HealthMonitor.app"); Directory.CreateDirectory(empty);
                UpdateService.LaunchSwap(mac, empty, int.MaxValue);
                Eq(await StartedAsync(), "0.3.0", "a bad package leaves the working app, which is opened again");
            }

            // ---- the phone app bundled for paired phones ----
            var apkDir = Path.Combine(dir, "bundle", "companion"); Directory.CreateDirectory(apkDir);
            Eq(BundledApk.Find(Path.Combine(dir, "bundle")), null, "no phone app bundled means nothing is offered");
            var apkBytes = Encoding.UTF8.GetBytes("pretend apk");
            File.WriteAllBytes(Path.Combine(apkDir, BundledApk.FileName), apkBytes);
            File.WriteAllText(Path.Combine(apkDir, BundledApk.InfoName), """{"versionCode":42,"versionName":"0.3.0+9.abc"}""");
            var apk = BundledApk.Find(Path.Combine(dir, "bundle"))!;
            Eq(apk.Sha256, Sha(apkBytes), "the bundled phone app's fingerprint");
            Eq(apk.VersionCode, 42, "and its version");

            var archive = new ArchiveStore(Path.Combine(dir, "archive"));
            var server = new CompanionServer(archive, FreePort(), Path.Combine(dir, "companion.json"), FreePort()) { ApkProvider = () => BundledApk.Find(Path.Combine(dir, "bundle")) };
            server.Start();
            try
            {
                using var phone = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
                var code = server.StartPairing().Code;
                var pair = await phone.PostAsync("/v1/pair", new StringContent($"{{\"code\":\"{code}\",\"deviceName\":\"Test phone\"}}", Encoding.UTF8, "application/json"));
                var token = System.Text.Json.JsonDocument.Parse(await pair.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString()!;
                phone.DefaultRequestHeaders.Authorization = new("Bearer", token);
                var status = System.Text.Json.JsonDocument.Parse(await phone.GetStringAsync("/v1/status")).RootElement;
                Eq(status.GetProperty("update").GetProperty("sha256").GetString(), Sha(apkBytes), "status offers the phone app to paired phones");
                var bytes = await phone.GetByteArrayAsync("/v1/update/apk");
                Eq(Sha(bytes), Sha(apkBytes), "and serves exactly those bytes");
                using var anon = new HttpClient { BaseAddress = phone.BaseAddress };
                Eq((int)(await anon.GetAsync("/v1/update/apk")).StatusCode, 401, "an unpaired device cannot download the phone app");
            }
            finally { server.Dispose(); }

            api.Stop(); await serve;
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        Console.WriteLine($"updater checks: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static int FreePort() { var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }

    private static class Assert
    {
        public static async Task<string> ThrowsAsync<T>(Func<Task> action) where T : Exception
        {
            try { await action(); return "no exception"; }
            catch (T e) { return e.Message; }
        }
    }
}
