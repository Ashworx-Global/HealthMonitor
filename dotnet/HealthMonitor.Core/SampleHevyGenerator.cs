namespace HealthMonitor.Core;

/// <summary>
/// Builds a synthetic Hevy strength workout <see cref="Activity"/> directly in memory, for the
/// desktop UI's "Import sample Hevy workout" action. Unlike <see cref="SampleFitGenerator"/>,
/// this has no file round-trip to decode: real Hevy data arrives over its API or a CSV export,
/// neither of which this PoC implements (see README), so there is no decoder to exercise here —
/// only the day-archive merge and the Avalonia UI's rendering of exercises/sets/volume.
/// </summary>
public static class SampleHevyGenerator
{
    public static Activity CreateSampleWorkout(DateOnly day)
    {
        var start = new DateTimeOffset(day.Year, day.Month, day.Day, 18, 15, 0, TimeSpan.Zero);
        var exercises = new List<StrengthExercise>
        {
            new()
            {
                Title = "Barbell Back Squat",
                Sets =
                [
                    new StrengthSet { Index = 0, Type = "warmup", WeightKg = 60, Reps = 8 },
                    new StrengthSet { Index = 1, Type = "normal", WeightKg = 100, Reps = 5, Rpe = 7 },
                    new StrengthSet { Index = 2, Type = "normal", WeightKg = 110, Reps = 5, Rpe = 8 },
                    new StrengthSet { Index = 3, Type = "normal", WeightKg = 110, Reps = 5, Rpe = 8.5 },
                ],
            },
            new()
            {
                Title = "Bench Press",
                Sets =
                [
                    new StrengthSet { Index = 0, Type = "normal", WeightKg = 70, Reps = 8, Rpe = 7 },
                    new StrengthSet { Index = 1, Type = "normal", WeightKg = 75, Reps = 6, Rpe = 8 },
                    new StrengthSet { Index = 2, Type = "dropset", WeightKg = 60, Reps = 10, Rpe = 9 },
                ],
            },
            new()
            {
                Title = "Romanian Deadlift",
                Notes = "Tempo 3-1-1",
                Sets =
                [
                    new StrengthSet { Index = 0, Type = "normal", WeightKg = 90, Reps = 8 },
                    new StrengthSet { Index = 1, Type = "normal", WeightKg = 90, Reps = 8 },
                    new StrengthSet { Index = 2, Type = "failure", WeightKg = 90, Reps = 6 },
                ],
            },
        };

        var workout = new StrengthWorkout
        {
            WorkoutId = $"sample-hevy-{day:yyyy-MM-dd}",
            Title = "Leg & push day",
            Description = "Synthetic sample workout — this PoC has no real Hevy import.",
            Exercises = exercises,
        };

        return new Activity
        {
            Id = $"hevy:{workout.WorkoutId}",
            Sport = "Strength training",
            StartedAt = start,
            DurationSeconds = 50 * 60,
            AvgHeartRateBpm = 118,
            MaxHeartRateBpm = 151,
            Calories = 380,
            Source = "hevy",
            Workout = workout,
        };
    }
}
