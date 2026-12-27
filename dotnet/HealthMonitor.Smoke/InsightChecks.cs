using System.Text.Json;
using HealthMonitor.Core;

/// <summary>Self-checks for <see cref="Insights"/>: run with <c>dotnet run --project HealthMonitor.Smoke -- insights</c>.</summary>
static class InsightChecks
{
    private static int _failed, _passed;
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    private static DayData Empty(string day, List<HealthMetric>? health = null, List<Observation>? obs = null, List<SourceRef>? sources = null) =>
        new() { Day = day, Health = health ?? [], Observations = obs ?? [], Sources = sources ?? [] };
    private static Activity Session(string day, double minutes, int hour = 7, double? meters = null, string sport = "cycling") =>
        new() { Id = $"{day}-{hour}-{sport}", Sport = sport, StartedAt = DateTimeOffset.Parse($"{day}T{hour:00}:00:00Z"), DurationSeconds = minutes * 60, DistanceMeters = meters };
    private static DayData Day(string day, params Activity[] activities) => new() { Day = day, Activities = [.. activities] };
    private static HealthMetric Health(string kind, string timestamp, double value) => new() { Kind = kind, Timestamp = DateTimeOffset.Parse(timestamp), Value = value, Unit = "" };

    private static void Eq<T>(T actual, T expected, string name)
    {
        var a = JsonSerializer.Serialize(actual); var e = JsonSerializer.Serialize(expected);
        if (a == e) { _passed++; return; }
        _failed++; Console.WriteLine($"FAIL {name}\n  expected {e}\n  actual   {a}");
    }

