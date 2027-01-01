namespace HealthMonitor.Core;

/// <summary>One recorded activity (a Garmin session, or a workout logged on the phone companion).</summary>
public sealed class Activity
{
    public required string Id { get; init; }
    public required string Sport { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public double DurationSeconds { get; init; }
    public double? DistanceMeters { get; init; }
    public double? AvgHeartRateBpm { get; init; }
    public double? MaxHeartRateBpm { get; init; }
    public double? Calories { get; init; }
    public double? AscentMeters { get; init; }
    public string? SourceHash { get; init; }
    /// <summary>GPS route, decoded from the FIT file's record messages. Null when the activity has no GPS (e.g. an indoor session).</summary>
    public List<TrackPoint>? Track { get; init; }
    /// <summary>'hevy' for a workout logged only in Hevy; null for watch-recorded activities.</summary>
    public string? Source { get; init; }
    /// <summary>Sets and reps from Hevy, attached to this activity — from a real Hevy API import (<see cref="HevySync"/>) or, for offline demo purposes, the synthetic sample-data generator.</summary>
    public StrengthWorkout? Workout { get; set; }
}

/// <summary>One set of an exercise: Hevy's normal/warmup/dropset/failure set types, weight, reps, etc.</summary>
public sealed class StrengthSet
{
    public required int Index { get; init; }
    public required string Type { get; init; }
    public double? WeightKg { get; init; }
    public int? Reps { get; init; }
    public double? DistanceMeters { get; init; }
    public double? DurationSeconds { get; init; }
    public double? Rpe { get; init; }
}

/// <summary>One exercise within a <see cref="StrengthWorkout"/>, with its logged sets.</summary>
public sealed class StrengthExercise
{
    public required string Title { get; init; }
    public string? Notes { get; init; }
    public List<StrengthSet> Sets { get; init; } = [];
}

/// <summary>A gym workout logged in Hevy, normalized from the API or a CSV export.</summary>
public sealed class StrengthWorkout
{
    public required string WorkoutId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    /// <summary>"api" or "csv" for a workout from Hevy; null for one logged on the phone.</summary>
    public string? Origin { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? EndedAt { get; init; }
    public List<StrengthExercise> Exercises { get; init; } = [];
    public int TotalSets => Exercises.Sum(e => e.Sets.Count);
    public int TotalReps => Exercises.Sum(e => e.Sets.Sum(s => s.Reps ?? 0));
    /// <summary>Sum of weight × reps over every set that has both, in kilograms.</summary>
    public double VolumeKg => Exercises.Sum(e => e.Sets.Sum(s => s.WeightKg is { } w && s.Reps is { } r ? w * r : 0));
}

/// <summary>One GPS reading along an activity's route.</summary>
public sealed class TrackPoint
{
    public required double Lat { get; init; }
    public required double Lon { get; init; }
    public required double ElapsedSeconds { get; init; }
    public double? HeartRateBpm { get; init; }
    public double? AltitudeMeters { get; init; }
}

/// <summary>A single timestamped reading, e.g. steps or heart rate, decoded from a FIT monitoring file.</summary>
public sealed class HealthMetric
{
    public required string Kind { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public required double Value { get; init; }
    public required string Unit { get; init; }
    public string? SourceHash { get; init; }
    /// <summary>For steps: walking, running and so on, because the watch keeps a running total for each.</summary>
    public string? ActivityType { get; set; }
}

/// <summary>A timestamped event such as a sleep level.</summary>
public sealed class Observation
{
    public required string Kind { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public double Value { get; init; }
    public required string Unit { get; init; }
}

/// <summary>A workout or meal entry posted by the phone companion app over the local HTTP sync, or food added on this computer.</summary>
public sealed class CompanionEntry
{
    public required string Id { get; init; }
    public required string Kind { get; init; } // "workout" | "nutrition"
    public required DateTimeOffset LoggedAt { get; init; }
    public required string Title { get; init; }
    public string? Notes { get; init; }
    public string? Device { get; init; }
    /// <summary>"drink" or "food" for nutrition entries.</summary>
    public string? Category { get; init; }
    public int? VolumeMl { get; init; }
    /// <summary>Calories for this entry when the quick-add item had them. Unknown is null, never zero.</summary>
    public double? Calories { get; init; }
    // The rest is only known for food added on this computer, or corrected here.
    /// <summary>One of <see cref="Meals.All"/>.</summary>
    public string? Meal { get; init; }
    /// <summary>What it weighed, or its millilitres for a drink.</summary>
    public double? Grams { get; init; }
    public double? ProteinG { get; init; }
    public double? CarbsG { get; init; }
    public double? FatG { get; init; }
    /// <summary>One of <see cref="CalorieSource"/>.</summary>
    public string? CaloriesFrom { get; init; }
}

/// <summary>One stretch of a night in a single stage: awake, light, deep, rem, or sleeping when the source does not say which.</summary>
public sealed class SleepStage
{
    public required string Stage { get; init; }
    public required DateTimeOffset Start { get; init; }
    public required DateTimeOffset End { get; init; }
}

/// <summary>
/// A night's sleep as the phone read it from Health Connect, where Garmin Connect writes it. Kept on the day the sleep
/// ended. The watch's own files hold no sleep stages, so this is the only verified source of sleep.
/// </summary>
public sealed class SleepSession
{
    public required string Id { get; init; }
    public required DateTimeOffset Start { get; init; }
    public required DateTimeOffset End { get; init; }
    public List<SleepStage> Stages { get; init; } = [];
    public string? Device { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public TimeSpan InBed => End - Start;
    /// <summary>Time asleep: every stage except awake. With no stages at all the whole session is taken as sleep, as the source recorded it.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public TimeSpan Asleep => Stages.Count == 0 ? InBed : TimeSpan.FromTicks(Stages.Where(s => s.Stage != "awake").Sum(s => (s.End - s.Start).Ticks));
    public TimeSpan In(string stage) => TimeSpan.FromTicks(Stages.Where(s => s.Stage == stage).Sum(s => (s.End - s.Start).Ticks));
}

/// <summary>Which FIT file a decoded activity or metric came from.</summary>
public sealed class SourceRef
{
    public required string Sha256 { get; init; }
    public required string OriginalName { get; init; }
    public required string Kind { get; init; }
}

/// <summary>Everything known about one calendar day, serialized as the archive's <c>day.json</c>.</summary>
public sealed class DayData
{
    public int SchemaVersion { get; init; } = 1;
    public required string Day { get; init; } // yyyy-MM-dd
    public List<Activity> Activities { get; init; } = [];
    public List<HealthMetric> Health { get; init; } = [];
    public List<Observation> Observations { get; init; } = [];
    public List<CompanionEntry> CompanionEntries { get; init; } = [];
    /// <summary>Sleep that ended on this day, from the phone.</summary>
    public List<SleepSession> Sleep { get; init; } = [];
    public List<SourceRef> Sources { get; init; } = [];
}
