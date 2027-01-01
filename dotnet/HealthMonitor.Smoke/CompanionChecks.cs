using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HealthMonitor.Core;

/// <summary>Self-checks for phone pairing, tokens and discovery: <c>dotnet run --project HealthMonitor.Smoke -- companion</c>.</summary>
static class CompanionChecks
{
    private static int _failed, _passed;
    private static void Eq<T>(T actual, T expected, string name)
    {
        if (EqualityComparer<T>.Default.Equals(actual, expected)) { _passed++; return; }
        _failed++; Console.WriteLine($"FAIL {name}\n  expected {expected}\n  actual   {actual}");
    }

    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    public static async Task<int> RunAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "hm-companion-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var state = Path.Combine(folder, "companion.json");
        var clock = new FakeClock(DateTimeOffset.Parse("2026-12-28T10:00:00Z"));
        var archive = new ArchiveStore(Path.Combine(folder, "archive"));
        const int port = 47392, discovery = 47393;
        var server = new CompanionServer(archive, port, state, discovery, clock);
        PhoneSync.Register(server, archive, () => Task.FromResult(TimeZoneInfo.Utc), () => clock.Now);
        try
        {
            server.Start();
            await Task.Delay(300);
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            async Task<(int Status, JsonElement Body)> Send(HttpMethod method, string path, string? json = null, string? token = null, string? contentType = "application/json")
            {
                using var request = new HttpRequestMessage(method, path);
                if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, contentType ?? "text/plain");
                if (token is not null) request.Headers.Authorization = new("Bearer", token);
                using var response = await http.SendAsync(request);
                var text = await response.Content.ReadAsStringAsync();
                return ((int)response.StatusCode, text.Length > 0 ? JsonDocument.Parse(text).RootElement.Clone() : default);
            }
            string Error(JsonElement b) => b.TryGetProperty("error", out var e) ? e.GetString() ?? "" : "";

            // Anyone can ask who is there; nobody can do more without pairing.
            var hello = await Send(HttpMethod.Get, "v1/hello");
            Eq(hello.Status, 200, "hello answers without pairing");
            Eq(hello.Body.GetProperty("app").GetString(), "HealthMonitor", "hello names the app");
            Eq(hello.Body.GetProperty("serverId").GetString(), server.ServerId, "hello carries the server id");
            Eq(hello.Body.GetProperty("pairing").GetBoolean(), false, "hello says no pairing is open");
            Eq((await Send(HttpMethod.Get, "v1/status")).Status, 401, "status needs a token");
            Eq((await Send(HttpMethod.Post, "v1/sync", "[]")).Status, 401, "sync needs a token");

            // Pairing
            Eq((await Send(HttpMethod.Post, "v1/pair", """{"code":"123456"}""")).Status, 403, "pairing with none open is refused");
            var offer = server.StartPairing();
            Eq(offer.Code.Length == 6 && offer.Code.All(char.IsDigit), true, "the code is six digits");
            Eq(offer.ExpiresAt, clock.Now.AddMinutes(5), "the code lasts five minutes");
            Eq((await Send(HttpMethod.Get, "v1/hello")).Body.GetProperty("pairing").GetBoolean(), true, "hello says pairing is open");
            var wrong = offer.Code == "000000" ? "111111" : "000000";
            var miss = await Send(HttpMethod.Post, "v1/pair", $$"""{"code":"{{wrong}}"}""");
            Eq(miss.Status, 403, "a wrong code is refused");
            Eq(Error(miss.Body).Contains("not right"), true, "and says so");
            Eq((await Send(HttpMethod.Post, "v1/pair", "{}", contentType: "text/plain")).Status, 415, "pairing needs JSON");
            var good = await Send(HttpMethod.Post, "v1/pair", $$"""{"code":"{{offer.Code}}","deviceName":"Pixel 8"}""");
            Eq(good.Status, 200, "the right code pairs");
            var token = good.Body.GetProperty("token").GetString()!;
            Eq(token.Length >= 40, true, "the token is long");
            Eq(good.Body.GetProperty("serverId").GetString(), server.ServerId, "pairing returns the server id");
            Eq(server.ActivePairing is null, true, "a code works once");
            Eq((await Send(HttpMethod.Post, "v1/pair", $$"""{"code":"{{offer.Code}}"}""")).Status, 403, "reusing the code is refused");
            Eq(server.Devices.Count, 1, "the phone is listed");
            Eq(server.Devices[0].Name, "Pixel 8", "with the name it gave");

