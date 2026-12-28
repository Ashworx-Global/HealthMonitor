using System.Globalization;

namespace HealthMonitor.Core;

/// <summary>
/// What you are aiming for each day, set in Settings and kept in goals.json. A goal of 0 is switched off: it is still
/// shown when there is a reading, but never counted as met or missed. These are your own targets, not medical advice.
/// </summary>
public sealed class Goals
{
    public int StepsGoal { get; init; } = DayScorecard.DefaultStepsGoal;
    /// <summary>Minutes of recorded activity per day.</summary>
    public int ActiveMinutes { get; init; } = DayScorecard.ActiveMinutesTarget;
    /// <summary>Millilitres of water per day. Only drinks named water are counted.</summary>
    public int WaterMl { get; init; } = 2000;
    /// <summary>Hours asleep per night, from the sleep the phone reads out of Health Connect.</summary>
    public double SleepHours { get; init; } = 7;
    /// <summary>The most calories you want to eat in a day. Off until you choose a number.</summary>
    public int CaloriesBudget { get; init; }

    public static readonly Goals Default = new();
    /// <summary>Only steps and activity time, as the scorecard worked before the other goals existed.</summary>
    public static Goals StepsOnly(int steps) => new() { StepsGoal = steps, WaterMl = 0, SleepHours = 0, CaloriesBudget = 0 };
}

public enum BadgeTier { None, Bronze, Silver, Gold, Platinum }

/// <summary>A day's badge and what it would take to earn the next one.</summary>
public sealed record DayBadge(BadgeTier Tier, int Met, int Scored, string Next)
{
    public string Name => Tier == BadgeTier.None ? "No badge yet" : $"{Tier} day";
}

/// <summary>Your badges over time: how many of each, and runs of days in a row that earned one.</summary>
public sealed record BadgeCollection(IReadOnlyDictionary<BadgeTier, int> Counts, int CurrentStreak, int BestStreak, int DaysEarned)
{
    public int Total => Counts.Where(c => c.Key != BadgeTier.None).Sum(c => c.Value);
}

/// <summary>
/// Badges reward completing and tracking. A day earns Bronze for two goals met, Silver for three, Gold for four, and
/// Platinum when every goal that was measured is met and at least five were measured. A goal with no reading cannot be
/// met, so logging more of your day (water, food, sleep, a journal entry) is what makes the higher badges possible.
/// </summary>
public static class Badges
{
    public const int Bronze = 2, Silver = 3, Gold = 4, PlatinumMeasured = 5;

    public static DayBadge ForDay(DayScore score)
    {
        var met = score.Met; var scored = score.Scored;
        var tier = scored >= PlatinumMeasured && met == scored ? BadgeTier.Platinum
            : met >= Gold ? BadgeTier.Gold
            : met >= Silver ? BadgeTier.Silver
            : met >= Bronze ? BadgeTier.Bronze : BadgeTier.None;
        var next = tier switch
        {
            BadgeTier.None => $"{Bronze - met} more goal{(Bronze - met == 1 ? "" : "s")} for Bronze",
            BadgeTier.Bronze => $"{Silver - met} more for Silver",
            BadgeTier.Silver => $"{Gold - met} more for Gold",
            BadgeTier.Gold when scored < PlatinumMeasured => $"Log {PlatinumMeasured - scored} more thing{(PlatinumMeasured - scored == 1 ? "" : "s")} (water, food, sleep or a journal entry) to make Platinum possible",
            BadgeTier.Gold => $"{scored - met} more goal{(scored - met == 1 ? "" : "s")} for Platinum",
            _ => "The top badge",
        };
        return new DayBadge(tier, met, scored, next);
    }

    /// <summary>Totals and streaks over the given days. The streak counts back from today, or from yesterday while today is still in progress.</summary>
    public static BadgeCollection Collect(IEnumerable<(DateOnly Day, DayBadge Badge)> days, DateOnly today)
    {
        var earned = days.Where(d => d.Badge.Tier != BadgeTier.None).OrderBy(d => d.Day).ToList();
        var counts = Enum.GetValues<BadgeTier>().ToDictionary(t => t, t => earned.Count(d => d.Badge.Tier == t));
        int best = 0, run = 0; DateOnly? previous = null;
        foreach (var (day, _) in earned)
        {
            run = previous is { } p && day == p.AddDays(1) ? run + 1 : 1;
            best = Math.Max(best, run); previous = day;
        }
        var days2 = earned.Select(d => d.Day).ToHashSet();
        var cursor = days2.Contains(today) ? today : today.AddDays(-1);
        var current = 0;
        while (days2.Contains(cursor)) { current++; cursor = cursor.AddDays(-1); }
        return new BadgeCollection(counts, current, best, earned.Count);
    }

    public static string Describe(BadgeTier tier) => tier switch
    {
        BadgeTier.Bronze => "two goals met",
        BadgeTier.Silver => "three goals met",
        BadgeTier.Gold => "four goals met",
        BadgeTier.Platinum => "everything measured was met, across five or more things",
        _ => "",
    };
}