    public static int Run()
    {
        // 2026-11-02 is a Monday, so weeks below are 11-02, 11-09, 11-16, 11-23.
        var gap = Insights.FindMarkers([Day("2026-11-01", Session("2026-11-01", 40)), Day("2026-11-12", Session("2026-11-12", 40))]).First(m => m.Title.Contains("no recorded activity"));
        Eq((gap.Day, gap.Severity, gap.Area, gap.Title), ("2026-11-12", Severity.Improve, InsightArea.Training, "10 days with no recorded activity"), "long break is flagged on the day activity resumed");
        Eq(Insights.FindMarkers([Day("2026-11-01", Session("2026-11-01", 40)), Day("2026-11-07", Session("2026-11-07", 40))]).Any(m => m.Title.Contains("no recorded activity")), false, "short break is not flagged");

        var run = new[] { 3, 4, 5, 6, 7 }.Select(d => Day($"2026-11-0{d}", Session($"2026-11-0{d}", 30))).ToList();
        Eq(Insights.FindMarkers([.. run, Day("2026-11-09", Session("2026-11-09", 30))]).First(m => m.Area == InsightArea.Recovery).Title, "5 days in a row without a rest day", "five days in a row");
        Eq(Insights.FindMarkers(run.Take(4).ToList()).Any(m => m.Area == InsightArea.Recovery), false, "four days in a row is fine");

        var weekly = Insights.FindMarkers([Day("2026-11-03", Session("2026-11-03", 60)), Day("2026-11-10", Session("2026-11-10", 100), Session("2026-11-11", 80)), Day("2026-11-18", Session("2026-11-18", 30))]);
        Eq(weekly.First(m => m.Day == "2026-11-08").Title, "60 min of activity this week", "week under the baseline");
        Eq(weekly.Any(m => m.Day == "2026-11-15"), false, "first on-target week is not celebrated");
        Eq(weekly.Any(m => m.Day is "2026-11-22" or "2026-11-24"), false, "the current week is incomplete");

        var good = Insights.FindMarkers([Day("2026-11-03", Session("2026-11-03", 160)), Day("2026-11-10", Session("2026-11-10", 170)), Day("2026-11-24", Session("2026-11-24", 30))]).First(m => m.Severity == Severity.Good);
        Eq((good.Day, good.Title), ("2026-11-15", "2 weeks in a row above 150 min"), "consecutive on-target weeks");

        var weeks = new[] { "2026-10-12", "2026-10-19", "2026-10-26" }.Select(d => Day(d, Session(d, 100))).ToList();
        var jump = Insights.FindMarkers([.. weeks, Day("2026-11-03", Session("2026-11-03", 200)), Day("2026-11-20", Session("2026-11-20", 10))]).First(m => m.Title.StartsWith("Training load jumped"));
        Eq((jump.Day, jump.Title), ("2026-11-08", "Training load jumped 100%"), "weekly load jump");

        var longest = Insights.FindMarkers([Day("2026-11-01", Session("2026-11-01", 60, meters: 20000)), Day("2026-11-03", Session("2026-11-03", 90, meters: 31000))]).Where(m => m.Title.StartsWith("Longest")).ToList();
        Eq(longest.Select(m => (m.Day, m.Title)).ToList(), [("2026-11-03", "Longest cycling yet: 31 km")], "new longest distance, not the first one");

        List<HealthMetric> Stress(string day, double value, int n) => Enumerable.Range(0, n).Select(i => Health("stress", $"{day}T0{i % 10}:{i:00}:00Z", value)).ToList();
        HealthMetric Resting(string day, double v) => Health("resting_heart_rate", $"{day}T08:00:00Z", v);
        var vitals = Insights.FindMarkers([
            Empty("2026-11-01", [Resting("2026-11-01", 54), .. Stress("2026-11-01", 60, 12)]),
            Empty("2026-11-02", [Resting("2026-11-02", 55), .. Stress("2026-11-02", 70, 3)]),
            Empty("2026-11-03", [Resting("2026-11-03", 54)]),
            Empty("2026-11-04", [Resting("2026-11-04", 62)])]);
        Eq(vitals.Where(m => m.Area == InsightArea.Stress).Select(m => m.Day).ToList(), ["2026-11-01"], "stress needs enough readings");
        Eq(vitals.Where(m => m.Area == InsightArea.Heart).Select(m => (m.Day, m.Title)).ToList(), [("2026-11-04", "Resting heart rate 62 bpm")], "raised resting heart rate");
        Eq(Insights.FindMarkers([Empty("2026-11-04", [Resting("2026-11-04", 80)])]).Any(m => m.Area == InsightArea.Heart), false, "no resting baseline yet");

        Eq(Insights.WeeklyDistance([Empty("2026-10-01"), Day("2026-11-07", Session("2026-11-07", 45, meters: 13317.11)), Day("2026-11-09", Session("2026-11-09", 45, meters: 20000)), Day("2026-11-10", Session("2026-11-10", 45, meters: 5000))]).Select(w => (w.Week, w.Km)).ToList(),
            [("2026-11-02", (double?)13.32), ("2026-11-09", 25.0)], "weekly distance starts at the first ride");
        Eq(Insights.WeeklyDistance([Day("2026-11-07", Session("2026-11-07", 45, meters: 10000)), Empty("2026-11-24")]).Select(w => (w.Week, w.Km)).ToList(),
            [("2026-11-02", (double?)10.0), ("2026-11-09", null), ("2026-11-16", null), ("2026-11-23", 0.0)], "unarchived weeks are unknown, not 0 km");
        Eq(Insights.WeeklyDistance([Empty("2026-11-07")]).Count, 0, "no distance, no weekly series");

        var points = Insights.TimelinePoints([Day("2026-11-01", Session("2026-11-01", 45, meters: 12000)), Empty("2026-11-03")], "2026-11-01", "2026-11-03");
        Eq(points.Select(p => (p.Day, p.Archived, p.ActivityMinutes, p.DistanceKm)).ToList(), [("2026-11-01", true, (double?)45, (double?)12), ("2026-11-02", false, null, null), ("2026-11-03", true, (double?)0, null)], "one point per calendar day, unarchived is unknown");

        HealthMetric Night(int hour, int minute, double v, string kind = "heart_rate", string date = "2026-12-09") => Health(kind, $"{date}T{hour:00}:{minute:00}:00Z", v);
        var evening = Enumerable.Range(0, 8).Select(i => Night(22 + (i >> 2), (i % 4) * 10, 70 + i)).ToList();
        var small = Empty("2026-12-10", [.. Enumerable.Range(0, 6).Select(i => Night(1, i * 5, 60 - i, date: "2026-12-10")), .. Enumerable.Range(0, 4).Select(i => Night(2, i * 5, 14, "respiration_rate", "2026-12-10")), Night(9, 0, 150, date: "2026-12-10")],
            [new Observation { Kind = "sleep_level:awake", Timestamp = DateTimeOffset.Parse("2026-12-10T03:00:00Z"), Value = 1, Unit = "event" }]);
        var nights = Insights.OvernightNights([Empty("2026-12-09", evening), small], Utc);
        Eq(nights.Count, 1, "only nights with enough readings");
        Eq((nights[0].Date, nights[0].Samples, nights[0].LowestHr, nights[0].AvgRespiration, nights[0].AwakeEvents), ("2026-12-09", 18, (double?)55, (double?)14, 1), "overnight summary uses 22:00 to 06:00");
        Eq(nights[0].AvgHr, (double?)Math.Round((70 + 71 + 72 + 73 + 74 + 75 + 76 + 77 + 60 + 59 + 58 + 57 + 56 + 55) / 14.0), "09:00 reading is morning, not night");
        var one = Health("heart_rate", "2026-12-10T01:00:00Z", 60);
        Eq(Insights.OvernightNights([Empty("2026-12-10", [one])], Utc).Count, 0, "one reading is not a night");
        var many = Enumerable.Range(0, 12).Select(i => Health("heart_rate", $"2026-12-10T01:{i:00}:00Z", 60)).ToList();
        Eq(Insights.OvernightNights([Empty("2026-12-10", many), Empty("2026-12-09", many)], Utc)[0].Samples, 12, "overlapping files are not double counted");

        var timing = Insights.ActivityTiming([Day("2026-11-01", Session("2026-11-01", 30, 7), Session("2026-11-01", 30, 21, sport: "running")), Empty("2026-11-02"), Day("2026-11-03", Session("2026-11-03", 30, 19)), Empty("2026-08-01")], Utc);
        Eq((timing.Total, timing.Evening, timing.Morning, timing.Early, timing.ActiveDays, timing.ArchivedDays), (3, 1, 1, 0, 2, 3), "when activities start");
        Eq(Insights.ActivityTiming([Day("2026-11-01", Session("2026-11-01", 30, 5), Session("2026-11-01", 30, 6, sport: "running"))], Utc).Early, 1, "05:xx is early, 06:00 is not");

        var levels = Empty("2026-11-07", obs: [new() { Kind = "sleep_level:awake", Timestamp = DateTimeOffset.Parse("2026-11-07T07:19:00Z"), Unit = "event" }, new() { Kind = "sleep_level:unmeasurable", Timestamp = DateTimeOffset.Parse("2026-11-07T08:00:00Z"), Unit = "event" }, new() { Kind = "sleep_level:awake", Timestamp = DateTimeOffset.Parse("2026-11-07T07:19:00Z"), Unit = "event" }]);
        Eq(Insights.SleepCoverage([levels, Empty("2026-11-08")]), new SleepCoverage(1, 2, 1, 1), "sleep coverage counts markers once and invents no durations");

        Console.WriteLine($"insight checks: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}