            // Five wrong guesses close the pairing, even for the right code afterwards.
            var second = server.StartPairing();
            for (var i = 0; i < 5; i++) await Send(HttpMethod.Post, "v1/pair", $$"""{"code":"{{(second.Code == "000000" ? "111111" : "000000")}}"}""");
            Eq(server.ActivePairing is null, true, "five wrong codes end the pairing");
            Eq((await Send(HttpMethod.Post, "v1/pair", $$"""{"code":"{{second.Code}}"}""")).Status, 403, "the right code no longer works");
            var third = server.StartPairing();
            clock.Now = clock.Now.AddMinutes(6);
            Eq(server.ActivePairing is null, true, "a code runs out after five minutes");
            Eq((await Send(HttpMethod.Post, "v1/pair", $$"""{"code":"{{third.Code}}"}""")).Status, 403, "an expired code is refused");

            // Tokens
            var status = await Send(HttpMethod.Get, "v1/status", token: token);
            Eq(status.Status, 200, "status works with the token");
            Eq(status.Body.GetProperty("deviceName").GetString(), "Pixel 8", "status names the phone");
            Eq((await Send(HttpMethod.Get, "v1/status", token: token + "x")).Status, 401, "a changed token is refused");
            Eq((await Send(HttpMethod.Get, "v1/status", token: "short")).Status, 401, "a short token is refused");
            Eq((await Send(HttpMethod.Get, "v1/nothing", token: token)).Status, 404, "unknown routes are 404");
            var sync = await Send(HttpMethod.Post, "v1/sync", """[{"id":"a1","kind":"workout","loggedAt":"2026-12-27T18:30:00Z","title":"Legs"}]""", token);
            Eq(sync.Status, 200, "sync works with the token");
            Eq((await archive.LoadOrCreateAsync(new DateOnly(2026, 12, 27))).CompanionEntries.Single().Device, "Pixel 8", "an entry without a device is credited to the phone");
            Eq((await Send(HttpMethod.Post, "v1/sync", "not json", token)).Status, 400, "malformed JSON is a 400");

