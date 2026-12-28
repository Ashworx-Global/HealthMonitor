using HealthMonitor.Core;

/// <summary>Self-checks for the day scorecard: <c>dotnet run --project HealthMonitor.Smoke -- score</c>.</summary>
static class ScoreChecks
{
    private static int _failed, _passed;
    private static void Eq<T>(T actual, T expected, string name)
    {
        if (EqualityComparer<T>.Default.Equals(actual, expected)) { _passed++; return; }
        _failed++; Console.WriteLine($"FAIL {name}\n  expected {expected}\n  actual   {actual}");
    }

    private static HealthMetric Steps(string at, double value, string type) => new() { Kind = "steps", Timestamp = DateTimeOffset.Parse(at), Value = value, Unit = "steps", ActivityType = type };
    private static Activity Ride(string at, double minutes) => new() { Id = at, Sport = "cycling", StartedAt = DateTimeOffset.Parse(at), DurationSeconds = minutes * 60 };
    private static ScoreItem Item(DayScore s, string key) => s.Items.Single(i => i.Key == key);

    public static int Run()
    {
        var today = new DateOnly(2026, 12, 28);
        var utc = TimeZoneInfo.Utc;

        // Steps are summed across activity types, each type's running total counted once.
        var walked = new DayData { Day = "2026-12-20", Health = [Steps("2026-12-20T08:00:00Z", 2000, "walking"), Steps("2026-12-20T12:00:00Z", 6500, "walking"), Steps("2026-12-20T12:00:00Z", 2000, "running")] };
        var s1 = DayScorecard.Build(walked, [walked], null, 8000, today, utc);
        Eq(Item(s1, "steps").Value, "8,500", "steps add the walking and running totals");
        Eq(Item(s1, "steps").Status, ScoreStatus.Met, "goal reached");
        Eq(Item(s1, "steps").Progress, 1.0, "full progress at goal");

        var short1 = DayScorecard.Build(walked, [walked], null, 10000, today, utc);
        Eq(Item(short1, "steps").Status, ScoreStatus.Partial, "under goal is partial");
        Eq(Item(short1, "steps").Detail, "85% of your 10,000 goal.", "percent is rounded down and says nothing about 'so far' on a past day");

        var current = new DayData { Day = "2026-12-28", Health = [Steps("2026-12-28T10:00:00Z", 3000, "walking")] };
        Eq(Item(DayScorecard.Build(current, [current], null, 8000, today, utc), "steps").Detail, "37% of your 8,000 goal so far.", "today says so far");

        var empty = new DayData { Day = "2026-12-19" };
        var s0 = DayScorecard.Build(empty, [empty], null, 8000, today, utc);
        Eq(Item(s0, "steps").Status, ScoreStatus.NoData, "no steps is no data, never a failure");
        Eq(Item(s0, "active").Status, ScoreStatus.NoData, "an empty day has no active reading either");
        Eq(Item(s0, "journal").Status, ScoreStatus.Missed, "no journal is the one thing that can be missed on an empty day");
        Eq(s0.Scored, 1, "only the journal is scored on an empty day");
        Eq(s0.Headline, "0 of 1 on track", "headline counts what was measurable");

        // Active time
        var ridden = new DayData { Day = "2026-12-20", Activities = [Ride("2026-12-20T07:00:00Z", 45), Ride("2026-12-20T07:00:00Z", 45)] };
        Eq(Item(DayScorecard.Build(ridden, [ridden], null, 8000, today, utc), "active").Value, "45 min", "the same session imported twice counts once");
        Eq(Item(DayScorecard.Build(ridden, [ridden], null, 8000, today, utc), "active").Status, ScoreStatus.Met, "30 minutes or more is on track");
        var shortRide = new DayData { Day = "2026-12-20", Activities = [Ride("2026-12-20T07:00:00Z", 12)] };
        Eq(Item(DayScorecard.Build(shortRide, [shortRide], null, 8000, today, utc), "active").Status, ScoreStatus.Partial, "a short session is partial");
        Eq(Item(DayScorecard.Build(walked, [walked], null, 8000, today, utc), "active").Status, ScoreStatus.Info, "a day with readings but no session is a rest day, not a miss");

        // Journal
        var wrote = new JournalMeta { Words = 120, FeelingBefore = 2, FeelingAfter = 4, Sessions = [new JournalSession { StartedAt = DateTimeOffset.Parse("2026-12-20T20:00:00Z"), DurationSeconds = 300 }] };
        var s2 = DayScorecard.Build(walked, [walked], wrote, 8000, today, utc);
        Eq(Item(s2, "journal").Status, ScoreStatus.Met, "writing is on track");
        Eq(Item(s2, "journal").Detail, "5 min of writing, felt calmer after (2 to 4).", "journal detail names the calm change");
        Eq(Item(DayScorecard.Build(walked, [walked], new JournalMeta { FeelingBefore = 3 }, 8000, today, utc), "journal").Status, ScoreStatus.Partial, "ratings without text are partial");
        Eq(Item(DayScorecard.Build(current, [current], null, 8000, today, utc), "journal").Value, "Not yet", "today is not yet, not missed");

        // Sleep: the night that ended this morning started the evening before; no stages means information only.
        var evening = new DayData { Day = "2026-12-19", Health = Enumerable.Range(0, 12).Select(i => new HealthMetric { Kind = "heart_rate", Timestamp = DateTimeOffset.Parse("2026-12-19T23:00:00Z").AddMinutes(i * 20), Value = 58 + i % 3, Unit = "bpm" }).ToList() };
        var morning = new DayData { Day = "2026-12-20", Observations = [new Observation { Kind = "sleep_level:awake", Timestamp = DateTimeOffset.Parse("2026-12-20T03:00:00Z"), Unit = "event" }] };
        var sleepDay = DayScorecard.Build(morning, [evening, morning], null, 8000, today, utc);
        Eq(Item(sleepDay, "sleep").Status, ScoreStatus.Info, "sleep is shown, never scored");
        Eq(Item(sleepDay, "sleep").Detail.Contains("lowest heart rate 58 bpm") && Item(sleepDay, "sleep").Detail.Contains("1 awake marker") && Item(sleepDay, "sleep").Detail.EndsWith(DayScorecard.SleepNote), true, "overnight detail and the honest note");
        Eq(Item(DayScorecard.Build(empty, [empty], null, 8000, today, utc), "sleep").Status, ScoreStatus.NoData, "no overnight readings is no data");


        // Sleep read by the phone is shown as real sleep, with its stages.
        var slept = new DayData { Day = "2026-12-28", Sleep = [new SleepSession { Id = "s", Start = DateTimeOffset.Parse("2026-12-27T22:30:00Z"), End = DateTimeOffset.Parse("2026-12-28T06:30:00Z"), Stages = [
            new SleepStage { Stage = "deep", Start = DateTimeOffset.Parse("2026-12-27T23:00:00Z"), End = DateTimeOffset.Parse("2026-12-28T00:30:00Z") },
            new SleepStage { Stage = "awake", Start = DateTimeOffset.Parse("2026-12-28T00:30:00Z"), End = DateTimeOffset.Parse("2026-12-28T00:50:00Z") },
            new SleepStage { Stage = "light", Start = DateTimeOffset.Parse("2026-12-28T00:50:00Z"), End = DateTimeOffset.Parse("2026-12-28T06:30:00Z") }] }] };
        var sleepItem = Item(DayScorecard.Build(slept, [slept], null, 8000, today, utc), "sleep");
        Eq(sleepItem.Label, "Sleep", "phone sleep is labelled Sleep");
        Eq(sleepItem.Value, "7 h 10 min", "time asleep excludes awake time");
        Eq(sleepItem.Status, ScoreStatus.Info, "and is shown, not scored");
        Eq(sleepItem.Detail.Contains("22:30 to 06:30") && sleepItem.Detail.Contains("deep 1 h 30 min") && sleepItem.Detail.Contains("awake 20 min"), true, "with its times and stages");
        Eq(Item(DayScorecard.Build(walked, [walked], null, 8000, today, utc), "sleep").Detail.Contains("Sync sleep from the phone"), true, "no sleep points at the phone app");
        Console.WriteLine($"score checks: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}
