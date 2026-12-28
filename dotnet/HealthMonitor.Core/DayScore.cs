using System.Globalization;

namespace HealthMonitor.Core;

public enum ScoreStatus { Met, Partial, Missed, Info, NoData }

/// <summary>One line of the day's scorecard. Progress (0 to 1) is set when there is a target to fill towards.</summary>
public sealed record ScoreItem(string Key, string Label, string Value, ScoreStatus Status, string Detail, double? Progress = null);

public sealed record DayScore(string Day, IReadOnlyList<ScoreItem> Items)
{
    /// <summary>Items that can be on track or not. Sleep, resting heart rate and stress are shown for information and never scored.</summary>
    public int Scored => Items.Count(i => i.Status is ScoreStatus.Met or ScoreStatus.Partial or ScoreStatus.Missed);
    public int Met => Items.Count(i => i.Status == ScoreStatus.Met);
    public string Headline => Scored == 0 ? "Nothing to score yet" : Met == Scored ? $"All {Scored} on track" : $"{Met} of {Scored} on track";
}

/// <summary>
/// "What did I get right today": steps against a goal, time active, sleep and journaling, side by side.
/// Only things that were measured are scored. A missing reading is "no data", never a failure, and sleep is
/// reported as what the watch recorded overnight, because the Forerunner's files carry no verified sleep duration.
/// This is a habit check, not a medical assessment.
/// </summary>
public static class DayScorecard
{
    public const int DefaultStepsGoal = 8000, ActiveMinutesTarget = 30;
    public const string SleepNote = "Total sleep can't be shown: the watch's sleep file holds awake markers, not sleep stages.";

    private static string N(double value, string format = "#,0") => value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>The scorecard with only the steps goal, as before the other goals existed.</summary>
    public static DayScore Build(DayData day, IReadOnlyList<DayData> all, JournalMeta? journal, int stepsGoal, DateOnly today, TimeZoneInfo? zone = null)
        => Build(day, all, journal, Goals.StepsOnly(stepsGoal), today, zone);