            // Sleep from Health Connect
            string Night(string id, string start, string end, string stages = "") => $$"""{"sessions":[{"id":"{{id}}","startedAt":"{{start}}","endedAt":"{{end}}","stages":[{{stages}}]}]}""";
            const string stagesJson = """{"stage":"light","startedAt":"2026-12-27T22:30:00Z","endedAt":"2026-12-28T01:30:00Z"},{"stage":"deep","startedAt":"2026-12-28T01:30:00Z","endedAt":"2026-12-28T03:00:00Z"},{"stage":"rem","startedAt":"2026-12-28T03:00:00Z","endedAt":"2026-12-28T04:00:00Z"},{"stage":"awake","startedAt":"2026-12-28T04:00:00Z","endedAt":"2026-12-28T04:20:00Z"},{"stage":"light","startedAt":"2026-12-28T04:20:00Z","endedAt":"2026-12-28T06:30:00Z"}""";
            var slept = await Send(HttpMethod.Post, "v1/sleep", Night("hc-1", "2026-12-27T22:30:00Z", "2026-12-28T06:30:00Z", stagesJson), token);
            Eq(slept.Status, 200, "sleep is accepted");
            Eq(slept.Body.GetProperty("results")[0].GetProperty("result").GetString(), "created", "and created");
            var day = await archive.LoadOrCreateAsync(new DateOnly(2026, 12, 28));
            Eq(day.Sleep.Count, 1, "sleep is kept on the day it ended");
            Eq(day.Sleep[0].Asleep, TimeSpan.FromHours(7) + TimeSpan.FromMinutes(40), "time asleep leaves out the awake stage");
            Eq(day.Sleep[0].In("deep"), TimeSpan.FromMinutes(90), "deep sleep is totalled");
            Eq(day.Sleep[0].Device, "Pixel 8", "and credited to the phone");
            Eq((await Send(HttpMethod.Post, "v1/sleep", Night("hc-1", "2026-12-27T22:30:00Z", "2026-12-28T06:30:00Z", stagesJson), token)).Body.GetProperty("results")[0].GetProperty("result").GetString(), "unchanged", "sending it again changes nothing");
            Eq((await Send(HttpMethod.Post, "v1/sleep", Night("hc-1", "2026-12-27T22:30:00Z", "2026-12-28T07:00:00Z"), token)).Body.GetProperty("results")[0].GetProperty("result").GetString(), "updated", "a corrected night replaces the old one");
            Eq((await archive.LoadOrCreateAsync(new DateOnly(2026, 12, 28))).Sleep.Count, 1, "without duplicating it");
            var badSleep = await Send(HttpMethod.Post, "v1/sleep", Night("hc-2", "2026-12-28T06:30:00Z", "2026-12-27T22:30:00Z"), token);
            Eq(badSleep.Status, 200, "a bad night does not fail the whole sync");
            Eq(badSleep.Body.GetProperty("results")[0].TryGetProperty("error", out _), true, "it is reported against its own id");
            Eq((await Send(HttpMethod.Post, "v1/sleep", Night("hc-3", "2026-12-27T22:00:00Z", "2026-12-28T06:00:00Z", """{"stage":"mystery","startedAt":"2026-12-27T22:00:00Z","endedAt":"2026-12-27T23:00:00Z"}"""), token)).Body.GetProperty("results")[0].TryGetProperty("error", out _), true, "an unknown stage is refused");
            var wide = await Send(HttpMethod.Post, "v1/sleep", Night("hc-4", "2026-12-26T22:00:00Z", "2026-12-27T06:00:00Z", """{"stage":"deep","startedAt":"2026-12-26T20:00:00Z","endedAt":"2026-12-27T09:00:00Z"}"""), token);
            Eq((await archive.LoadOrCreateAsync(new DateOnly(2026, 12, 27))).Sleep.Single().Asleep, TimeSpan.FromHours(8), "a stage outside the night is clipped to it");
            Eq((await Send(HttpMethod.Post, "v1/sleep", "{}", token)).Status, 400, "a missing list is a 400");
            Eq((await Send(HttpMethod.Post, "v1/sleep", Night("hc-5", "2026-12-27T22:00:00Z", "2026-12-28T06:00:00Z"))).Status, 401, "sleep needs a token");

            // Gym workouts
            const string workoutId = "0a1b2c3d-1111-4222-8333-444455556666";
            string Workout(string id, string extra = "") => $$"""{"workouts":[{"schemaVersion":1,"id":"{{id}}","name":"Push day","startedAt":"2026-12-27T17:00:00Z","endedAt":"2026-12-27T18:00:00Z","exercises":[{"name":"Bench press","muscle":"chest","sets":[{"kind":"warmup","weightKg":40,"reps":10},{"kind":"normal","weightKg":60,"reps":8},{"kind":"normal","weightKg":60,"reps":8}]}]{{extra}}}]}""";
            var lifted = await Send(HttpMethod.Post, "v1/workouts", Workout(workoutId), token);
            Eq(lifted.Body.GetProperty("results")[0].GetProperty("result").GetString(), "created", "a workout is created");
            var lifts = (await archive.LoadOrCreateAsync(new DateOnly(2026, 12, 27))).Activities.Single(a => a.Id == workoutId);
            Eq(lifts.Workout!.Title, "Push day", "with its name");
            Eq(lifts.Workout.TotalSets, 3, "its sets");
            Eq(lifts.DurationSeconds, 3600.0, "and how long it lasted");
            Eq((await Send(HttpMethod.Post, "v1/workouts", Workout(workoutId), token)).Body.GetProperty("results")[0].GetProperty("result").GetString(), "unchanged", "the same workout twice is kept once");
            Eq((await Send(HttpMethod.Post, "v1/workouts", Workout("not-a-uuid"), token)).Body.GetProperty("results")[0].GetProperty("error").GetString()!.Contains("UUID"), true, "a bad id is refused with a reason");

