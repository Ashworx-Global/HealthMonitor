using HealthMonitor.Core;

/// <summary>Self-checks for goals, calories, water and badges: <c>dotnet run --project HealthMonitor.Smoke -- goals</c>.</summary>
static class GoalChecks
{
    private static int _failed, _passed;
    private static void Eq<T>(T actual, T expected, string name)
    {
        if (EqualityComparer<T>.Default.Equals(actual, expected)) { _passed++; return; }
        _failed++; Console.WriteLine($"FAIL {name}\n  expected {expected}\n  actual   {actual}");
    }

    private static CompanionEntry Drink(string id, string name, int ml, double? kcal = null) => new() { Id = id, Kind = "nutrition", Category = "drink", LoggedAt = DateTimeOffset.Parse("2026-12-20T09:00:00Z"), Title = $"{name}, {ml} ml", VolumeMl = ml, Calories = kcal };
    private static CompanionEntry Food(string id, string name, double? kcal) => new() { Id = id, Kind = "nutrition", Category = "food", LoggedAt = DateTimeOffset.Parse("2026-12-20T12:00:00Z"), Title = name, Calories = kcal };
    private static ScoreItem? Find(DayScore s, string key) => s.Items.SingleOrDefault(i => i.Key == key);
    private static HealthMetric Steps(double value) => new() { Kind = "steps", Timestamp = DateTimeOffset.Parse("2026-12-20T12:00:00Z"), Value = value, Unit = "steps", ActivityType = "walking" };