    /// <param name="nights">Overnight readings for every day, if the caller has worked them out already (scoring many days at once).</param>
    public static DayScore Build(DayData day, IReadOnlyList<DayData> all, JournalMeta? journal, Goals goals, DateOnly today, TimeZoneInfo? zone = null, IReadOnlyList<Night>? nights = null)
    {
        var stepsGoal = goals.StepsGoal;
        var isToday = day.Day == today.ToString("yyyy-MM-dd");
        var health = DailyHealth.From(day);
        var items = new List<ScoreItem>();

        // Steps
        if (health.Steps is not { } steps || steps <= 0)
            items.Add(new("steps", "Steps", "—", ScoreStatus.NoData, "No step count for this day. The watch keeps steps in its Monitor file, so plug it in to import them."));
        else if (steps >= stepsGoal)
            items.Add(new("steps", "Steps", N(steps), ScoreStatus.Met, $"Goal of {N(stepsGoal)} reached.", 1));
        else
            items.Add(new("steps", "Steps", N(steps), ScoreStatus.Partial, $"{Math.Floor(steps / stepsGoal * 100)}% of your {N(stepsGoal)} goal{(isToday ? " so far" : "")}.", steps / stepsGoal));

        // Time active (each session once, even if two imports saw it)
        var sessions = day.Activities.GroupBy(a => (a.Sport, a.StartedAt.UtcTicks)).Select(g => g.First()).ToList();
        var minutes = sessions.Sum(a => a.DurationSeconds) / 60;
        var names = string.Join(", ", sessions.Select(a => a.Workout?.Title ?? a.Sport).Distinct());
        var hasAnyData = day.Health.Count > 0 || day.Activities.Count > 0 || day.Observations.Count > 0;
        var activeGoal = goals.ActiveMinutes;
        if (activeGoal > 0 && minutes >= activeGoal) items.Add(new("active", "Active time", $"{N(minutes)} min", ScoreStatus.Met, $"{sessions.Count} session{(sessions.Count == 1 ? "" : "s")}: {names}.", 1));
        else if (activeGoal > 0 && minutes > 0) items.Add(new("active", "Active time", $"{N(minutes)} min", ScoreStatus.Partial, $"Under the {activeGoal} minute mark ({names}).", minutes / activeGoal));
        else if (minutes > 0) items.Add(new("active", "Active time", $"{N(minutes)} min", ScoreStatus.Info, $"{sessions.Count} session{(sessions.Count == 1 ? "" : "s")}: {names}."));
        else if (hasAnyData) items.Add(new("active", "Active time", "Rest day", ScoreStatus.Info, "No session recorded."));
        else items.Add(new("active", "Active time", "—", ScoreStatus.NoData, "Nothing recorded for this day."));

        // Sleep: a night the phone read from Health Connect is the verified source, so it comes first.
        if (day.Sleep.Count > 0)
        {
            var tz = zone ?? TimeZoneInfo.Local;
            var main = day.Sleep.OrderByDescending(s => s.Asleep).First();
            var total = TimeSpan.FromTicks(day.Sleep.Sum(s => s.Asleep.Ticks));
            string Span(TimeSpan t) => t.TotalMinutes < 1 ? "0 min" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min" : $"{t.Minutes} min";
            string Clock(DateTimeOffset t) => TimeZoneInfo.ConvertTime(t, tz).ToString("HH:mm", CultureInfo.InvariantCulture);
            var parts = new List<string> { $"{Clock(main.Start)} to {Clock(main.End)}" };
            foreach (var (stage, label) in new[] { ("deep", "deep"), ("light", "light"), ("rem", "REM"), ("awake", "awake") })
                if (main.In(stage) is { TotalMinutes: >= 1 } t) parts.Add($"{label} {Span(t)}");
            if (day.Sleep.Count > 1) parts.Add($"{day.Sleep.Count - 1} more sleep session{(day.Sleep.Count == 2 ? "" : "s")} counted");
            var detail = string.Join(", ", parts) + ". Read from Garmin Connect on your phone.";
            if (goals.SleepHours > 0)
            {
                var target = TimeSpan.FromHours(goals.SleepHours);
                items.Add(total >= target
                    ? new("sleep", "Sleep", Span(total), ScoreStatus.Met, $"Goal of {N(goals.SleepHours, "0.#")} h reached. {detail}", 1)
                    : new("sleep", "Sleep", Span(total), ScoreStatus.Partial, $"{Math.Floor(total.TotalHours / goals.SleepHours * 100)}% of your {N(goals.SleepHours, "0.#")} h goal. {detail}", total.TotalHours / goals.SleepHours));
            }
            else items.Add(new("sleep", "Sleep", Span(total), ScoreStatus.Info, detail));
        }
        else
        {
        // Without it: the night that ended this morning started the evening before.
        var night = (nights ?? Insights.OvernightNights(all.Count > 0 ? all : [day], zone)).FirstOrDefault(n => n.Date == Insights.AddDays(day.Day, -1));
        if (night is null) items.Add(new("sleep", "Sleep", "—", ScoreStatus.NoData, $"No overnight readings for the night before. {SleepNote} Sync sleep from the phone app to fill this in."));
        else
        {
            var parts = new List<string>();
            if (night.LowestHr is { } low) parts.Add($"lowest heart rate {N(low)} bpm");
            if (night.AvgHr is { } avg) parts.Add($"average {N(avg)} bpm");
            if (night.AwakeEvents > 0) parts.Add($"{night.AwakeEvents} awake marker{(night.AwakeEvents == 1 ? "" : "s")}");
            items.Add(new("sleep", "Overnight", $"{night.Samples} readings", ScoreStatus.Info, (parts.Count > 0 ? string.Join(", ", parts) + ". " : "") + SleepNote));
        }
        }

        // Water and calories come from what was logged on the phone. Nothing logged is "no data", never a failure.
        var entries = day.CompanionEntries.Where(e => e.Kind == "nutrition").ToList();
        var waterMl = entries.Where(e => e.Category == "drink" && e.VolumeMl is > 0 && e.Title.Contains("water", StringComparison.OrdinalIgnoreCase)).Sum(e => e.VolumeMl!.Value);
        if (waterMl > 0 && goals.WaterMl > 0)
            items.Add(waterMl >= goals.WaterMl
                ? new("water", "Water", $"{N(waterMl)} ml", ScoreStatus.Met, $"Goal of {N(goals.WaterMl)} ml reached.", 1)
                : new("water", "Water", $"{N(waterMl)} ml", ScoreStatus.Partial, $"{Math.Floor(waterMl / (double)goals.WaterMl * 100)}% of your {N(goals.WaterMl)} ml goal{(isToday ? " so far" : "")}.", waterMl / (double)goals.WaterMl));
        else if (waterMl > 0) items.Add(new("water", "Water", $"{N(waterMl)} ml", ScoreStatus.Info, "Logged on the phone."));
        else if (goals.WaterMl > 0) items.Add(new("water", "Water", "—", ScoreStatus.NoData, "No water logged. Tap Water on the phone's Food screen to track it."));

        var counted = entries.Where(e => e.Calories is not null).ToList();
        var unknown = entries.Count - counted.Count;
        var kcal = counted.Sum(e => e.Calories!.Value);
        var unknownNote = unknown > 0 ? $" {unknown} logged item{(unknown == 1 ? " has" : "s have")} no calories set, so the total may be low." : "";
        if (counted.Count > 0 && goals.CaloriesBudget > 0)
            items.Add(kcal <= goals.CaloriesBudget
                ? new("calories", "Calories in", $"{N(kcal)} kcal", ScoreStatus.Met, $"Within your {N(goals.CaloriesBudget)} kcal budget{(isToday ? " so far" : "")}.{unknownNote}", kcal / goals.CaloriesBudget)
                : new("calories", "Calories in", $"{N(kcal)} kcal", ScoreStatus.Partial, $"{N(kcal - goals.CaloriesBudget)} kcal over your {N(goals.CaloriesBudget)} kcal budget.{unknownNote}", 1));
        else if (counted.Count > 0) items.Add(new("calories", "Calories in", $"{N(kcal)} kcal", ScoreStatus.Info, $"Set a daily budget in Settings to score it.{unknownNote}"));
        else if (goals.CaloriesBudget > 0) items.Add(new("calories", "Calories in", "—", ScoreStatus.NoData, entries.Count > 0 ? "Food was logged but none of it has calories. Add calories to your quick-add items in Settings." : "Nothing logged. Log food on the phone to track calories."));
        var burned = sessions.Sum(a => a.Calories ?? 0);
        if (burned > 0) items.Add(new("burned", "Activity calories", $"{N(burned)} kcal", ScoreStatus.Info, "Burned in recorded activities, as the watch estimates it. This is not your whole day's burn."));

        // Journal
        if (journal is { Words: > 0 })
        {
            var detail = new List<string> { journal.WritingMinutes >= 1 ? $"{N(Math.Round(journal.WritingMinutes))} min of writing" : "a short entry" };
            if (journal is { FeelingBefore: { } b, FeelingAfter: { } a }) detail.Add(a > b ? $"felt calmer after ({b} to {a})" : a < b ? $"felt less calm after ({b} to {a})" : $"calm unchanged ({b})");
            items.Add(new("journal", "Journal", $"{N(journal.Words)} words", ScoreStatus.Met, string.Join(", ", detail) + ".", 1));
        }
        else if (journal is { FeelingBefore: not null } or { FeelingAfter: not null }) items.Add(new("journal", "Journal", "Rated", ScoreStatus.Partial, "You rated how you felt but wrote nothing."));
        else items.Add(new("journal", "Journal", isToday ? "Not yet" : "Not written", ScoreStatus.Missed, "A few minutes of writing counts towards your timeline."));

        // For information only
        if (health.RestingHeartRate is { } resting) items.Add(new("resting", "Resting heart rate", $"{N(resting)} bpm", ScoreStatus.Info, "Lower is generally better, but it varies from day to day."));
        if (health.StressAverage is { } stress) items.Add(new("stress", "Stress", N(stress, "0.#"), ScoreStatus.Info, "Average of the watch's stress readings."));
        return new DayScore(day.Day, items);
    }
}
