using System.Security.Cryptography;
using Dynastream.Fit;
using IOFile = System.IO.File;

namespace HealthMonitor.Core;

public sealed record DecodedFit(SourceRef Source, List<Activity> Activities, List<HealthMetric> Health);

/// <summary>
/// Decodes a Garmin .fit file using Garmin's own FIT SDK (NuGet: Garmin.FIT.Sdk) and maps the
/// messages we care about for this PoC — session summaries and daily monitoring — onto the
/// archive's domain model. Mirrors src/main/fit/decode.ts in the original TypeScript app, but
/// only covers session + monitoring messages (no GPS tracks, no sleep/stress) for this PoC.
/// </summary>
public static class FitImporter
{
    public static async Task<DecodedFit> DecodeAsync(string path, CancellationToken ct = default)
    {
        var bytes = await IOFile.ReadAllBytesAsync(path, ct);
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var source = new SourceRef { Sha256 = sha256, OriginalName = Path.GetFileName(path), Kind = "import" };

        var activities = new List<Activity>();
        var health = new List<HealthMetric>();
        var sessionIndex = 0;

        var decoder = new Decode();
        var broadcaster = new MesgBroadcaster();
        decoder.MesgEvent += broadcaster.OnMesg;
        decoder.MesgDefinitionEvent += broadcaster.OnMesgDefinition;

        broadcaster.SessionMesgEvent += (_, e) =>
        {
            var session = new SessionMesg(e.mesg);
            var startTimestamp = session.GetStartTime()?.GetTimeStamp();
            if (startTimestamp is null or 0) return;
            var startedAt = session.GetStartTime()!.GetDateTime();
            activities.Add(new Activity
            {
                Id = $"{sha256}:{sessionIndex++}",
                SourceHash = sha256,
                Sport = session.GetSport()?.ToString() ?? "unknown",
                StartedAt = new DateTimeOffset(startedAt, TimeSpan.Zero),
                DurationSeconds = session.GetTotalTimerTime() ?? session.GetTotalElapsedTime() ?? 0,
                DistanceMeters = session.GetTotalDistance(),
                AvgHeartRateBpm = session.GetAvgHeartRate(),
                MaxHeartRateBpm = session.GetMaxHeartRate(),
                Calories = session.GetTotalCalories(),
                AscentMeters = session.GetTotalAscent(),
            });
        };

        broadcaster.MonitoringMesgEvent += (_, e) =>
        {
            var mon = new MonitoringMesg(e.mesg);
            var timestamp = mon.GetTimestamp();
            if (timestamp is null || timestamp.GetTimeStamp() == 0) return;
            var at = new DateTimeOffset(timestamp.GetDateTime(), TimeSpan.Zero);

            var steps = mon.GetSteps();
            if (steps is not null) health.Add(new HealthMetric { Kind = "steps", Timestamp = at, Value = steps.Value, Unit = "steps", SourceHash = sha256 });

            var activeCalories = mon.GetActiveCalories();
            if (activeCalories is not null) health.Add(new HealthMetric { Kind = "active_calories", Timestamp = at, Value = activeCalories.Value, Unit = "kcal", SourceHash = sha256 });

            var heartRate = mon.GetHeartRate();
            if (heartRate is >= 20 and <= 250) health.Add(new HealthMetric { Kind = "heart_rate", Timestamp = at, Value = heartRate.Value, Unit = "bpm", SourceHash = sha256 });
        };

        await using var stream = IOFile.OpenRead(path);
        if (!decoder.IsFIT(stream) || !decoder.CheckIntegrity(stream))
            throw new InvalidDataException($"Not a valid FIT file: {path}");
        decoder.Read(stream);

        return new DecodedFit(source, activities, health);
    }
}
