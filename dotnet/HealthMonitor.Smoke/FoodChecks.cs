using System.Net;
using System.Text.Json;
using HealthMonitor.Core;

/// <summary>Self-checks for the food list, looking foods up, AI answers and the day's totals: <c>-- food</c>.</summary>
static class FoodChecks
{
    private static int _failed, _passed;
    private static void Eq<T>(T actual, T expected, string name)
    {
        if (EqualityComparer<T>.Default.Equals(actual, expected)) { _passed++; return; }
        _failed++; Console.WriteLine($"FAIL {name}\n  expected {expected}\n  actual   {actual}");
    }
    private static void True(bool ok, string name, object? detail = null) { if (ok) { _passed++; return; } _failed++; Console.WriteLine($"FAIL {name} {detail}"); }

    private sealed class FakeAi(string reply) : HttpMessageHandler
    {
        public List<string> Sent { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent.Add(await request.Content!.ReadAsStringAsync(ct));
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = reply } } } })) };
        }
    }

    public static async Task<int> RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hm-food-" + Guid.NewGuid().ToString("N"));
        try
        {
            var list = FoodList.Load(root);
            Shipped(list);
            Lookup(list);
            Amounts();
            Mine(root);
            await Ai(FoodList.Load(Path.Combine(root, "ai")));
            Log();
            await Stored(new ArchiveStore(Path.Combine(root, "archive")));
            await Changes(Path.Combine(root, "changes"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        Console.WriteLine($"food checks: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>The app redraws only what changed, so a change must never go unnoticed, and no change must look like none.</summary>
    private static async Task Changes(string folder)
    {
        var (here, elsewhere) = (new ArchiveStore(folder), new ArchiveStore(folder)); // the phone's or Claude's changes come from outside
        var (monday, tuesday) = (new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 3));
        CompanionEntry Entry(string id, int kcal) => new() { Id = id, Kind = "nutrition", Title = "Made-up food", LoggedAt = new DateTimeOffset(2026, 3, 2, 12, 0, 0, TimeSpan.Zero), Calories = kcal };
        await here.AddCompanionEntryAsync(tuesday, Entry("b", 200));
        await here.AddCompanionEntryAsync(monday, Entry("a", 100));
        var first = await here.LoadAllDaysAsync();
        Eq(string.Join(",", first.Select(d => d.Day)), "2026-03-02,2026-03-03", "every day is read, oldest first");
        var stamp = await here.StampAsync();
        Eq(await here.StampAsync(), stamp, "nothing changed: nothing to redraw");
        var again = await here.LoadAllDaysAsync();
        True(ReferenceEquals(first[0], again[0]) && ReferenceEquals(first[1], again[1]), "and no file is read twice");

        var day = here.DayStamp(monday);
        await elsewhere.AddCompanionEntryAsync(monday, Entry("c", 300));
        True(await here.StampAsync() != stamp && here.DayStamp(monday) != day, "a change made outside the app is noticed");
        var changed = await here.LoadAllDaysAsync();
        Eq((changed[0].CompanionEntries.Count, ReferenceEquals(changed[1], first[1])), (2, true), "and only that day is read again");

        stamp = await here.StampAsync();
        await here.UpdateDayAsync(monday, d => { d.CompanionEntries[0] = Entry("a", 150); return true; }); // the same length as before
        True(await here.StampAsync() != stamp, "a change of the same length is noticed");
        Eq((await here.LoadAllDaysAsync())[0].CompanionEntries[0].Calories, 150, "and read");

        foreach (var (what, change) in new (string, Func<Task>)[] { ("a journal", () => elsewhere.SaveJournalAsync(monday, "Made-up words", new JournalMeta())), ("a summary", () => elsewhere.SaveSummaryAsync(tuesday, "Made-up summary")), ("a goal", () => elsewhere.SaveStepsGoalAsync(4321)), ("a new day", () => elsewhere.AddCompanionEntryAsync(new(2026, 3, 4), Entry("d", 1))) })
        {
            stamp = await here.StampAsync();
            await change();
            True(await here.StampAsync() != stamp, $"{what} changed outside the app is noticed");
        }
        Directory.Delete(Path.Combine(folder, "2026", "03", "04"), recursive: true);
        Eq((await here.LoadAllDaysAsync()).Count, 2, "a day that was removed is gone");
    }

    private static string First(FoodList list, string text, string? shop = null) => list.Search(text, shop).FirstOrDefault()?.Name ?? "(none)";

    /// <summary>The files that ship with the app are whole and plausible.</summary>
    private static void Shipped(FoodList list)
    {
        True(File.Exists(Path.Combine(FoodList.BundledFolder, "README.md")), "the sources and licences ship beside the lists");
        var ids = new HashSet<string>(); var lines = 0;
        foreach (var file in new[] { "basics.tsv", "products.tsv" })
            foreach (var line in File.ReadLines(Path.Combine(FoodList.BundledFolder, file)).Skip(1))
            {
                lines++;
                var c = line.Split('\t');
                if (c.Length != 11 || !ids.Add(c[0])) { True(false, $"{file}: 11 columns and an id of its own", line); continue; }
                double N(int i) => double.Parse(c[i], System.Globalization.CultureInfo.InvariantCulture);
                if (N(5) is < 0 or > 905 || N(6) + N(7) + N(8) > 106) True(false, $"{file}: possible amounts", line);
            }
        Eq(list.Count, lines, "every line is read");
        True(list.Count > 2000, "the list has thousands of foods", list.Count);
        foreach (var shop in FoodList.Shops) True(list.Search("chicken", shop).Concat(list.Search("milk", shop)).Concat(list.Search("cheese", shop)).Any(), $"{shop} has products");
    }

    private static void Lookup(FoodList list)
    {
        foreach (var (typed, found) in new[] { ("brown bread", "Brown bread"), ("egg", "Egg, boiled"), ("pap and wors", "Pap and wors"), ("bunny", "Bunny chow, quarter, beef"), ("amasi", "Amasi"), ("maas", "Amasi"),
                     ("coke", "Cola"), ("avo", "Avocado"), ("rooibos", "Rooibos tea"), ("naartjies", "Naartjie"), ("slap chips", "Hot chips"), ("biltong", "Biltong, lean"), ("magwinya", "Vetkoek, plain"), ("umngqusho", "Samp and beans"), ("banana", "Banana"), ("water", "Water"), ("rice", "White rice, cooked"), ("boerewors", "Boerewors, cooked"), ("wors", "Boerewors, cooked"), ("chicken breast", "Chicken breast, grilled"), ("toast", "Toast with avocado"), ("spag bol", "Spaghetti bolognaise") })
            Eq(First(list, typed), found, $"\"{typed}\" finds");
        foreach (var (typed, found) in new[] { ("air fried chicken", "air fried"), ("air fryer chicken", "air fried"), ("airfryer chips", "air fried"), ("air fried chips", "Chips, air fried"), ("chicken quarter", "Chicken quarter"), ("crumbed chicken", "crumbed"), ("chicken schnitzel", "schnitzel"), ("chicken wrap", "Chicken wrap"), ("samoosa", "Samoosa"), ("steak pie", "Steak pie"), ("t-bone", "T-bone steak"), ("shawarma", "Shawarma") })
            True(First(list, typed).Contains(found, StringComparison.OrdinalIgnoreCase), $"\"{typed}\" finds a cooked food", First(list, typed));
        True(list.Search("chicken quarter").First().Kcal is > 150 and < 300, "a chicken quarter has a believable energy");
        True(list.Search("avoc").Any(f => f.Name == "Avocado"), "an unfinished word finds");
        True(list.Search("bannana").Any(f => f.Name.Contains("Banana")), "a typing mistake is forgiven");
        Eq(list.Search("zzzzqq").Count, 0, "nonsense finds nothing");
        True(list.Search("yoghurt", "Woolworths") is { Count: > 0 } w && w.All(f => f.Shops.Contains("Woolworths")), "a shop shows only its own");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20; i++) list.Search("chicken mayo");
        True(clock.ElapsedMilliseconds / 20 < 100, "a search is quick", $"{clock.ElapsedMilliseconds / 20} ms");
    }

    private static void Amounts()
    {
        Eq(FoodList.Amount("2 eggs"), (new FoodAmount(2, null, null), "eggs"), "a count");
        Eq(FoodList.Amount("2 slices of brown bread"), (new FoodAmount(2, "slice", null), "brown bread"), "a count of slices");
        Eq(FoodList.Amount("250ml amasi"), (new FoodAmount(null, null, 250), "amasi"), "millilitres");
        Eq(FoodList.Amount("1,5 kg potatoes"), (new FoodAmount(null, null, 1500), "potatoes"), "kilograms with a comma");
        Eq(FoodList.Amount("half avocado"), (new FoodAmount(0.5, null, null), "avocado"), "half");
        True(FoodList.Amount("a glass of milk") is { Amount.Count: 1, Food: "milk" }, "a glass of");
        Eq(FoodList.Amount("apple"), (null, "apple"), "a word starting with a is not an amount");
        Eq(FoodList.Amount("2%  milk").Amount, null, "a percentage is not an amount");
        Eq(FoodList.Amount("7up"), (null, "7up"), "nor is a name that starts with a number");

        var bread = new Food { Id = "b-x", Name = "Bread", Kcal = 250, Protein = 10, Portions = [new("slice", 40)] };
        var two = PlateItem.From(bread, new(2, "slice", null));
        Eq((two.Grams, two.Kcal, two.Protein, two.Amount), (80, 200, 8, "2 × slice, 80 g"), "two slices");
        Eq(PlateItem.From(bread, new(null, null, 100)).Kcal, 250, "by weight");
        var plain = new Food { Id = "p-1", Name = "Sauce", Kcal = 50 };
        Eq(PlateItem.From(plain).Grams, 100, "without a usual amount it starts at 100 g");
    }

    private static void Mine(string root)
    {
        var list = FoodList.Load(root);
        var saved = list.SaveMine(new Food { Id = "", Name = "Gogo's rusks", Kcal = 430, Portions = [new("serving", 30)] });
        list.SaveMine(new Food { Id = "", Name = "Work canteen lunch", Kcal = 650, Portions = [new("serving", 100)], NoWeight = true });
        var again = FoodList.Load(root);
        Eq(again.Mine.Count, 2, "foods of your own are kept");
        Eq(First(again, "rusks"), "Gogo's rusks", "and come first");
        Eq(First(again, "gogos"), "Gogo's rusks", "with or without the apostrophe");
        Eq(again.Search("", "mine").Count, 2, "My foods lists them without typing");
        var lunch = PlateItem.From(again.Search("canteen").First());
        Eq((lunch.Kcal, lunch.Amount, lunch.ToEntry(DateTimeOffset.UtcNow, Meals.Lunch).Grams), (650, "1 × serving", null), "a serving of unknown weight does not claim one");
        again.SaveMine(new Food { Id = "", Name = "gogo's RUSKS", Kcal = 400 });
        Eq((again.Mine.Count, again.Search("rusks")[0].Kcal), (2, 400), "saving the same name replaces it");
        again.RemoveMine(again.Search("rusks")[0].Id);
        Eq(FoodList.Load(root).Mine.Count, 1, "one can be removed");
        File.WriteAllText(Path.Combine(root, "my-foods.json"), "{broken");
        Eq(FoodList.Load(root).Mine.Count, 0, "a damaged file does not stop the tab");
        True(File.Exists(Path.Combine(root, "my-foods.json.damaged")), "and is kept");
    }

    private static async Task Ai(FoodList list)
    {
        Environment.SetEnvironmentVariable("HM_TEST_AI", "made-up");
        var ai = new AiSettings("https://ai.example/v1/chat/completions", "m", "HM_TEST_AI");
        const string reply = """
            {"items":[
              {"food":"Brown bread","brand":"","amount":"2 slices","grams":76,"drink":false,"kcal":200,"protein":8,"carbs":36,"fat":3},
              {"food":"Dragon stew","brand":"","amount":"1 bowl","grams":300,"drink":false,"kcal":450,"protein":30,"carbs":20,"fat":25},
              {"food":"Rooibos tea","brand":"","amount":"1 mug","grams":300,"drink":true,"kcal":3,"protein":0,"carbs":0.6,"fat":0},
              {"food":"Toffee","brand":"","amount":"1","grams":10,"drink":false,"kcal":1700,"protein":0,"carbs":8,"fat":1},
              {"food":5},"nonsense"]}
            """;
        var fake = new FakeAi(reply);
        var (items, problem) = await FoodAi.WorkOutAsync("2 slices brown bread, dragon stew, rooibos, a toffee", list, ai, new HttpClient(fake));
        Eq(items.Count, 3, "three usable items");
        Eq((items[0].Name, items[0].Source, items[0].Grams, items[0].Amount), ("Brown bread", CalorieSource.List, 76, "2 × slice, 76 g"), "a listed food uses the list's numbers");
        Eq(items[0].Kcal, Math.Round(list.Search("brown bread")[0].Kcal * 0.76), "and its calories");
        Eq((items[1].Name, items[1].Source, items[1].Kcal, items[1].Protein), ("Dragon stew", CalorieSource.Ai, 450, 30), "an unknown one is an estimate");
        Eq((items[2].Drink, items[2].Name, items[2].Source), (true, "Rooibos tea", CalorieSource.List), "a drink stays a drink");
        True(problem?.Contains("Toffee") == true, "kJ given as kcal is refused, by name", problem);
        Eq(fake.Sent.Count, 1, "one request");
        True(!fake.Sent[0].Contains("made-up"), "the key is not in the message");
        async Task<(List<PlateItem> Items, string? Problem)> With(string r, string text = "x y z") => await FoodAi.WorkOutAsync(text, list, ai, new HttpClient(new FakeAi(r)));
        True((await With("I cannot help")).Problem?.Contains("could not be read") == true, "an answer that is not JSON is explained");
        True((await With("{\"items\":[]}")).Problem?.Contains("No food") == true, "so is an empty one");
        True((await With("{\"items\":{}}")).Items.Count == 0, "and one of the wrong shape");
        var silent = new FakeAi(reply);
        True((await FoodAi.WorkOutAsync(new string('a', 501), list, ai, new HttpClient(silent))).Problem is not null && silent.Sent.Count == 0, "too much text is not sent");
        True((await FoodAi.WorkOutAsync("eggs", list, ai with { KeyRef = "HM_TEST_NOT_SET" })).Problem?.Contains("HM_TEST_NOT_SET") == true, "a missing key is explained");

        Eq(list.Match("Potato crisps", null, 90)?.Name, null, "crisps with a potato's energy match nothing");
        Eq(list.Match("Boiled egg", null, 150)?.Name, "Egg, boiled", "word order does not matter");
    }

    private static CompanionEntry Entry(string id, string title, string time, double? kcal, string? meal = null, string category = "food", int? ml = null, string? device = null) =>
        new() { Id = id, Kind = "nutrition", Category = category, LoggedAt = DateTimeOffset.Parse(time), Title = title, Calories = kcal, Meal = meal, VolumeMl = ml, Device = device };

    private static void Log()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("za", TimeSpan.FromHours(2), "za", "za");
        Eq(Meals.Of(Entry("a", "Oats", "2026-12-20T05:30:00Z", 300), zone), Meals.Breakfast, "half past seven local time is breakfast");
        Eq(Meals.Of(Entry("a", "Oats", "2026-12-20T05:30:00Z", 300, Meals.Supper), zone), Meals.Supper, "unless it says otherwise");
        Eq(Meals.Of(Entry("a", "Coffee", "2026-12-20T05:30:00Z", 5, null, "drink", 250), zone), Meals.Snacks, "a drink from the phone is under drinks");
        var day = new DateOnly(2026, 12, 20); var now = DateTimeOffset.Parse("2026-12-20T17:10:00Z");
        Eq(Meals.TimeFor(day, Meals.Supper, zone, now), now, "supper at supper time is now");
        Eq(Meals.TimeFor(day, Meals.Breakfast, zone, now), DateTimeOffset.Parse("2026-12-20T06:00:00Z"), "breakfast added in the evening is at eight");
        Eq(Meals.TimeFor(day.AddDays(-3), Meals.Snacks, zone, now), DateTimeOffset.Parse("2026-12-17T14:00:00Z"), "an earlier day keeps its own date");

        var bread = PlateItem.From(new Food { Id = "b-x", Name = "Bread", Brand = "Blue", Kcal = 250, Protein = 10, Carbs = 45, Fat = 3, Portions = [new("slice", 40)] }, new(2, null, null)).ToEntry(now, Meals.Supper);
        Eq((bread.Title, bread.Calories, bread.Grams, bread.CaloriesFrom, bread.Device), ("Bread (Blue)", 200, 80, "list", null), "what is logged");
        var more = FoodLog.Corrected(bread, 300, 120, Meals.Lunch);
        Eq((more.Id == bread.Id, more.Calories, more.ProteinG, more.CaloriesFrom, more.Notes, more.Meal), (true, 300, 12, "list", "120 g", Meals.Lunch), "another weight scales the rest");
        Eq(FoodLog.Corrected(bread, 210, 80, Meals.Supper).CaloriesFrom, "you", "calories typed over are yours");
        var copy = FoodLog.Again(Entry("p", "Toast", "2026-12-19T05:30:00Z", 90, device: "My phone"), now, Meals.Supper);
        Eq((copy.Id != "p", copy.Device, copy.LoggedAt, copy.Calories), (true, null, now, 90), "a repeat is a new entry of this computer");

        var full = new DayData { Day = "2026-12-20", CompanionEntries = [bread, Entry("w", "Water, 500 ml", "2026-12-20T08:00:00Z", 0, null, "drink", 500), Entry("t", "Tonic water", "2026-12-20T09:00:00Z", 80, null, "drink", 250), Entry("u", "Soup", "2026-12-20T11:00:00Z", null), new() { Id = "g", Kind = "workout", LoggedAt = now, Title = "Gym" }] };
        var t = FoodLog.Totals(full);
        Eq((t.Items, t.Kcal, t.WithoutCalories, t.Protein, t.WithNutrients, t.WaterMl), (4, 280, 1, 8, 2, 500), "totals, with sweet tonic water left out of the water");
        Eq(FoodLog.Describe(full), "280 kcal from 3 items · protein 8 g, carbs 36 g, fat 2 g (known for 2 of 4 items) · water 500 ml · 1 item without calories", "in words");
        Eq(FoodLog.Describe(new DayData { Day = "x" }), null, "nothing to say about an empty day");

        var days = Enumerable.Range(1, 20).Select(i => new DayData { Day = day.AddDays(-i).ToString("yyyy-MM-dd"), CompanionEntries = [Entry("o" + i, "Oats", day.AddDays(-i).ToString("yyyy-MM-dd") + "T05:30:00Z", 300), .. i < 5 ? new[] { Entry("s" + i, "Steak", day.AddDays(-i).ToString("yyyy-MM-dd") + "T17:30:00Z", 500) } : []] }).ToList();
        Eq(FoodLog.Usual(days, day, Meals.Breakfast, zone).First().Title, "Oats", "oats first at breakfast");
        Eq(FoodLog.Usual(days, day, Meals.Supper, zone).First().Title, "Steak", "steak first at supper");
        Eq(FoodLog.Usual(days, day, Meals.Supper, zone).Count, 2, "each thing once");

        True(DaySummary.BuildFacts(full, []).Contains("## Food and drink"), "the day's facts have food");
        True(!DaySummary.BuildFacts(new DayData { Day = "2026-12-20" }, []).Contains("Food"), "and none when none was logged");
        var sent = JsonSerializer.Serialize(typeof(DayInsights).GetMethod("SafeDay", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!.Invoke(null, [full]));
        True(sent.Contains("280") && !sent.Contains("Bread") && !sent.Contains("Soup"), "AI gets the food totals, never what was eaten", sent);
    }

    private static async Task Stored(ArchiveStore archive)
    {
        var day = new DateOnly(2026, 12, 20);
        var entry = PlateItem.From(new Food { Id = "b-x", Name = "Banana", Kcal = 89, Protein = 1.1, Carbs = 23, Fat = 0.3, Portions = [new("banana", 118)] }).ToEntry(DateTimeOffset.Parse("2026-12-20T10:00:00Z"), Meals.Snacks);
        await archive.UpdateDayAsync(day, d => { d.CompanionEntries.Add(entry); return true; });
        var back = (await archive.LoadOrCreateAsync(day)).CompanionEntries.Single();
        Eq((back.Title, back.Calories, back.ProteinG, back.Meal, back.Grams, back.CaloriesFrom), (entry.Title, entry.Calories, entry.ProteinG, entry.Meal, entry.Grams, "list"), "an entry is stored whole");

        var said = PhoneSync.OfferOnPhone(archive, back);
        var preset = PhoneSync.LoadLibrary(archive).Presets.Single(p => p.Name == "Banana");
        Eq((preset.Category, preset.Servings.Single().Label, preset.Servings.Single().Calories), ("food", "Banana", 105), $"offered on the phone ({said})");
        PhoneSync.OfferOnPhone(archive, FoodLog.Corrected(back, 120, null, Meals.Snacks));
        Eq(PhoneSync.LoadLibrary(archive).Presets.Single(p => p.Name == "Banana").Servings.Single().Calories, 120, "offering it again updates it");
    }
}
