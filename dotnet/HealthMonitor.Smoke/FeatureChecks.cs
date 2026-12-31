using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using HealthMonitor.Core;

/// <summary>Settings, AI, monthly summaries, backup, Hevy, Claude Desktop, USB install, login start and rebuilding, all in a temporary folder with made-up services.</summary>
static class FeatureChecks
{
    private static int _failures;
    private static void Check(string what, bool ok) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) _failures++; }
    private static async Task<string> Fails(Func<Task> action) { try { await action(); return ""; } catch (Exception ex) { return ex.Message; } }

    public static async Task<int> RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("hm-features-").FullName;
        try
        {
            // Many computers write 5,1 for 5.1. Reports and services do not, so run everything as such a computer would.
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Settings(Path.Combine(root, "settings"));
            await Ai(Path.Combine(root, "ai"));
            await Backup(Path.Combine(root, "backup"));
            Csv();
            await Hevy(Path.Combine(root, "hevy"));
            await Claude(Path.Combine(root, "claude"));
            await Usb(Path.Combine(root, "usb"));
            Login(Path.Combine(root, "login"));
            await Rebuild(Path.Combine(root, "rebuild"));
        }
        finally { Directory.Delete(root, recursive: true); }
        Console.WriteLine(_failures == 0 ? "All feature checks passed." : $"{_failures} feature checks failed.");
        return _failures == 0 ? 0 : 1;
    }

    private static void Settings(string folder)
    {
        var old = Directory.CreateDirectory(Path.Combine(folder, "old")).FullName;
        var mine = Path.Combine(folder, "mine");
        Check("no settings at all gives the defaults", AppSettings.Load(mine, old) is { Theme: "dark", Ai: null, BackupEnabled: false, KeepRunning: false });
        File.WriteAllText(Path.Combine(old, "settings.json"), """{"archiveRoot":"/old/GarminData","timeZone":"Africa/Johannesburg","ai":{"endpoint":"https://ai.example/v1/chat/completions","model":"m","keyRef":"MY_KEY"},"hevy":{"keyRef":"HEVY_KEY","csvFolder":"/csv"}}""");
        var first = AppSettings.Load(mine, old);
        Check("the old app's choices are taken over", first is { TimeZone: "Africa/Johannesburg", OldArchiveFolder: "/old/GarminData", Ai.KeyRef: "MY_KEY", HevyKeyRef: "HEVY_KEY", HevyCsvFolder: "/csv" });
        Check("the old archive does not become the new one", first.ArchiveFolder is null);
        first.Ai = null; first.Theme = "light"; first.Save(mine);
        Check("saved settings win from then on", AppSettings.Load(mine, old) is { Ai: null, Theme: "light", TimeZone: "Africa/Johannesburg" });
        File.WriteAllText(Path.Combine(mine, "settings.json"), "{ not json");
        Check("a damaged file is reported, not replaced", Fails(() => { AppSettings.Load(mine, old); return Task.CompletedTask; }).Result.Contains("damaged"));
        File.WriteAllText(Path.Combine(old, "settings.json"), "{ not json");
        Check("a damaged file of the old app is ignored", AppSettings.Load(Path.Combine(folder, "none"), old).Ai is null);

        Check("an address ending in /v1 is completed", AppSettings.CheckAi(" https://ai.example/v1/ ", "m", "MY_KEY").Ai?.Endpoint == "https://ai.example/v1/chat/completions");
        Check("all empty switches AI off", AppSettings.CheckAi("", " ", null) is (null, null));
        Check("http is refused", AppSettings.CheckAi("http://ai.example/v1", "m", "K").Problem is not null);
        Check("an OpenRouter model needs its provider", AppSettings.CheckAi("https://openrouter.ai/api/v1", "gpt", "K").Problem is not null);
        // Assembled here so that no scanner mistakes a made-up key for a real one.
        foreach (var key in new[] { "sk" + "-or-abc123", "AI" + "zaSyExample", Guid.NewGuid().ToString(), new string('A', 41) })
            Check($"a pasted key is refused ({key[..4]}…)", AppSettings.CheckKeyName(key)?.Contains("not saved") == true);
        Check("a variable name is accepted", AppSettings.CheckKeyName("OPENROUTER_API_KEY") is null);
        Check("a relative folder is refused", AppSettings.CheckFolder("some/folder", "The folder") is not null);
    }

    /// <summary>An AI service that gives the same answer to everything and remembers what it was sent.</summary>
    private sealed class FakeAi(string reply, bool rejectJsonMode = false) : HttpMessageHandler
    {
        public List<string> Sent { get; } = [];
        public string? Url { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Url = request.RequestUri!.ToString();
            Sent.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            if (rejectJsonMode && Sent[^1].Contains("response_format")) return new HttpResponseMessage(HttpStatusCode.BadRequest);
            var body = request.Method == HttpMethod.Get ? reply : JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = reply } } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }

    private static async Task Ai(string folder)
    {
        Environment.SetEnvironmentVariable("HM_TEST_AI", "made-up");
        var ai = new AiSettings("https://ai.example/v1/chat/completions", "m", "HM_TEST_AI");
        var archive = new ArchiveStore(folder);
        var month = new DateOnly(2026, 3, 1);
        await archive.SaveAsync(new DateOnly(2026, 3, 4), new DayData { Day = "2026-03-04", Activities = { new Activity { Id = "a", Sport = "running", StartedAt = new DateTimeOffset(2026, 3, 4, 7, 0, 0, TimeSpan.Zero), DurationSeconds = 1800, Track = [new TrackPoint { Lat = 51.4321, Lon = -0.1234, ElapsedSeconds = 0 }] } } });
        Directory.CreateDirectory(folder);
        var note = Path.Combine(folder, "private-name.txt");
        File.WriteAllText(note, "Patient Jane Example\nDate: 2026-03-02\nCholesterol: 5.1 mmol/L\n");
        var report = await archive.ImportMedicalReportAsync(note);

        Check("a report's values are read whatever this computer's number format", report.DataPoints is [{ Value: 5.1 }] && report.ReportDate == new DateOnly(2026, 3, 2));

        var good = new FakeAi($$"""Here you are: {"summary":"Steady running.","suggestions":["Rest more."],"days":["2026-03-04"],"reports":["{{report.Id}}"]}""", rejectJsonMode: true);
        var (made, problem) = await MonthlySummaries.RequestAsync(archive, month, ai, new HttpClient(good));
        Check($"a monthly summary is made {problem}", made is { Summary: "Steady running.", Suggestions: ["Rest more."] } && good.Sent.Count == 2);
        Check("report names, text and routes are not sent", !good.Sent.Any(s => s.Contains("private-name") || s.Contains("Jane") || s.Contains("51.4") || s.Contains("made-up")));
        Check("it is kept and up to date", await MonthlySummaries.LoadAsync(archive, month) is ({ Summary: "Steady running." }, false));
        File.SetLastWriteTimeUtc(Path.Combine(folder, "2026", "03", "04", "data", "day.json"), DateTime.UtcNow.AddMinutes(1));
        Check("new data in the month makes it out of date", await MonthlySummaries.LoadAsync(archive, month) is ({ }, true));
        async Task<string?> Refused(string json) => (await MonthlySummaries.RequestAsync(archive, month, ai, new HttpClient(new FakeAi(json)))).Problem;
        Check("numbers are refused", (await Refused("""{"summary":"Ran 3 times.","suggestions":[],"days":[],"reports":[]}"""))?.Contains("numbers") == true);
        Check("unknown days are refused", (await Refused("""{"summary":"Fine.","suggestions":[],"days":["2026-03-05"],"reports":[]}"""))?.Contains("days") == true);
        Check("unknown reports are refused", (await Refused("""{"summary":"Fine.","suggestions":[],"days":[],"reports":["x"]}"""))?.Contains("report") == true);
        Check("a refused reply leaves the saved one", (await MonthlySummaries.LoadAsync(archive, month)).Summary?.Summary == "Steady running.");
        Check("an empty month asks nothing", (await MonthlySummaries.RequestAsync(archive, new DateOnly(2025, 1, 1), ai, new HttpClient(good))).Problem is not null && good.Sent.Count == 2);
        Check("a missing key is explained", (await MonthlySummaries.RequestAsync(archive, month, ai with { KeyRef = "HM_TEST_NOT_SET" })).Problem?.Contains("HM_TEST_NOT_SET") == true);

        Check("similar words are found, unrelated ones are not", TextSearch.Rank("cholesterol", ["knee scan", "cholest result", "Total cholesterol"], x => x).SequenceEqual(["Total cholesterol", "cholest result"]));
        var list = new FakeAi("""{"data":[{"id":"b/paid","name":"Paid","pricing":{"prompt":"0.1","completion":"0"}},{"id":"a/x:free"},{"id":"c/zero","name":"Zero","pricing":{"prompt":"0","completion":"0"}}]}""");
        var (models, _) = await AiClient.ListModelsAsync(ai.Endpoint, "HM_TEST_AI", new HttpClient(list));
        Check("models are listed, free ones first", models.Select(m => m.Id).SequenceEqual(["a/x:free", "c/zero", "b/paid"]) && list.Url == "https://ai.example/v1/models");
        Check("a web page instead of a list is explained", (await AiClient.ListModelsAsync(ai.Endpoint, null, new HttpClient(new FakeAi("<html>")))).Problem is not null);
    }

    private static async Task Backup(string folder)
    {
        string archive = Path.Combine(folder, "archive"), drive = Path.Combine(folder, "My Drive"), state = Path.Combine(folder, "state.json");
        Directory.CreateDirectory(Path.Combine(archive, "2026", "01")); Directory.CreateDirectory(Path.Combine(drive, "GarminData"));
        void Write(string name, string text) => File.WriteAllText(Path.Combine(archive, name), text);
        Write("2026/01/day.json", "one"); Write("goals.json", "goals"); Write("half.tmp", "x"); Write("hevy-config.json", """{"ApiKey":"made-up"}""");
        File.WriteAllText(Path.Combine(drive, "GarminData", "old.json"), "old app");
        var first = await ArchiveBackup.RunAsync(archive, drive, state, computer: "Mac/one");
        var copy = Path.Combine(drive, "HealthMonitor Backup", "Mac-one");
        Check("the archive is copied to this computer's own folder", first is { Copied: 2, Problems.Count: 0 } && File.ReadAllText(Path.Combine(copy, "2026", "01", "day.json")) == "one");
        Check("the saved Hevy key and half-written files are not copied", Directory.GetFiles(copy, "*", SearchOption.AllDirectories).Length == 2);
        Check("the old app's archive in Drive is not touched", Directory.GetFiles(Path.Combine(drive, "GarminData")).Length == 1);
        Check("a second backup copies nothing", await ArchiveBackup.RunAsync(archive, drive, state, computer: "Mac/one") is { Copied: 0, Unchanged: 2 });
        File.Delete(state);
        Check("nor does one that has to compare the contents", await ArchiveBackup.RunAsync(archive, drive, state, computer: "Mac/one") is { Copied: 0, Unchanged: 2 });
        Write("2026/01/day.json", "two"); File.SetLastWriteTimeUtc(Path.Combine(archive, "2026/01/day.json"), DateTime.UtcNow.AddSeconds(5)); File.Delete(Path.Combine(archive, "goals.json"));
        Check("a change of the same length is copied", await ArchiveBackup.RunAsync(archive, drive, state, computer: "Mac/one") is { Copied: 1 } && File.ReadAllText(Path.Combine(copy, "2026", "01", "day.json")) == "two");
        Check("what is deleted here stays in the backup", File.Exists(Path.Combine(copy, "goals.json")));
        Check("a drive that is not there is an error, not a new folder", (await Fails(() => ArchiveBackup.RunAsync(archive, Path.Combine(folder, "gone"), state))).Contains("not available") && !Directory.Exists(Path.Combine(folder, "gone")));
        Check("a backup inside the archive is refused", (await Fails(() => ArchiveBackup.RunAsync(archive, archive, state))).Contains("inside"));

        var keys = new HevyKeyStore(folder, archive);
        Check("a key kept in the archive is moved out of it", keys.LoadSaved() == "made-up" && !File.Exists(Path.Combine(archive, "hevy-config.json")));
        if (!OperatingSystem.IsWindows()) Check("only you can read the key file", File.GetUnixFileMode(Path.Combine(folder, "hevy-key.json")) == (UnixFileMode.UserRead | UnixFileMode.UserWrite));
        keys.Save("second");
        Check("a new key replaces it", keys.LoadSaved() == "second");
        Environment.SetEnvironmentVariable("HM_TEST_HEVY", "from-variable");
        Check("the variable named in settings wins", await keys.LoadAsync("HM_TEST_HEVY") == "from-variable");
        keys.Forget();
        Check("the key can be forgotten", keys.LoadSaved() is null);
    }

    private const string CsvHead = "title,start_time,end_time,description,exercise_title,superset_id,exercise_notes,set_index,set_type,weight_kg,reps,distance_km,duration_seconds,rpe\n";

    private static void Csv()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Johannesburg");
        string Utc(string text) => HevyCsv.Time(text, zone).ToString("yyyy-MM-dd HH:mm");
        Check("the app's current time format is read", Utc("Nov 17, 2026, 6:19 AM") == "2026-11-17 04:19" && Utc("Nov 17, 2026, 12:00 PM") == "2026-11-17 10:00" && Utc("Nov 17, 2026, 6:19\u202FAM") == "2026-11-17 04:19");
        Check("older time formats are read", Utc("15 Jan 2026, 07:30") == "2026-01-15 05:30" && Utc("2026-01-15 07:30:00") == "2026-01-15 05:30" && Utc("2026-01-15T05:30:00Z") == "2026-01-15 05:30");
        Check("a time that makes no sense is refused", Fails(() => { Utc("soon"); return Task.CompletedTask; }).Result.Contains("soon"));
        Check("quotes, commas and line breaks in fields are kept", HevyCsv.Rows("\uFEFFa,b\r\n\"1,2\",\"say \"\"hi\"\"\nthere\"\r\n\r\n") is [["a", "b"], ["1,2", "say \"hi\"\nthere"]]);
        var read = HevyCsv.Read(CsvHead + """
            "Push","15 Jan 2026, 07:00","15 Jan 2026, 08:00","","Bench",,"slow",0,normal,60,10,,,8
            "Push","15 Jan 2026, 07:00","15 Jan 2026, 08:00","","Bench",,"",1,normal,60,8,,,
            "Push","15 Jan 2026, 07:00","15 Jan 2026, 08:00","","Bench",,"",0,normal,40,12,,,
            "Run","16 Jan 2026, 07:00","16 Jan 2026, 07:30","","Treadmill",,"",0,normal,,,2.5,900,
            """, zone);
        Check("rows become workouts, exercises and sets", read.Count == 2 && read[0].Workout is { Exercises: [{ Sets.Count: 2, Notes: "slow" }, { Sets.Count: 1 }], VolumeKg: 1560 } && read[1].Workout.Exercises[0].Sets[0].DistanceMeters == 2500);
        Check("a file that is not from Hevy is refused", Fails(() => { HevyCsv.Read("a,b\n1,2", zone); return Task.CompletedTask; }).Result.Contains("not a Hevy"));
    }

    private static string ApiWorkout(string id, string title, string start, string end, int reps = 5) =>
        $$"""{"id":"{{id}}","title":"{{title}}","start_time":"{{start}}","end_time":"{{end}}","exercises":[{"index":0,"title":"Squat","notes":"","sets":[{"index":0,"type":"normal","weight_kg":100,"reps":{{reps}}}]}]}""";

    private static async Task Hevy(string folder)
    {
        var replies = new Dictionary<string, string>();
        var asked = new List<string>();
        var port = FreePort();
        using var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/"); server.Start();
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                HttpListenerContext c;
                try { c = await server.GetContextAsync(); } catch (Exception) { return; }
                lock (asked) asked.Add(c.Request.RawUrl!);
                var path = c.Request.Url!.AbsolutePath + "#" + c.Request.QueryString["page"];
                var ok = c.Request.Headers["api-key"] == "made-up";
                c.Response.StatusCode = !ok ? 401 : replies.ContainsKey(path) ? 200 : 404;
                if (ok && replies.TryGetValue(path, out var body)) await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
                c.Response.Close();
            }
        });
        var url = $"http://127.0.0.1:{port}";
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Johannesburg");
        var archive = new ArchiveStore(Path.Combine(folder, "archive"));
        DateOnly monday = new(2026, 2, 2), tuesday = new(2026, 2, 3);
        DateTimeOffset At(DateOnly d, int hour, int minute = 0) => new(d.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);
        await archive.SaveAsync(monday, new DayData { Day = "2026-02-02", Activities =
        {
            new Activity { Id = "watch", Sport = "training", StartedAt = At(monday, 16, 5), DurationSeconds = 3000, AvgHeartRateBpm = 120 },
            new Activity { Id = "ride", Sport = "cycling", StartedAt = At(monday, 16, 0), DurationSeconds = 3600 },
            new Activity { Id = "phone", Sport = "strength_training", StartedAt = At(monday, 6), DurationSeconds = 600, Source = "phone", Workout = new StrengthWorkout { WorkoutId = "p1", Title = "Phone" } },
        } });

        replies["/v1/workouts#1"] = $$"""{"page":1,"page_count":2,"workouts":[{{ApiWorkout("w1", "Legs", "2026-02-02T16:00:00Z", "2026-02-02T17:00:00Z")}}]}""";
        // 23:30 UTC on Monday is Tuesday in Johannesburg.
        replies["/v1/workouts#2"] = $$"""{"page":2,"page_count":2,"workouts":[{{ApiWorkout("w2", "Late", "2026-02-02T23:30:00Z", "2026-02-03T00:10:00Z")}}]}""";
        Check("a wrong key is explained", (await Fails(() => HevySync.SyncAsync(archive, zone, "wrong", baseUrl: url))).Contains("rejected"));
        var first = await HevySync.SyncAsync(archive, zone, "made-up", baseUrl: url);
        var day = await archive.LoadOrCreateAsync(monday);
        Check("the first sync reads every page", first is { Workouts: 2, Problems.Count: 0 } && first.Days.SequenceEqual([monday, tuesday]));
        Check("sets join the watch session they overlap, not the ride", day.Activities.Count == 3 && day.Activities.Single(a => a.Id == "watch") is { AvgHeartRateBpm: 120, Workout.WorkoutId: "w1" });
        Check("the time zone decides the day", (await archive.LoadOrCreateAsync(tuesday)).Activities is [{ Id: "hevy:w2", Source: "hevy" }]);
        Check("the day's summary mentions the sets", (await archive.LoadSummaryAsync(monday))?.Contains("Legs") == true);
        Check("what Hevy sent is kept", archive.BackedUpFiles().Count == 2);

        // w1 edited, w2 moved to Monday morning.
        replies["/v1/workouts/events#1"] = $$"""{"page":1,"page_count":1,"events":[{"type":"updated","workout":{{ApiWorkout("w1", "Legs", "2026-02-02T16:00:00Z", "2026-02-02T17:00:00Z", 9)}}},{"type":"updated","workout":{{ApiWorkout("w2", "Late", "2026-02-02T08:00:00Z", "2026-02-02T08:30:00Z")}}},{"type":"updated","workout":{{ApiWorkout("w1", "Legs", "2026-02-02T16:00:00Z", "2026-02-02T17:00:00Z", 1)}}}]}""";
        await HevySync.SyncAsync(archive, zone, "made-up", baseUrl: url);
        day = await archive.LoadOrCreateAsync(monday);
        Check("the next sync asks only for changes", asked[^1].StartsWith("/v1/workouts/events?since=2"));
        Check("an edited workout is updated, with its newest version", day.Activities.Single(a => a.Id == "watch").Workout!.TotalReps == 9);
        Check("a workout moved to another day is not on both", day.Activities.Any(a => a.Id == "hevy:w2") && (await archive.LoadOrCreateAsync(tuesday)).Activities.Count == 0);
        Check("the same changes again change nothing", (await HevySync.SyncAsync(archive, zone, "made-up", baseUrl: url)).Days.Count == 0);
        replies["/v1/workouts/events#1"] = """{"page":1,"page_count":1,"events":[{"type":"deleted","id":"w1","deleted_at":"2026-02-04T00:00:00Z"},{"type":"deleted","id":"p1"}]}""";
        var gone = await HevySync.SyncAsync(archive, zone, "made-up", baseUrl: url);
        day = await archive.LoadOrCreateAsync(monday);
        Check("a deleted workout goes, the watch session stays", gone.Deleted == 1 && day.Activities.Single(a => a.Id == "watch").Workout is null);
        Check("workouts logged on the phone are never touched", day.Activities.Single(a => a.Id == "phone").Workout?.WorkoutId == "p1");
        replies.Remove("/v1/workouts/events#1");
        Check("no changes is not an error", (await HevySync.SyncAsync(archive, zone, "made-up", baseUrl: url)).Workouts == 0);

        var watched = Directory.CreateDirectory(Path.Combine(folder, "csv")).FullName;
        var file = Path.Combine(watched, "export.csv");
        File.WriteAllText(file, CsvHead + "\"Late\",\"2 Feb 2026, 10:00\",\"2 Feb 2026, 10:30\",\"\",\"Squat\",,\"\",0,normal,100,5,,,\n\"Pull\",\"3 Feb 2026, 18:00\",\"3 Feb 2026, 19:00\",\"\",\"Row\",,\"\",0,normal,50,10,,,\n");
        Check("a file still being written waits", await HevySync.ImportFolderAsync(archive, zone, watched) is null);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-1));
        await HevySync.ImportFolderAsync(archive, zone, watched);
        Check("an export adds what the API did not deliver", (await archive.LoadOrCreateAsync(tuesday)).Activities is [{ Workout.Title: "Pull" }] && (await archive.LoadOrCreateAsync(monday)).Activities.Count(a => a.Workout?.Title == "Late") == 1);
        Check("a file is read once", await HevySync.ImportFolderAsync(archive, zone, watched) is null);
        await File.WriteAllTextAsync(Path.Combine(watched, "other.csv"), "a,b\n1,2"); File.SetLastWriteTimeUtc(Path.Combine(watched, "other.csv"), DateTime.UtcNow.AddMinutes(-1));
        Check("another CSV file is reported once", (await HevySync.ImportFolderAsync(archive, zone, watched))?.Problems.Count == 1 && await HevySync.ImportFolderAsync(archive, zone, watched) is null);
        server.Stop();
    }

    private static int FreePort() { using var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); return ((IPEndPoint)l.LocalEndpoint).Port; }

    private static async Task Claude(string folder)
    {
        var archive = new ArchiveStore(Path.Combine(folder, "archive"));
        for (var i = 1; i <= 10; i++) await archive.SaveAsync(new DateOnly(2026, 4, i), new DayData { Day = $"2026-04-{i:00}", Activities = { new Activity { Id = "secret-id", Sport = "running", StartedAt = new DateTimeOffset(2026, 4, i, 7, 0, 0, TimeSpan.Zero), DurationSeconds = 600, Track = [new TrackPoint { Lat = 51.4321, Lon = -0.1234, ElapsedSeconds = 0 }] } } });
        async Task<string> Ask(string line) => (await ClaudeServer.AnswerAsync(line, () => archive, "1.2.3"))?.ToJsonString() ?? "";
        Task<string> Call(string tool, string arguments) => Ask("""{"id":7,"method":"tools/call","params":{"name":"TOOL","arguments":ARGS}}""".Replace("TOOL", tool).Replace("ARGS", arguments));
        Check("it introduces itself in the version asked for", (await Ask("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26"}}""")) is var hello && hello.Contains("2025-03-26") && hello.Contains("1.2.3"));
        Check("an unknown version gets the newest", (await Ask("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"1999-01-01"}}""")).Contains("2025-06-18"));
        Check("notifications get no reply", await Ask("""{"jsonrpc":"2.0","method":"notifications/initialized"}""") == "");
        Check("broken input is answered with an error", (await Ask("{")).Contains("-32700") && (await Ask("""{"id":1,"method":"nope"}""")).Contains("-32601") && (await Call("nope", "{}")).Contains("-32602"));
        Check("three tools are offered", JsonDocument.Parse(await Ask("""{"id":1,"method":"tools/list"}""")).RootElement.GetProperty("result").GetProperty("tools").GetArrayLength() == 3);
        Check("days are listed", (await Call("list_days", """{"from":"2026-04-08"}""")).Contains("2026-04-10") && !(await Call("list_days", """{"from":"2026-04-08"}""")).Contains("2026-04-07"));
        var days = await Call("get_days", """{"from":"2026-04-01","to":"2026-04-02"}""");
        Check("daily totals are given without routes or ids", days.Contains("running") && !days.Contains("51.4") && !days.Contains("secret-id"));
        Check("a wrong date is explained", (await Call("get_days", """{"from":"../../etc","to":"2026-04-02"}""")).Contains("isError"));
        Check("commentary is saved", !(await Call("save_commentary", """{"day":"2026-04-10","commentary":"Steady.","dates":["2026-04-10","2026-04-03"]}""")).Contains("isError") && (await archive.LoadSummaryAsync(new DateOnly(2026, 4, 10)))!.Contains("Steady."));
        Check("commentary with numbers or older days is refused", (await Call("save_commentary", """{"day":"2026-04-10","commentary":"Ran 5 km.","dates":["2026-04-10"]}""")).Contains("isError") && (await Call("save_commentary", """{"day":"2026-04-10","commentary":"Fine.","dates":["2026-04-02"]}""")).Contains("isError"));
        var output = new StringWriter();
        await ClaudeServer.RunAsync(new StringReader("{\"id\":1,\"method\":\"ping\"}\n\n{\"method\":\"x\"}\n{\"id\":2,\"method\":\"ping\"}\n"), output, () => archive, "1");
        Check("one line in, one line out", output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 2);

        var path = ClaudeServer.BuildExtension(folder, """C:\Program Files\Health "Monitor"\app.exe""", "1.2.3+abc");
        using var zip = ZipFile.OpenRead(path);
        string Entry(string name) => new StreamReader(zip.GetEntry(name)!.Open()).ReadToEnd();
        var manifest = JsonDocument.Parse(Entry("manifest.json")).RootElement;
        Check("the extension describes itself and its tools", manifest.GetProperty("version").GetString() == "1.2.3" && manifest.GetProperty("tools").GetArrayLength() == 3 && zip.GetEntry(manifest.GetProperty("server").GetProperty("entry_point").GetString()!) is not null);
        Check("the program's path is quoted safely", Entry("server/index.js").Contains(@"C:\\Program Files\\Health \u0022Monitor\u0022\\app.exe") && Entry("server/index.js").Contains(ClaudeServer.Argument));
    }

    private static async Task Usb(string folder)
    {
        Directory.CreateDirectory(folder);
        var list = "* daemon started successfully\nList of devices attached\nABC123   device usb:1-1 product:x model:Pixel_8 device:y\nDEF456\tunauthorized\n\n";
        Check("connected phones are read", AndroidUsb.ParseDevices(list) is [{ Serial: "ABC123", State: "device", Model: "Pixel 8" }, { State: "unauthorized", Model: null }]);
        Check("adb's errors are explained", AndroidUsb.Explain("Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: x]").Contains("uninstall") && AndroidUsb.Explain("error: device offline").Contains("disconnected"));
        if (OperatingSystem.IsWindows()) return; // the stand-in for adb is a shell script
        var apk = Path.Combine(folder, "app.apk"); File.WriteAllText(apk, "apk");
        string Adb(string devices, string install)
        {
            var file = Path.Combine(folder, $"adb-{Guid.NewGuid():N}");
            File.WriteAllText(file, $"#!/bin/sh\nif [ \"$1\" = devices ]; then printf 'List of devices attached\\n{devices}'; else echo \"$@\" >> '{folder}/log'; {install}; fi\n");
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return file;
        }
        Check("the app is installed on the phone that is ready", (await AndroidUsb.InstallAsync(apk, Adb(@"ABC device model:Pixel_8\nDEF offline\n", "echo Success"))).Contains("Pixel 8") && File.ReadAllText(Path.Combine(folder, "log")).Trim() == $"-s ABC install -r {apk}");
        Check("no phone is explained", (await Fails(() => AndroidUsb.InstallAsync(apk, Adb("", "true")))).Contains("No phone"));
        Check("a phone that has not agreed is explained", (await Fails(() => AndroidUsb.InstallAsync(apk, Adb(@"A unauthorized\n", "true")))).Contains("Allow"));
        Check("two phones are not guessed between", (await Fails(() => AndroidUsb.InstallAsync(apk, Adb(@"A device\nB device\n", "true")))).Contains("More than one"));
        Check("a refusal with exit code 0 is still a failure", (await Fails(() => AndroidUsb.InstallAsync(apk, Adb(@"A device\n", "echo 'Failure [INSTALL_FAILED_VERSION_DOWNGRADE]'")))).Contains("newer"));
    }

    private static void Login(string home)
    {
        if (OperatingSystem.IsWindows()) return; // would change this computer's registry
        var item = new LoginItem("/Apps/Health & Co/app", home);
        Check("login start is off at first", !item.Enabled);
        item.Set(true); item.Set(true);
        var entry = Directory.GetFiles(home, "*", SearchOption.AllDirectories).Single();
        Check("switching it on writes one entry for the program", item.Enabled && File.ReadAllText(entry).Contains(OperatingSystem.IsMacOS() ? "/Apps/Health &amp; Co/app" : "Exec=\"/Apps/Health & Co/app\" --at-login"));
        item.Set(false); item.Set(false);
        Check("switching it off removes it", !item.Enabled);
    }

    private static async Task Rebuild(string folder)
    {
        var archive = new ArchiveStore(folder);
        // The generator marks its file as a sample, which real data on the same day would replace.
        var fit = SampleFitGenerator.WriteToTempFile();
        var watch = Directory.CreateDirectory(Path.Combine(folder + "-watch", "Activity")).FullName;
        var file = Path.Combine(watch, "run.fit"); File.Move(fit, file);
        await WatchImporter.ImportAsync([file], archive, TimeZoneInfo.Utc, null);
        var day = archive.ListDays().Single();
        var full = await archive.LoadOrCreateAsync(day);
        Check("nothing new is found in files that were read completely", await ArchiveRebuild.RunAsync(archive, TimeZoneInfo.Utc) is { Files: 1, Updated.Count: 0, Problems.Count: 0 });
        // As an older version would have left it: no readings, no route, and sets attached since.
        var a = full.Activities[0];
        await archive.SaveAsync(day, new DayData { Day = full.Day, Sources = full.Sources, Activities = { new Activity { Id = a.Id, Sport = a.Sport, StartedAt = a.StartedAt, DurationSeconds = a.DurationSeconds, SourceHash = a.SourceHash, Workout = new StrengthWorkout { WorkoutId = "w", Title = "Kept" } } } });
        var result = await ArchiveRebuild.RunAsync(archive, TimeZoneInfo.Utc);
        var now = await archive.LoadOrCreateAsync(day);
        Check("readings and routes an older version missed are added", result.Updated.SequenceEqual([day]) && now.Health.Count == full.Health.Count && now.Activities is [{ Workout.Title: "Kept" }] && now.Activities[0].Track?.Count == a.Track?.Count);
        // A zone a day apart must not copy the same readings onto the next day.
        await ArchiveRebuild.RunAsync(archive, TimeZoneInfo.CreateCustomTimeZone("far", TimeSpan.FromHours(14), "far", "far"));
        Check("a changed time zone does not list anything twice", archive.ListDays().ToList() is var days && (await Task.WhenAll(days.Select(d => archive.LoadOrCreateAsync(d)))).Sum(d => d.Activities.Count) == 1);
    }
}
