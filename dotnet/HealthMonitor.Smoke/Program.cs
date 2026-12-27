// End-to-end smoke test for the PoC: synthesize a minimal FIT file (so this runs without a real
// Garmin device), decode it, import a companion-app entry over HTTP, then prove the
// import -> day-list -> day-detail flow by reading back what the archive store sees.
using HealthMonitor.Core;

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
var server = new CompanionServer(archive, port: 47391);
server.Start();
await Task.Delay(200);
using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/") };
var syncPayload = $$"""
[{"id":"w1","kind":"workout","loggedAt":"{{day.ToDateTime(new TimeOnly(18, 30)):yyyy-MM-ddTHH:mm:ssZ}}","title":"Evening lifting session","device":"Pixel 8"}]
""";
var resp = await http.PostAsync("v1/sync", new StringContent(syncPayload, System.Text.Encoding.UTF8, "application/json"));
Console.WriteLine($"Companion sync POST -> {(int)resp.StatusCode} {await resp.Content.ReadAsStringAsync()}");
server.Stop();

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

Console.WriteLine();
Console.WriteLine("SMOKE TEST PASSED: FIT import -> archive day-list -> day-detail, and companion HTTP sync -> archive, all verified.");
