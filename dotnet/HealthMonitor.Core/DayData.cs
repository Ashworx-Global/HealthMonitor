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
}

/// <summary>One GPS reading along an activity's route (equivalent of the TS app's TrackPoint tuple).</summary>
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
}

/// <summary>A workout or meal entry posted by the phone companion app over the local HTTP sync.</summary>
public sealed class CompanionEntry
{
    public required string Id { get; init; }
    public required string Kind { get; init; } // "workout" | "nutrition"
    public required DateTimeOffset LoggedAt { get; init; }
    public required string Title { get; init; }
    public string? Notes { get; init; }
    public string? Device { get; init; }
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
    public List<CompanionEntry> CompanionEntries { get; init; } = [];
    public List<SourceRef> Sources { get; init; } = [];
}
