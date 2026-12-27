using System.Security.Cryptography;
using Dynastream.Fit;
using IOFile = System.IO.File;

namespace HealthMonitor.Core;

public sealed record DecodedFit(SourceRef Source, List<Activity> Activities, List<HealthMetric> Health, List<Observation> Observations);

/// <summary>
/// Decodes a Garmin .fit file using Garmin's own FIT SDK (NuGet: Garmin.FIT.Sdk) and maps the
/// messages we care about — sessions, GPS records, daily monitoring, stress, breathing, resting heart
/// rate and sleep levels — onto the archive's domain model. Mirrors src/main/fit/decode.ts in the
/// original TypeScript app.
/// </summary>
public static class FitImporter
{
    public static async Task<DecodedFit> DecodeAsync(string path, CancellationToken ct = default) =>
        Decode(await IOFile.ReadAllBytesAsync(path, ct), Path.GetFileName(path), "import");

    public static DecodedFit Decode(byte[] bytes, string name, string kind)
    {
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var source = new SourceRef { Sha256 = sha256, OriginalName = name, Kind = kind };

        // Session messages summarize an activity, but GPS record messages for it are usually
        // decoded earlier in the file (or, for this PoC's own sample generator, could be either
        // order) — so sessions are buffered as plain data and only turned into Activity objects
        // (with their matching track points, by timestamp range) once decoding has finished.
        var sessions = new List<SessionMesg>();
        var health = new List<HealthMetric>();
        var observations = new List<Observation>();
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

        void AddReading(string kind, DateTimeOffset at, double? value, string unit, double min = 0, double max = double.MaxValue, string? activityType = null)
        {
            // Rounding undoes the noise of the SDK's 32-bit numbers (18.42 arrives as 18.4200000762939).
            if (value is { } v && v >= min && v <= max)
                health.Add(new HealthMetric { Kind = kind, Timestamp = at, Value = Math.Round(v, 3), Unit = unit, SourceHash = sha256, ActivityType = activityType });
        }
        static DateTimeOffset? At(Dynastream.Fit.DateTime? time) => time is null || time.GetTimeStamp() == 0 ? null : new DateTimeOffset(time.GetDateTime(), TimeSpan.Zero);

        // Most monitoring messages carry only the low 16 bits of the time, counted on from the last full one.
        uint? lastSeconds = null;
        broadcaster.MonitoringMesgEvent += (_, e) =>
        {
            var mon = new MonitoringMesg(e.mesg);
            if (mon.GetTimestamp() is { } full && full.GetTimeStamp() != 0) lastSeconds = full.GetTimeStamp();
            else if (mon.GetTimestamp16() is { } low && lastSeconds is { } last) lastSeconds = last + ((low - (last & 0xffff)) & 0xffff);
            else return;
            var at = At(new Dynastream.Fit.DateTime(lastSeconds.Value))!.Value;

            AddReading("active_calories", at, mon.GetActiveCalories(), "kcal");
            AddReading("monitor_distance", at, mon.GetDistance(), "m");
            AddReading("active_time", at, mon.GetActiveTime(), "seconds");
            AddReading("steps", at, mon.GetSteps(), "steps", activityType: mon.GetActivityType()?.ToString().ToLowerInvariant() ?? "unknown");
            AddReading("heart_rate", at, mon.GetHeartRate(), "bpm", 20, 250);
            AddReading("moderate_intensity_minutes", at, mon.GetModerateActivityMinutes(), "minutes", 1, 1440);
            AddReading("vigorous_intensity_minutes", at, mon.GetVigorousActivityMinutes(), "minutes", 1, 1440);
        };
        broadcaster.StressLevelMesgEvent += (_, e) =>
        {
            var stress = new StressLevelMesg(e.mesg);
            if (At(stress.GetStressLevelTime()) is { } at) AddReading("stress", at, stress.GetStressLevelValue(), "score", 0, 100);
        };
        broadcaster.MonitoringHrDataMesgEvent += (_, e) =>
        {
            var resting = new MonitoringHrDataMesg(e.mesg);
            if (At(resting.GetTimestamp()) is not { } at) return;
            AddReading("resting_heart_rate", at, resting.GetRestingHeartRate(), "bpm", 20, 250);
            AddReading("current_day_resting_heart_rate", at, resting.GetCurrentDayRestingHeartRate(), "bpm", 20, 250);
        };
        broadcaster.RespirationRateMesgEvent += (_, e) =>
        {
            var breathing = new RespirationRateMesg(e.mesg);
            if (At(breathing.GetTimestamp()) is { } at) AddReading("respiration_rate", at, breathing.GetRespirationRate(), "breaths/min", 0.01, 100);
        };
        broadcaster.SleepLevelMesgEvent += (_, e) =>
        {
            var sleep = new SleepLevelMesg(e.mesg);
            if (At(sleep.GetTimestamp()) is { } at && sleep.GetSleepLevel() is { } level)
                observations.Add(new Observation { Kind = $"sleep_level:{level.ToString().ToLowerInvariant()}", Timestamp = at, Value = 1, Unit = "event" });
        };

        using var stream = new MemoryStream(bytes);
        if (!decoder.IsFIT(stream) || !decoder.CheckIntegrity(stream))
            throw new InvalidDataException($"Not a valid FIT file: {name}");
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

        return new DecodedFit(source, activities, health, observations);
    }
}
