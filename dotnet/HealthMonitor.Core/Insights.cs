using System.Globalization;

namespace HealthMonitor.Core;

public enum Severity { Improve, Good, Info }
public enum InsightArea { Training, Recovery, Stress, Heart }

/// <summary>A day worth a look on the timeline. Rules use verified readings only and make no medical claims.</summary>
public sealed record Marker(string Day, Severity Severity, InsightArea Area, string Title, string Detail);
/// <summary>One distinct activity, newest first in lists; <see cref="Day"/> is the archive day that holds it.</summary>
public sealed record ActivityRow(string Day, string Sport, DateTimeOffset StartedAt, double DurationSeconds, double? DistanceKm);
/// <summary>One calendar day on the timeline. A day that was never archived is unknown (null), not zero.</summary>
public sealed record TimelinePoint(string Day, bool Archived, double? ActivityMinutes, double? DistanceKm, double? Steps, double? HeartAvg, double? RestingHr, double? Stress, double? Intensity, double? JournalMinutes = null, double? CaloriesIn = null);
public sealed record WeekPoint(string Week, double? Km);
public sealed record Night(string Date, int Samples, double? LowestHr, double? AvgHr, double? AvgRespiration, double? AvgStress, int AwakeEvents, int UnmeasurableEvents);
/// <summary>When activities start (local time) and how many of the last 28 archived days had any.</summary>
public sealed record Timing(int Total, int[] ByHour, int Evening, int Morning, int Early, int ActiveDays, int ArchivedDays);
public sealed record SleepCoverage(int FilesDays, int LevelEvents, int Awake, int Unmeasurable);

/// <summary>
/// Patterns and "areas of interest" found in the archive: weekly distance, a merged daily timeline, rule-based
/// markers, overnight readings and sleep coverage. Absent data stays null or empty and is never reported as zero.
/// </summary>
public static class Insights
{
    /// <summary>Weekly baseline most health bodies use: 150 minutes of moderate activity.</summary>
    public const double WeeklyMinutesTarget = 150;
    /// <summary>Night window, local time: 22:00 to 06:00. Morning activity after that must not pollute "overnight".</summary>
    public const int NightStartHour = 22, NightEndHour = 6;

