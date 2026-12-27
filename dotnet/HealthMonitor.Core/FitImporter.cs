using System.Security.Cryptography;
using Dynastream.Fit;
using IOFile = System.IO.File;

namespace HealthMonitor.Core;

public sealed record DecodedFit(SourceRef Source, List<Activity> Activities, List<HealthMetric> Health);

/// <summary>
/// Decodes a Garmin .fit file using Garmin's own FIT SDK (NuGet: Garmin.FIT.Sdk) and maps the
/// messages we care about for this PoC — session summaries, GPS record messages, and daily
/// monitoring — onto the archive's domain model. Mirrors src/main/fit/decode.ts in the original
/// TypeScript app, but only covers session + record + monitoring messages (no sleep/stress) for
/// this PoC.
/// </summary>
public static class FitImporter
{
    public static async Task<DecodedFit> DecodeAsync(string path, CancellationToken ct = default)
    {
        var bytes = await IOFile.ReadAllBytesAsync(path, ct);
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var source = new SourceRef { Sha256 = sha256, OriginalName = Path.GetFileName(path), Kind = "import" };

        // Session messages summarize an activity, but GPS record messages for it are usually
        // decoded earlier in the file (or, for this PoC's own sample generator, could be either
        // order) — so sessions are buffered as plain data and only turned into Activity objects
        // (with their matching track points, by timestamp range) once decoding has finished.
        var sessions = new List<SessionMesg>();
        var health = new List<HealthMetric>();
        var trackPoints = new List<TrackPoint>();

        const double semicirclesToDegrees = 180.0 / (1L << 31);

        var decoder = new Decode();
        var broadcaster = new MesgBroadcaster();
        decoder.MesgEvent += broadcaster.OnMesg;
        decoder.MesgDefinitionEvent += broadcaster.OnMesgDefinition;

        broadcaster.SessionMesgEvent += (_, e) => sessions.Add(new SessionMesg(e.mesg));

        broadcaster.RecordMesgEvent += (_, e) =>
        {
            var record = new RecordMesg(e.mesg);
            var lat = record.GetPositionLat();
            var lon = record.GetPositionLong();
            var timestamp = record.GetTimestamp();
            if (lat is null || lon is null || timestamp is null || timestamp.GetTimeStamp() == 0) return;
            trackPoints.Add(new TrackPoint
            {
                Lat = lat.Value * semicirclesToDegrees,
                Lon = lon.Value * semicirclesToDegrees,
                ElapsedSeconds = new DateTimeOffset(timestamp.GetDateTime(), TimeSpan.Zero).ToUnixTimeSeconds(),
                HeartRateBpm = record.GetHeartRate(),
                AltitudeMeters = record.GetEnhancedAltitude() ?? record.GetAltitude(),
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

        var activities = new List<Activity>();
        var sessionIndex = 0;
        foreach (var session in sessions)
        {
            var startTimestamp = session.GetStartTime()?.GetTimeStamp();
            if (startTimestamp is null or 0) continue;
            var startedAt = new DateTimeOffset(session.GetStartTime()!.GetDateTime(), TimeSpan.Zero);
            var durationSeconds = session.GetTotalTimerTime() ?? session.GetTotalElapsedTime() ?? 0;
            var startUnix = startedAt.ToUnixTimeSeconds();
            var endUnix = startUnix + (long)durationSeconds;
            var track = trackPoints
                .Where(p => p.ElapsedSeconds >= startUnix && p.ElapsedSeconds <= endUnix)
                .OrderBy(p => p.ElapsedSeconds)
                .Select(p => new TrackPoint { Lat = p.Lat, Lon = p.Lon, ElapsedSeconds = p.ElapsedSeconds - startUnix, HeartRateBpm = p.HeartRateBpm, AltitudeMeters = p.AltitudeMeters })
                .ToList();
            activities.Add(new Activity
            {
                Id = $"{sha256}:{sessionIndex++}",
                SourceHash = sha256,
                Sport = session.GetSport()?.ToString() ?? "unknown",
                StartedAt = startedAt,
                DurationSeconds = durationSeconds,
                DistanceMeters = session.GetTotalDistance(),
                AvgHeartRateBpm = session.GetAvgHeartRate(),
                MaxHeartRateBpm = session.GetMaxHeartRate(),
                Calories = session.GetTotalCalories(),
                AscentMeters = session.GetTotalAscent(),
                Track = track.Count > 1 ? track : null,
            });
        }

        return new DecodedFit(source, activities, health);
    }
}