            // Food and drink
            const string foodId = "9a1b2c3d-1111-4222-8333-444455556666";
            string Food(string id, string volume = "250") => $$"""{"entries":[{"schemaVersion":1,"id":"{{id}}","name":"Water","category":"drink","loggedAt":"2026-12-28T08:00:00Z","volumeMl":{{volume}}}]}""";
            Eq((await Send(HttpMethod.Post, "v1/nutrition", Food(foodId), token)).Body.GetProperty("results")[0].GetProperty("result").GetString(), "created", "a drink is created");
            Eq((await archive.LoadOrCreateAsync(new DateOnly(2026, 12, 28))).CompanionEntries.Single(e => e.Id == foodId).Title, "Water, 250 ml", "and titled with its amount");
            Eq((await Send(HttpMethod.Post, "v1/nutrition", Food(foodId), token)).Body.GetProperty("results")[0].GetProperty("result").GetString(), "unchanged", "the same drink twice is kept once");
            Eq((await Send(HttpMethod.Post, "v1/nutrition", Food("8a1b2c3d-1111-4222-8333-444455556666", "99999"), token)).Body.GetProperty("results")[0].TryGetProperty("error", out _), true, "an absurd volume is refused");

            const string calId = "7a1b2c3d-1111-4222-8333-444455556666";
            var withKcal = await Send(HttpMethod.Post, "v1/nutrition", $$"""{"entries":[{"schemaVersion":1,"id":"{{calId}}","name":"Chicken breast","category":"food","loggedAt":"2026-12-28T12:00:00Z","quantity":"1 breast","calories":165}]}""", token);
            Eq(withKcal.Body.GetProperty("results")[0].GetProperty("result").GetString(), "created", "food with calories is accepted");
            var kcalEntry = (await archive.LoadOrCreateAsync(new DateOnly(2026, 12, 28))).CompanionEntries.Single(e => e.Id == calId);
            Eq(kcalEntry.Calories, 165.0, "its calories are kept");
            Eq(kcalEntry.Category, "food", "with its category");
            Eq((await archive.LoadOrCreateAsync(new DateOnly(2026, 12, 28))).CompanionEntries.Single(e => e.Id == foodId).Calories, null, "an entry with no calories stays unknown, not zero");
            Eq((await Send(HttpMethod.Post, "v1/nutrition", $$"""{"entries":[{"schemaVersion":1,"id":"6a1b2c3d-1111-4222-8333-444455556666","name":"Cake","category":"food","loggedAt":"2026-12-28T12:00:00Z","calories":-5}]}""", token)).Body.GetProperty("results")[0].TryGetProperty("error", out _), true, "negative calories are refused");