    private static DateOnly D(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string K(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string AddDays(string day, int n) => K(D(day).AddDays(n));
    public static int DaysBetween(string a, string b) => D(b).DayNumber - D(a).DayNumber;
    /// <summary>The Monday that starts the week containing <paramref name="day"/>.</summary>
    public static string WeekStart(string day) { var d = D(day); return K(d.AddDays(-(((int)d.DayOfWeek + 6) % 7))); }
    private static double Median(IEnumerable<double> values) { var s = values.OrderBy(v => v).ToList(); var m = s.Count / 2; return s.Count % 2 == 1 ? s[m] : (s[m - 1] + s[m]) / 2; }

    /// <summary>Every distinct activity once (an overnight session in two day files is not doubled), newest first.</summary>
    public static List<ActivityRow> ActivityRows(IEnumerable<DayData> days)
    {
        var seen = new HashSet<string>();
        var rows = new List<ActivityRow>();
        foreach (var day in days.OrderBy(d => d.Day, StringComparer.Ordinal))
            foreach (var a in day.Activities)
                if (seen.Add($"{a.Sport}|{a.StartedAt.UtcTicks}"))
                    rows.Add(new ActivityRow(day.Day, a.Sport, a.StartedAt, a.DurationSeconds, a.DistanceMeters is > 0 ? Math.Round(a.DistanceMeters.Value / 1000.0, 2) : null));
        return rows.OrderByDescending(r => r.StartedAt).ToList();
    }

    /// <summary>
    /// Distance per calendar week from the first week with any distance to the last archived day. One bar per day is
    /// unreadable on a sparse archive; a week with no archived day is unknown (null), not 0 km.
    /// </summary>
    public static List<WeekPoint> WeeklyDistance(IReadOnlyList<DayData> days)
    {
        if (days.Count == 0) return [];
        var rows = ActivityRows(days);
        var kmByDay = rows.GroupBy(r => r.Day).ToDictionary(g => g.Key, g => g.Sum(r => r.DistanceKm ?? 0));
        var first = kmByDay.Where(kv => kv.Value > 0).Select(kv => kv.Key).OrderBy(d => d, StringComparer.Ordinal).FirstOrDefault();
        if (first is null) return [];
        var archived = days.Select(d => d.Day).ToHashSet();
        var totals = new Dictionary<string, double>();
        foreach (var day in archived) totals[WeekStart(day)] = totals.GetValueOrDefault(WeekStart(day)) + kmByDay.GetValueOrDefault(day);
        var last = WeekStart(days.Max(d => d.Day)!);
        var result = new List<WeekPoint>();
        for (var week = WeekStart(first); string.CompareOrdinal(week, last) <= 0; week = AddDays(week, 7))
            result.Add(new WeekPoint(week, totals.TryGetValue(week, out var km) ? Math.Round(km, 2) : null));
        return result;
    }

    private static List<HealthMetric> Readings(DayData day, string kind)
    {
        var seen = new HashSet<string>();
        return day.Health.Where(h => h.Kind == kind && seen.Add($"{h.ActivityType}|{h.Timestamp.UtcTicks}")).ToList();
    }

    /// <summary>One point per calendar day from..to (inclusive), so the time axis is true time.</summary>
    public static List<TimelinePoint> TimelinePoints(IReadOnlyList<DayData> days, string from, string to, IReadOnlyDictionary<string, JournalMeta>? journals = null)
    {
        // A day with words written counts at least one minute, so a short entry is still visible on the timeline.
        double? Journal(string day) => journals is not null && journals.TryGetValue(day, out var m) && m.HasEntry ? Math.Max(1, Math.Round(m.WritingMinutes, 1)) : null;
        var byDay = days.ToDictionary(d => d.Day);
        var rows = ActivityRows(days).ToLookup(r => r.Day);
        var points = new List<TimelinePoint>();
        for (var day = from; string.CompareOrdinal(day, to) <= 0; day = AddDays(day, 1))
        {
            if (!byDay.TryGetValue(day, out var data)) { points.Add(new TimelinePoint(day, false, null, null, null, null, null, null, null, Journal(day))); continue; }
            var dayRows = rows[day].ToList();
            var km = dayRows.Sum(r => r.DistanceKm ?? 0);
            var stepReadings = Readings(data, "steps");
            // Steps are running totals per activity type, so take each type's peak and add them.
            double? steps = stepReadings.Count > 0 ? stepReadings.GroupBy(h => h.ActivityType ?? "unknown").Sum(g => g.Max(h => h.Value)) : null;
            var heart = Readings(data, "heart_rate").Select(h => h.Value).ToList();
            var resting = Readings(data, "resting_heart_rate").Concat(Readings(data, "current_day_resting_heart_rate")).OrderBy(h => h.Timestamp).LastOrDefault();
            var stress = Readings(data, "stress").Select(h => h.Value).ToList();
            var moderate = Readings(data, "moderate_intensity_minutes").Select(h => h.Value).ToList();
            var vigorous = Readings(data, "vigorous_intensity_minutes").Select(h => h.Value).ToList();
            points.Add(new TimelinePoint(day, true, Math.Round(dayRows.Sum(r => r.DurationSeconds) / 60), km > 0 ? Math.Round(km, 2) : null, steps,
                heart.Count > 0 ? Math.Round(heart.Average()) : null, resting?.Value, stress.Count > 0 ? Math.Round(stress.Average(), 1) : null,
                moderate.Count + vigorous.Count > 0 ? moderate.Sum() + 2 * vigorous.Sum() : null, Journal(day), FoodLog.Totals(data) is var food && food.Items > food.WithoutCalories ? Math.Round(food.Kcal) : null));
        }
        return points;
    }

    /// <summary>All markers for the archive, newest first.</summary>
    public static List<Marker> FindMarkers(IReadOnlyList<DayData> days, IReadOnlyDictionary<string, JournalMeta>? journals = null)
    {
        var markers = new List<Marker>();
        if (journals is not null) markers.AddRange(JournalInsights.Markers(journals));
        if (days.Count == 0) return markers.OrderByDescending(m => m.Day, StringComparer.Ordinal).ToList();
        var rows = ActivityRows(days);
        var minutesByDay = rows.GroupBy(r => r.Day).ToDictionary(g => g.Key, g => g.Sum(r => r.DurationSeconds) / 60);
        var active = minutesByDay.Where(kv => kv.Value > 0).Select(kv => kv.Key).OrderBy(d => d, StringComparer.Ordinal).ToList();
        var lastDay = days.Max(d => d.Day)!;

        // Long breaks between recorded activity.
        for (var i = 1; i < active.Count; i++)
        {
            var gap = DaysBetween(active[i - 1], active[i]) - 1;
            if (gap >= 7) markers.Add(new(active[i], Severity.Improve, InsightArea.Training, $"{gap} days with no recorded activity",
                $"Nothing recorded from {AddDays(active[i - 1], 1)} to {AddDays(active[i], -1)}. If you did train, the watch may not have been imported for those days."));
        }
        // Runs of days with no rest day.
        var run = 1;
        for (var i = 0; i < active.Count; i++)
        {
            if (i + 1 < active.Count && DaysBetween(active[i], active[i + 1]) == 1) { run++; continue; }
            if (run >= 5) markers.Add(new(active[i], Severity.Improve, InsightArea.Recovery, $"{run} days in a row without a rest day",
                "Back-to-back sessions leave little time to recover. Plan an easy or rest day before the next hard one."));
            run = 1;
        }
        // Weekly minutes against the baseline, and sudden jumps in load. Only complete weeks count.
        var weekMinutes = new Dictionary<string, double>();
        foreach (var (day, minutes) in minutesByDay) weekMinutes[WeekStart(day)] = weekMinutes.GetValueOrDefault(WeekStart(day)) + minutes;
        var currentWeek = WeekStart(lastDay);
        var streakAtTarget = 0;
        foreach (var week in weekMinutes.Keys.OrderBy(w => w, StringComparer.Ordinal))
        {
            if (string.CompareOrdinal(week, currentWeek) >= 0) continue;
            var minutes = weekMinutes[week];
            var day = AddDays(week, 6);
            if (minutes <= 0) { streakAtTarget = 0; continue; }
            if (minutes < WeeklyMinutesTarget)
            {
                streakAtTarget = 0;
                markers.Add(new(day, Severity.Improve, InsightArea.Training, $"{Math.Round(minutes):0} min of activity this week",
                    $"That is {Math.Round(WeeklyMinutesTarget - minutes):0} min short of the {WeeklyMinutesTarget:0} min weekly baseline. A couple of extra short sessions would close the gap."));
            }
            else if (++streakAtTarget >= 2)
                markers.Add(new(day, Severity.Good, InsightArea.Training, $"{streakAtTarget} weeks in a row above {WeeklyMinutesTarget:0} min",
                    $"{Math.Round(minutes):0} min of activity this week. Consistency like this is what builds fitness."));
            var average = new[] { 1, 2, 3 }.Sum(n => weekMinutes.GetValueOrDefault(AddDays(week, -7 * n))) / 3;
            if (average >= 60 && minutes > 1.5 * average)
                markers.Add(new(day, Severity.Improve, InsightArea.Recovery, $"Training load jumped {Math.Round((minutes / average - 1) * 100):0}%",
                    $"{Math.Round(minutes):0} min this week against a 3-week average of {Math.Round(average):0} min. Big jumps are when overuse injuries tend to appear; ease in."));
        }
        // New longest session for a sport (the first one is not a record).
        var best = new Dictionary<string, double>();
        foreach (var r in rows.AsEnumerable().Reverse())
        {
            if (r.DistanceKm is not { } km) continue;
            if (best.TryGetValue(r.Sport, out var previous) && km > previous && km >= 5)
                markers.Add(new(r.Day, Severity.Good, InsightArea.Training, $"Longest {r.Sport} yet: {km.ToString(CultureInfo.InvariantCulture)} km", $"Up from {previous.ToString(CultureInfo.InvariantCulture)} km, your previous longest."));
            if (!best.TryGetValue(r.Sport, out previous) || km > previous) best[r.Sport] = km;
        }
        // Stress and resting heart rate, from days with verified readings.
        var restingByDay = days.Select(d => (d.Day, Value: Readings(d, "resting_heart_rate").Concat(Readings(d, "current_day_resting_heart_rate")).OrderBy(h => h.Timestamp).LastOrDefault()?.Value))
            .Where(x => x.Value is not null).Select(x => (x.Day, Value: x.Value!.Value)).ToList();
        double? usual = restingByDay.Count >= 3 ? Median(restingByDay.Select(x => x.Value)) : null;
        foreach (var d in days)
        {
            var stress = Readings(d, "stress");
            if (stress.Count >= 10 && stress.Average(h => h.Value) is var avg and >= 50)
                markers.Add(new(d.Day, Severity.Improve, InsightArea.Stress, $"High stress day (average {Math.Round(avg):0})", "Garmin rates 51 and above as medium to high stress. Look at what filled this day and where a break could fit."));
        }
        if (usual is { } u)
            foreach (var x in restingByDay.Where(x => x.Value >= u + 5))
                markers.Add(new(x.Day, Severity.Improve, InsightArea.Heart, $"Resting heart rate {x.Value:0} bpm",
                    $"{x.Value - u:0} bpm above your usual {u:0.#} bpm. A raised resting rate can follow poor sleep, illness, stress or hard training."));
        return markers.OrderByDescending(m => m.Day, StringComparer.Ordinal).ThenBy(m => m.Title, StringComparer.Ordinal).ToList();
    }

    private static string? NightOf(DateTimeOffset at, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone);
        if (local.Hour >= NightStartHour) return K(DateOnly.FromDateTime(local.DateTime));
        if (local.Hour < NightEndHour) return K(DateOnly.FromDateTime(local.DateTime).AddDays(-1));
        return null;
    }

    /// <summary>Nights with at least 10 overnight heart rate, respiration or stress readings, newest first.</summary>
    public static List<Night> OvernightNights(IReadOnlyList<DayData> days, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var seen = new HashSet<string>();
        var hr = new Dictionary<string, List<double>>(); var resp = new Dictionary<string, List<double>>(); var stress = new Dictionary<string, List<double>>();
        var awake = new Dictionary<string, int>(); var unmeasurable = new Dictionary<string, int>();
        static void Add(Dictionary<string, List<double>> map, string night, double v) { if (!map.TryGetValue(night, out var l)) map[night] = l = []; l.Add(v); }
        foreach (var day in days)
        {
            foreach (var h in day.Health)
            {
                var map = h.Kind switch { "heart_rate" => hr, "respiration_rate" => resp, "stress" => stress, _ => null };
                if (map is null || !seen.Add($"{h.Kind}|{h.Timestamp.UtcTicks}") || NightOf(h.Timestamp, zone) is not { } night) continue;
                Add(map, night, h.Value);
            }
            foreach (var o in day.Observations)
            {
                if (!o.Kind.StartsWith("sleep_level:", StringComparison.Ordinal) || !seen.Add($"{o.Kind}|{o.Timestamp.UtcTicks}") || NightOf(o.Timestamp, zone) is not { } night) continue;
                if (o.Kind == "sleep_level:awake") awake[night] = awake.GetValueOrDefault(night) + 1;
                else if (o.Kind == "sleep_level:unmeasurable") unmeasurable[night] = unmeasurable.GetValueOrDefault(night) + 1;
            }
        }
        double? Avg(Dictionary<string, List<double>> map, string n, int places = 0) => map.TryGetValue(n, out var l) && l.Count > 0 ? Math.Round(l.Average(), places) : null;
        return hr.Keys.Concat(resp.Keys).Concat(stress.Keys).Concat(awake.Keys).Concat(unmeasurable.Keys).Distinct().Select(n =>
            {
                var samples = (hr.GetValueOrDefault(n)?.Count ?? 0) + (resp.GetValueOrDefault(n)?.Count ?? 0) + (stress.GetValueOrDefault(n)?.Count ?? 0);
                return new Night(n, samples, hr.TryGetValue(n, out var h) ? h.Min() : null, Avg(hr, n), Avg(resp, n, 1), Avg(stress, n), awake.GetValueOrDefault(n), unmeasurable.GetValueOrDefault(n));
            }).Where(n => n.Samples >= 10).OrderByDescending(n => n.Date, StringComparer.Ordinal).ToList();
    }

    public static Timing ActivityTiming(IReadOnlyList<DayData> days, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var rows = ActivityRows(days);
        var byHour = new int[24];
        foreach (var r in rows) byHour[TimeZoneInfo.ConvertTime(r.StartedAt, zone).Hour]++;
        var latest = days.Count > 0 ? days.Max(d => d.Day) : null;
        var recent = latest is null ? [] : days.Where(d => DaysBetween(d.Day, latest) < 28).ToList();
        var withActivity = rows.Select(r => r.Day).ToHashSet();
        return new Timing(rows.Count, byHour, byHour.Skip(20).Sum(), byHour.Take(10).Sum(), byHour.Take(NightEndHour).Sum(), recent.Count(d => withActivity.Contains(d.Day)), recent.Count);
    }

    /// <summary>What the archive really holds about sleep: marker events only, never a duration or stages.</summary>
    public static SleepCoverage SleepCoverage(IReadOnlyList<DayData> days)
    {
        var seen = new HashSet<string>();
        int files = 0, events = 0, awake = 0, unmeasurable = 0;
        foreach (var day in days)
        {
            if (day.Sources.Any(s => s.Kind.Equals("Sleep", StringComparison.OrdinalIgnoreCase)) || day.Observations.Any(o => o.Kind.StartsWith("sleep_level:", StringComparison.Ordinal))) files++;
            foreach (var o in day.Observations)
            {
                if (!o.Kind.StartsWith("sleep_level:", StringComparison.Ordinal) || !seen.Add($"{o.Kind}|{o.Timestamp.UtcTicks}")) continue;
                events++;
                if (o.Kind == "sleep_level:awake") awake++;
                if (o.Kind == "sleep_level:unmeasurable") unmeasurable++;
            }
        }
        return new SleepCoverage(files, events, awake, unmeasurable);
    }
}