    public static async Task<int> RunAsync()
    {
        var today = new DateOnly(2026, 12, 28); var utc = TimeZoneInfo.Utc;
        var goals = new Goals { StepsGoal = 8000, ActiveMinutes = 30, WaterMl = 2000, SleepHours = 7, CaloriesBudget = 2000 };

        // Water: only drinks named water count, and nothing logged is "no data", not a failure.
        var none = new DayData { Day = "2026-12-20" };
        Eq(Find(DayScorecard.Build(none, [none], null, goals, today, utc), "water")!.Status, ScoreStatus.NoData, "no water logged is no data");
        var wet = new DayData { Day = "2026-12-20", CompanionEntries = [Drink("a", "Water", 500), Drink("b", "Water", 1600), Drink("c", "Coke", 330)] };
        var water = Find(DayScorecard.Build(wet, [wet], null, goals, today, utc), "water")!;
        Eq(water.Value, "2,100 ml", "water adds up and leaves out other drinks");
        Eq(water.Status, ScoreStatus.Met, "and meets the goal");
        var sipped = new DayData { Day = "2026-12-20", CompanionEntries = [Drink("a", "Water", 500)] };
        Eq(Find(DayScorecard.Build(sipped, [sipped], null, goals, today, utc), "water")!.Status, ScoreStatus.Partial, "under the goal is partial");
        Eq(Find(DayScorecard.Build(wet, [wet], null, With(water: 0), today, utc), "water")!.Status, ScoreStatus.Info, "with the goal off it is shown, not scored");

        // Calories: unknown is never counted as zero
        var ate = new DayData { Day = "2026-12-20", CompanionEntries = [Food("a", "Chicken breast", 300), Food("b", "Salad", null), Drink("c", "Water", 250, 0)] };
        var cal = Find(DayScorecard.Build(ate, [ate], null, goals, today, utc), "calories")!;
        Eq(cal.Value, "300 kcal", "calories add up from what has them");
        Eq(cal.Status, ScoreStatus.Met, "within budget is met");
        Eq(cal.Detail.Contains("1 logged item has no calories"), true, "and says what was left out");
        var over = new DayData { Day = "2026-12-20", CompanionEntries = [Food("a", "Feast", 2600)] };
        var overItem = Find(DayScorecard.Build(over, [over], null, goals, today, utc), "calories")!;
        Eq(overItem.Status, ScoreStatus.Partial, "over budget is partial");
        Eq(overItem.Detail.Contains("600 kcal over"), true, "by how much");
        Eq(Find(DayScorecard.Build(none, [none], null, goals, today, utc), "calories")!.Status, ScoreStatus.NoData, "nothing logged is no data");
        Eq(Find(DayScorecard.Build(ate, [ate], null, With(budget: 0), today, utc), "calories")!.Status, ScoreStatus.Info, "without a budget calories are shown only");
        var unnamed = new DayData { Day = "2026-12-20", CompanionEntries = [Food("a", "Toast", null)] };
        Eq(Find(DayScorecard.Build(unnamed, [unnamed], null, goals, today, utc), "calories")!.Detail.Contains("none of it has calories"), true, "food with no calories points at the settings");
        var burned = new DayData { Day = "2026-12-20", Activities = [new Activity { Id = "r", Sport = "running", StartedAt = DateTimeOffset.Parse("2026-12-20T07:00:00Z"), DurationSeconds = 1800, Calories = 320 }] };
        Eq(Find(DayScorecard.Build(burned, [burned], null, goals, today, utc), "burned")!.Value, "320 kcal", "activity calories are shown");

        // Sleep against its goal
        SleepSession Night(double hours) => new() { Id = "s", Start = DateTimeOffset.Parse("2026-12-19T22:00:00Z"), End = DateTimeOffset.Parse("2026-12-19T22:00:00Z").AddHours(hours) };
        var good = new DayData { Day = "2026-12-20", Sleep = [Night(7.5)] };
        Eq(Find(DayScorecard.Build(good, [good], null, goals, today, utc), "sleep")!.Status, ScoreStatus.Met, "enough sleep meets the goal");
        var short1 = new DayData { Day = "2026-12-20", Sleep = [Night(5)] };
        Eq(Find(DayScorecard.Build(short1, [short1], null, goals, today, utc), "sleep")!.Status, ScoreStatus.Partial, "short sleep is partial");
        Eq(Find(DayScorecard.Build(short1, [short1], null, With(sleep: 0), today, utc), "sleep")!.Status, ScoreStatus.Info, "with the goal off sleep is shown only");

        // Badges
        DayScore Score(params ScoreStatus[] statuses) => new("d", statuses.Select((s, i) => new ScoreItem($"k{i}", $"K{i}", "v", s, "")).ToList());
        Eq(Badges.ForDay(Score(ScoreStatus.Met)).Tier, BadgeTier.None, "one goal is no badge");
        Eq(Badges.ForDay(Score(ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Missed)).Tier, BadgeTier.Bronze, "two goals is bronze");
        Eq(Badges.ForDay(Score(ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Missed)).Tier, BadgeTier.Silver, "three is silver");
        Eq(Badges.ForDay(Score(ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Partial)).Tier, BadgeTier.Gold, "four is gold");
        Eq(Badges.ForDay(Score(ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met)).Tier, BadgeTier.Gold, "all four met is still gold: too little was measured for platinum");
        Eq(Badges.ForDay(Score(ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met)).Tier, BadgeTier.Platinum, "everything met across five is platinum");
        Eq(Badges.ForDay(Score(ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.NoData, ScoreStatus.Info)).Tier, BadgeTier.Platinum, "no data and info lines do not stop platinum");
        Eq(Badges.ForDay(Score(ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Missed)).Tier, BadgeTier.Gold, "one missed goal stops platinum");
        Eq(Badges.ForDay(Score(ScoreStatus.Met)).Next, "1 more goal for Bronze", "the hint says how far from bronze");
        Eq(Badges.ForDay(Score(ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met, ScoreStatus.Met)).Next.Contains("Log 1 more thing"), true, "a gold day with little measured says to track more");

        DayBadge B(BadgeTier t) => new(t, 2, 3, "");
        var run = Badges.Collect([(new DateOnly(2026, 12, 24), B(BadgeTier.Bronze)), (new DateOnly(2026, 12, 25), B(BadgeTier.Silver)), (new DateOnly(2026, 12, 26), B(BadgeTier.None)), (new DateOnly(2026, 12, 27), B(BadgeTier.Gold)), (new DateOnly(2026, 12, 28), B(BadgeTier.Gold))], today);
        Eq(run.Total, 4, "badges are counted");
        Eq(run.Counts[BadgeTier.Gold], 2, "per tier");
        Eq(run.CurrentStreak, 2, "the streak runs to today");
        Eq(run.BestStreak, 2, "and the best run is remembered");
        var yesterday = Badges.Collect([(new DateOnly(2026, 12, 26), B(BadgeTier.Bronze)), (new DateOnly(2026, 12, 27), B(BadgeTier.Bronze))], today);
        Eq(yesterday.CurrentStreak, 2, "today in progress does not break the streak");
        var broken = Badges.Collect([(new DateOnly(2026, 12, 20), B(BadgeTier.Bronze))], today);
        Eq(broken.CurrentStreak, 0, "a gap ends the streak");

        // Goals are saved and read back; the old steps-only file still loads
        var folder = Path.Combine(Path.GetTempPath(), "hm-goals-" + Guid.NewGuid().ToString("N"));
        try
        {
            var archive = new ArchiveStore(folder);
            Eq((await archive.LoadGoalsAsync()).WaterMl, 2000, "defaults when nothing is saved");
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, "goals.json"), "{\"StepsGoal\": 10000}");
            var old = await archive.LoadGoalsAsync();
            Eq(old.StepsGoal == 10000 && old.WaterMl == 2000 && old.SleepHours == 7, true, "an old steps-only file keeps its steps goal and gets the other defaults");
            await archive.SaveGoalsAsync(new Goals { StepsGoal = 9000, ActiveMinutes = 45, WaterMl = 0, SleepHours = 8.5, CaloriesBudget = 1800 });
            var back = await archive.LoadGoalsAsync();
            Eq(back.StepsGoal == 9000 && back.ActiveMinutes == 45 && back.WaterMl == 0 && back.SleepHours == 8.5 && back.CaloriesBudget == 1800, true, "saved goals come back, including switched-off ones");
            await archive.SaveStepsGoalAsync(12000);
            var changed = await archive.LoadGoalsAsync();
            Eq(changed.StepsGoal == 12000 && changed.CaloriesBudget == 1800, true, "changing steps alone leaves the others");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }

        Console.WriteLine($"goal checks: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static Goals With(int? water = null, int? budget = null, double? sleep = null)
    {
        var g = new Goals { StepsGoal = 8000, ActiveMinutes = 30, WaterMl = 2000, SleepHours = 7, CaloriesBudget = 2000 };
        return new Goals { StepsGoal = g.StepsGoal, ActiveMinutes = g.ActiveMinutes, WaterMl = water ?? g.WaterMl, SleepHours = sleep ?? g.SleepHours, CaloriesBudget = budget ?? g.CaloriesBudget };
    }
}