            // Corrections and deletions made on the phone
            var gymDay = new DateOnly(2026, 12, 27); var foodDay = new DateOnly(2026, 12, 28);
            string Result(JsonElement b, int i = 0) => b.GetProperty("results")[i].TryGetProperty("result", out var r) ? r.GetString()! : "error";
            await archive.RefreshSummaryAsync(gymDay);
            Eq((await archive.LoadSummaryAsync(gymDay))!.Contains("Push day"), true, "the day's summary names the workout");
            Eq(Result((await Send(HttpMethod.Post, "v1/workouts", Workout(workoutId).Replace("Push day", "Chest day").Replace("\"weightKg\":60", "\"weightKg\":65"), token)).Body), "updated", "a corrected workout replaces the old one");
            var corrected = (await archive.LoadOrCreateAsync(gymDay)).Activities.Single(a => a.Id == workoutId);
            Eq(corrected.Workout!.Title, "Chest day", "with its new name");
            Eq(corrected.Workout.Exercises[0].Sets[1].WeightKg, 65.0, "and its new weights");
            Eq((await archive.LoadSummaryAsync(gymDay))!.Contains("Chest day"), true, "and the summary follows");
            const string hevyId = "5a1b2c3d-1111-4222-8333-444455556666";
            await archive.UpdateDayAsync(gymDay, d => { d.Activities.Add(new Activity { Id = hevyId, Sport = "running", StartedAt = DateTimeOffset.Parse("2026-12-27T09:00:00Z"), DurationSeconds = 60, Source = "watch" }); return true; });
            string Gone(string kind, string id, string at) => $$"""{"deletions":[{"kind":"{{kind}}","id":"{{id}}","at":"{{at}}"}]}""";
            Eq((await Send(HttpMethod.Post, "v1/deletions", Gone("workout", workoutId, "2026-12-27T17:00:00Z"))).Status, 401, "deleting needs a token");
            Eq(Result((await Send(HttpMethod.Post, "v1/deletions", Gone("nutrition", workoutId, "2026-12-27T17:00:00Z"), token)).Body), "missing", "a workout is not removed as food");
            Eq(Result((await Send(HttpMethod.Post, "v1/deletions", Gone("workout", workoutId, "2026-12-27T17:00:00Z"), token)).Body), "deleted", "a workout deleted on the phone is removed");
            Eq((await archive.LoadOrCreateAsync(gymDay)).Activities.Any(a => a.Id == workoutId), false, "from its day");
            Eq((await archive.LoadSummaryAsync(gymDay))!.Contains("Chest day"), false, "and from the summary");
            Eq(Result((await Send(HttpMethod.Post, "v1/deletions", Gone("workout", workoutId, "2026-12-27T17:00:00Z"), token)).Body), "missing", "deleting it again is harmless");
            Eq(Result((await Send(HttpMethod.Post, "v1/deletions", Gone("workout", hevyId, "2026-12-27T09:00:00Z"), token)).Body), "missing", "a phone cannot delete what the watch recorded");
            Eq((await archive.LoadOrCreateAsync(gymDay)).Activities.Any(a => a.Id == hevyId), true, "so it stays");
            Eq(Result((await Send(HttpMethod.Post, "v1/deletions", Gone("nutrition", calId, "2026-12-29T00:30:00Z"), token)).Body), "deleted", "food is found a day away, after a time zone change");
            Eq((await archive.LoadOrCreateAsync(foodDay)).CompanionEntries.Any(e => e.Id == foodId), true, "other food that day is kept");
            Eq(Result((await Send(HttpMethod.Post, "v1/deletions", Gone("sleep", foodId, "2026-12-28T08:00:00Z"), token)).Body), "error", "an unknown kind is refused");
            Eq(Result((await Send(HttpMethod.Post, "v1/deletions", Gone("nutrition", foodId, "yesterday"), token)).Body), "error", "a bad time is refused");

            // The quick-add list
            var library = await Send(HttpMethod.Get, "v1/nutrition-library", token: token);
            Eq(library.Status, 200, "the food list is served");
            Eq(library.Body.GetProperty("presets").GetArrayLength() >= 1 && library.Body.GetProperty("presets")[0].GetProperty("name").GetString() == "Water", true, "with the standard drinks");
            await File.WriteAllTextAsync(Path.Combine(archive.ArchiveRoot, "nutrition-library.json"), """{"presets":[{"id":"tea","name":"Tea","category":"drink","servings":[{"label":"Cup","volumeMl":200}]}],"mealTemplates":[]}""");
            Eq((await Send(HttpMethod.Get, "v1/nutrition-library", token: token)).Body.GetProperty("presets")[0].GetProperty("name").GetString(), "Tea", "a list saved in the archive folder replaces them");
            var mine = PhoneSync.LoadLibrary(archive);
            mine.Presets.Add(new PhoneSync.Preset { Id = PhoneSync.NewPresetId("Rooibos Tea!", mine.Presets), Name = "Rooibos Tea!", Category = "drink", Servings = [new PhoneSync.Serving { Label = "Cup", VolumeMl = 250 }] });
            PhoneSync.SaveLibrary(archive, mine);
            var served = (await Send(HttpMethod.Get, "v1/nutrition-library", token: token)).Body.GetProperty("presets");
            Eq(served.GetArrayLength(), 2, "a food added on the computer is served to the phone");
            Eq(served[1].GetProperty("id").GetString(), "rooibos-tea", "with a tidy id");
            Eq(served[1].GetProperty("servings")[0].GetProperty("volumeMl").GetInt32(), 250, "and its serving size, in the field names the phone reads");
            var food = PhoneSync.LoadLibrary(archive);
            food.Presets.Add(new PhoneSync.Preset { Id = "chicken-breast", Name = "Chicken breast", Category = "food", Servings = [new PhoneSync.Serving { Label = "1 breast" }] });
            food.MealTemplates.Add(new PhoneSync.MealCombo { Id = "mixed-salad", Name = "Mixed salad", Items = [new PhoneSync.MealItem { Name = "Mushrooms" }, new PhoneSync.MealItem { Name = "Lettuce" }] });
            PhoneSync.SaveLibrary(archive, food);
            var foodBody = (await Send(HttpMethod.Get, "v1/nutrition-library", token: token)).Body;
            Eq(foodBody.GetProperty("presets")[2].GetProperty("servings")[0].TryGetProperty("volumeMl", out _), false, "a food serving has no volume field");
            Eq(foodBody.GetProperty("presets")[2].GetProperty("servings")[0].GetProperty("label").GetString(), "1 breast", "just its label");
            Eq(foodBody.GetProperty("mealTemplates")[0].GetProperty("items")[1].GetProperty("name").GetString(), "Lettuce", "meal combos are served with their items");
            Eq(PhoneSync.NewPresetId("Tea", mine.Presets.Append(new PhoneSync.Preset { Id = "tea" })), "tea-2", "a repeated name gets a different id");
            Eq((await Send(HttpMethod.Get, "v1/nutrition-library")).Status, 401, "the list needs a token");

