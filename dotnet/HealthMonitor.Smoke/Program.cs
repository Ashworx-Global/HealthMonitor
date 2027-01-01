// End-to-end smoke test: synthesize a minimal FIT file (so this runs without a real
// Garmin device), decode it, import a companion-app entry over HTTP, then prove the
// import -> day-list -> day-detail flow by reading back what the archive store sees.
using HealthMonitor.Core;

// `-- features` checks settings, AI, backup, Hevy, Claude, USB install, login start and rebuilding.
if (args.Contains("features")) Environment.Exit(await FeatureChecks.RunAsync());
// `-- insights` runs only the Insights self-checks.
if (args.Contains("drive")) Environment.Exit(DriveChecks.Run());
if (args.Contains("insights")) Environment.Exit(InsightChecks.Run());
// `-- journal` runs only the journal self-checks.
if (args.Contains("journal")) Environment.Exit(JournalChecks.Run());
// `-- spelling` runs only the spelling and grammar self-checks.
if (args.Contains("spelling")) Environment.Exit(SpellingChecks.Run());
// `-- score` runs only the day scorecard self-checks.
if (args.Contains("score")) Environment.Exit(ScoreChecks.Run());
// `-- views` runs only the checks on the desktop app's screens, drawn without a window.
if (args.Contains("views")) Environment.Exit(ViewChecks.Run());
// `-- companion` runs only the phone pairing self-checks.
// `-- goals` runs only the goals, calories and badges checks.
if (args.Contains("updater")) Environment.Exit(await UpdaterChecks.RunAsync());
if (args.Contains("goals")) Environment.Exit(await GoalChecks.RunAsync());
// `-- food` runs only the food list and Food tab checks.
if (args.Contains("food")) Environment.Exit(await FoodChecks.RunAsync());
if (args.Contains("companion")) Environment.Exit(await CompanionChecks.RunAsync());

var archiveRoot = Path.Combine(Path.GetTempPath(), "healthmonitor-smoke-" + Guid.NewGuid().ToString("N")[..8]);
Console.WriteLine($"Archive root: {archiveRoot}");
var archive = new ArchiveStore(archiveRoot);

// 1. Synthesize a FIT file with one session + a couple of monitoring records.
var fitPath = SampleFitGenerator.WriteToTempFile();
Console.WriteLine($"Wrote sample FIT file: {fitPath} ({new FileInfo(fitPath).Length} bytes)");

// 2. Decode it and merge into the archive (import step).
var decoded = await FitImporter.DecodeAsync(fitPath);
Console.WriteLine($"Decoded: {decoded.Activities.Count} activit(y/ies), {decoded.Health.Count} health reading(s)");
var day = DateOnly.FromDateTime(decoded.Activities[0].StartedAt.UtcDateTime);
await archive.MergeAsync(day, decoded.Activities, decoded.Health, decoded.Source);