            // Routes added by other features are for paired phones only
            server.MapPost("/v1/echo", (device, body) => Task.FromResult<object>(new { from = device.Name, got = body.GetProperty("x").GetInt32() }));
            Eq((await Send(HttpMethod.Post, "v1/echo", """{"x":7}""")).Status, 401, "a mapped route needs a token");
            var echo = await Send(HttpMethod.Post, "v1/echo", """{"x":7}""", token);
            Eq(echo.Body.GetProperty("got").GetInt32() == 7 && echo.Body.GetProperty("from").GetString() == "Pixel 8", true, "a mapped route receives the phone and the body");

            // What is stored
            var saved = await File.ReadAllTextAsync(state);
            Eq(saved.Contains(token), false, "the token itself is never written to disk");
            Eq(saved.Contains("TokenHash"), true, "only its hash is");
            Eq(File.Exists(Path.Combine(folder, "archive", "companion.json")), false, "and not inside the archive folder");
            if (!OperatingSystem.IsWindows()) Eq(File.GetUnixFileMode(state), UnixFileMode.UserRead | UnixFileMode.UserWrite, "the file is private to you");

            // Remembered across a restart, forgotten on removal
            server.Stop();
            using var restarted = new CompanionServer(archive, port, state, 0, clock);
            restarted.Start();
            await Task.Delay(300);
            Eq((await Send(HttpMethod.Get, "v1/status", token: token)).Status, 200, "a paired phone is still paired after a restart");
            Eq(restarted.ServerId, server.ServerId, "the server id is stable");
            Eq(restarted.RemoveDevice(restarted.Devices[0].Id), true, "a phone can be removed");
            Eq((await Send(HttpMethod.Get, "v1/status", token: token)).Status, 401, "and is then refused");
            restarted.Stop();

            // Discovery
            server.Start();
            await Task.Delay(300);
            using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var message = Encoding.UTF8.GetBytes(CompanionServer.DiscoveryMessage);
            await probe.SendAsync(message, new IPEndPoint(IPAddress.Loopback, discovery));
            var reply = await probe.ReceiveAsync(new CancellationTokenSource(3000).Token);
            var found = JsonDocument.Parse(reply.Buffer).RootElement;
            Eq(found.GetProperty("app").GetString(), "HealthMonitor", "discovery answers with the app name");
            Eq(found.GetProperty("port").GetInt32(), port, "and the port");
            Eq(found.GetProperty("serverId").GetString(), server.ServerId, "and the server id");
            Eq(CompanionServer.SameSubnet(IPAddress.Parse("192.168.1.50"), new LanInterface("wlan0", IPAddress.Parse("192.168.1.20"), IPAddress.Parse("255.255.255.0"))), true, "same subnet is recognised");
            Eq(CompanionServer.SameSubnet(IPAddress.Parse("192.168.2.50"), new LanInterface("wlan0", IPAddress.Parse("192.168.1.20"), IPAddress.Parse("255.255.255.0"))), false, "another subnet is not");
        }
        finally
        {
            server.Stop();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        Console.WriteLine($"companion checks: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}