// 3. Start the companion server and post a workout entry from a "phone" (simulated here with HttpClient).
var companionState = Path.Combine(Path.GetTempPath(), $"hm-companion-{Guid.NewGuid():N}.json");
var server = new CompanionServer(archive, port: 47391, stateFile: companionState, discoveryPort: 0);
server.Start();
await Task.Delay(200);
using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/") };
// The phone must pair first: a one-time code from the computer, then a token for every other request.
var code = server.StartPairing().Code;
var paired = await http.PostAsync("v1/pair", new StringContent($$"""{"code":"{{code}}","deviceName":"Pixel 8"}""", System.Text.Encoding.UTF8, "application/json"));
var token = System.Text.Json.JsonDocument.Parse(await paired.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString();
http.DefaultRequestHeaders.Authorization = new("Bearer", token);
var syncPayload = $$"""
[{"id":"w1","kind":"workout","loggedAt":"{{day.ToDateTime(new TimeOnly(18, 30)):yyyy-MM-ddTHH:mm:ssZ}}","title":"Evening lifting session","device":"Pixel 8"}]
""";
var resp = await http.PostAsync("v1/sync", new StringContent(syncPayload, System.Text.Encoding.UTF8, "application/json"));
Console.WriteLine($"Companion sync POST -> {(int)resp.StatusCode} {await resp.Content.ReadAsStringAsync()}");
server.Stop();
File.Delete(companionState);

// 4. Day list: prove the archive now lists this day.
var days = archive.ListDays().ToList();
Console.WriteLine($"Day list: {string.Join(", ", days)}");
if (!days.Contains(day)) throw new Exception("SMOKE TEST FAILED: imported day not in day list");

// 5. Day detail: load it back and check both the FIT-derived activity and the companion entry landed.
var detail = await archive.LoadOrCreateAsync(day);
Console.WriteLine($"Day detail for {detail.Day}: {detail.Activities.Count} activities, {detail.Health.Count} health readings, {detail.CompanionEntries.Count} companion entries");
foreach (var a in detail.Activities) Console.WriteLine($"  Activity: {a.Sport} at {a.StartedAt:u}, {a.DurationSeconds}s, HR avg {a.AvgHeartRateBpm}");
foreach (var c in detail.CompanionEntries) Console.WriteLine($"  Companion: [{c.Kind}] {c.Title} from {c.Device} at {c.LoggedAt:u}");

if (detail.Activities.Count != decoded.Activities.Count) throw new Exception("SMOKE TEST FAILED: activity missing from day detail");
if (detail.CompanionEntries.Count != 1) throw new Exception("SMOKE TEST FAILED: companion entry missing from day detail");

// 6. Focus areas: a made-up 8 km ride with one hill, one slow easy stretch, one hard slow stretch and one stop.
var ride = new List<TrackPoint>();
double elapsed = 0, altitude = 50;
for (var m = 0; m <= 8000; m += 20)
{
    var (speed, heart, climb) = m switch { > 1000 and <= 1600 => (4.0, 150.0, 0.06), > 3000 and <= 3500 => (4.5, 120.0, 0.0), > 5000 and <= 5500 => (5.0, 165.0, 0.0), _ => (8.0, 135.0, 0.0) };
    if (m > 0) { elapsed += 20 / speed; altitude += 20 * climb; }
    ride.Add(new TrackPoint { Lat = 51.5 + m / 111195.0, Lon = -0.16, ElapsedSeconds = elapsed, HeartRateBpm = heart, AltitudeMeters = altitude });
    if (m == 7000) { elapsed += 90; ride.Add(new TrackPoint { Lat = 51.5 + m / 111195.0, Lon = -0.16, ElapsedSeconds = elapsed, HeartRateBpm = 110, AltitudeMeters = altitude }); }
}
Activity Ride(List<TrackPoint> track) => new() { Id = "ride", Sport = "Cycling", StartedAt = DateTimeOffset.UtcNow, Track = track };
var areas = RouteFocus.Analyze(Ride(ride));
foreach (var a in areas) Console.WriteLine($"  Focus: {a.Title} at {a.StartMeters / 1000:0.0} km ({a.Metrics})");
void Expect(FocusKind kind, double from, double to)
{
    if (!areas.Any(a => a.Kind == kind && a.StartMeters >= from && a.StartMeters <= to)) throw new Exception($"SMOKE TEST FAILED: no {kind} found between {from} and {to} m");
}
Expect(FocusKind.Climb, 800, 1200);
Expect(FocusKind.LostPace, 2800, 3200);
Expect(FocusKind.HighEffortLowSpeed, 4800, 5200);
Expect(FocusKind.Stop, 6900, 7100);
var steady = ride.Select((p, i) => new TrackPoint { Lat = p.Lat + i * 1e-9, Lon = p.Lon, ElapsedSeconds = i * 2.5, HeartRateBpm = 135, AltitudeMeters = 50 }).Where((_, i) => i != 351).ToList();
if (RouteFocus.Analyze(Ride(steady)) is { Count: > 0 } none) throw new Exception($"SMOKE TEST FAILED: steady ride should have no focus areas, got {none[0].Title}");

// 7. Watch import: a made-up watch folder with one good file and one broken one.
var watch = Directory.CreateTempSubdirectory("healthmonitor-watch-").FullName;
var activityFolder = Directory.CreateDirectory(Path.Combine(watch, "GARMIN", "Activity")).FullName;
File.Copy(fitPath, Path.Combine(activityFolder, "run.fit"));
File.WriteAllText(Path.Combine(activityFolder, "broken.fit"), "not a FIT file");
if (await WatchDevice.FindAsync([Path.GetTempPath(), watch]) != watch) throw new Exception("SMOKE TEST FAILED: watch folder not recognised");
var watchArchive = new ArchiveStore(Path.Combine(watch, "archive"));
var first = await WatchImporter.ImportAsync(WatchImporter.FindFiles(watch), watchArchive, TimeZoneInfo.Utc, null);
var second = await WatchImporter.ImportAsync(WatchImporter.FindFiles(watch), watchArchive, TimeZoneInfo.Utc, null);
var synced = await watchArchive.LoadOrCreateAsync(day);
Console.WriteLine($"Watch import: {first.Imported} new, {first.Problems.Count} unreadable; again: {second.Imported} new, {second.Unchanged} unchanged");
if (first is not { Imported: 1, Problems.Count: 1 } || second is not { Imported: 0, Unchanged: 2 }) throw new Exception("SMOKE TEST FAILED: watch import counts");
if (synced.Activities.Count != decoded.Activities.Count || synced.Health.Count != decoded.Health.Count) throw new Exception("SMOKE TEST FAILED: watch import did not convert the file once");
if (watchArchive.BackedUpFiles().Count != 2) throw new Exception("SMOKE TEST FAILED: watch files not backed up");
if (await watchArchive.LoadSummaryAsync(day) is not { } written || !written.Contains("## Recorded activity")) throw new Exception("SMOKE TEST FAILED: no day summary");
await watchArchive.SaveSummaryAsync(day, "My note\n" + DaySummary.Update(written, "facts", "Steady effort."));
var kept = DaySummary.Update(await watchArchive.LoadSummaryAsync(day), "new facts", null);
if (!kept.StartsWith("My note") || !kept.Contains("Steady effort.") || !kept.Contains("new facts")) throw new Exception("SMOKE TEST FAILED: summary update lost a note or the commentary");

// 8. Real data replaces the made-up run on the same day, in the day, its summary and its commentary.
var mixed = new ArchiveStore(Path.Combine(watch, "mixed"));
await mixed.MergeAsync(day, decoded.Activities, decoded.Health, decoded.Source);
if ((await mixed.LoadOrCreateAsync(day)).Activities.Count != 1) throw new Exception("SMOKE TEST FAILED: made-up run missing from a day of its own");
await mixed.SaveSummaryAsync(day, "My note\n" + DaySummary.Update(null, DaySummary.BuildFacts(await mixed.LoadOrCreateAsync(day), []), "About the made-up run."));
await mixed.MergeAsync(day, [new Activity { Id = "real", Sport = "Cycling", StartedAt = decoded.Activities[0].StartedAt, SourceHash = "real" }], [], new SourceRef { Sha256 = "real", OriginalName = "ride.fit", Kind = "Activity" });
await mixed.MergeAsync(day, decoded.Activities, decoded.Health, decoded.Source);
var replaced = await mixed.LoadOrCreateAsync(day);
if (replaced.Activities is not [{ Id: "real" }] || replaced.Health.Count != 0 || replaced.Sources.Count != 1) throw new Exception("SMOKE TEST FAILED: made-up run kept beside real data");
if (await mixed.LoadSummaryAsync(day) is not { } redone || !redone.StartsWith("My note") || redone.Contains("Running") || redone.Contains("made-up")) throw new Exception("SMOKE TEST FAILED: summary still describes the made-up run");
Directory.Delete(watch, recursive: true);

Console.WriteLine();
Console.WriteLine("SMOKE TEST PASSED: FIT import -> archive day-list -> day-detail, companion HTTP sync -> archive, route focus areas, and watch import, all verified.");
