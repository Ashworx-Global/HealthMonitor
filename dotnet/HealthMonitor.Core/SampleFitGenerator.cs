using Dynastream.Fit;
using IOFile = System.IO.File;

namespace HealthMonitor.Core;

/// <summary>
/// Writes a tiny synthetic .fit file (one running session with a GPS loop + a few monitoring
/// readings) using Garmin's own FIT encoder. Used by the smoke test and by the MAUI/Avalonia
/// UIs' "Import sample data" action, since this PoC has no real Garmin device or Garmin Connect
/// export to pull from.
/// </summary>
public static class SampleFitGenerator
{
    private const string FilePrefix = "healthmonitor-sample-";
    /// <summary>True for made-up data from this generator, so the UI never passes it off as a real activity.</summary>
    public static bool IsSample(SourceRef source) => source.OriginalName.StartsWith(FilePrefix, StringComparison.Ordinal);

    /// <summary>True when the day holds anything recorded for real, such as files from a watch or a Hevy workout.</summary>
    public static bool HasRealData(DayData day) => day.Sources.Any(s => !IsSample(s) && s.Kind != "hevy-sample");

    /// <summary>Real data replaces the made-up run: a day never shows or counts both.</summary>
    internal static DayData DropIfReal(DayData day)
    {
        if (!HasRealData(day)) return day;
        var samples = day.Sources.Where(IsSample).Select(s => s.Sha256).ToHashSet<string?>();
        if (samples.Count == 0) return day;
        day.Activities.RemoveAll(a => samples.Contains(a.SourceHash));
        day.Health.RemoveAll(h => samples.Contains(h.SourceHash));
        day.Sources.RemoveAll(IsSample);
        return day;
    }

    /// <summary>True for a saved summary that was written while the made-up run was on its day.</summary>
    internal static bool IsMentionedIn(string summary) => summary.Contains(FilePrefix, StringComparison.Ordinal);

    public static string WriteToTempFile(System.DateTime? day = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{FilePrefix}{Guid.NewGuid():N}.fit");
        using var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
        var encoder = new Encode(ProtocolVersion.V20);
        encoder.Open(stream);

        var fileId = new FileIdMesg();
        fileId.SetType(Dynastream.Fit.File.Activity);
        fileId.SetManufacturer(Manufacturer.Development);
        fileId.SetProduct(0);
        fileId.SetTimeCreated(new Dynastream.Fit.DateTime(System.DateTime.UtcNow));
        encoder.Write(fileId);

        var baseDay = (day ?? System.DateTime.UtcNow).Date;
        var startTime = new Dynastream.Fit.DateTime(baseDay.AddHours(7));

        var session = new SessionMesg();
        session.SetStartTime(startTime);
        session.SetTimestamp(startTime);
        session.SetSport(Sport.Running);
        session.SetTotalTimerTime(1800f);
        session.SetTotalDistance(5000f);
        session.SetAvgHeartRate(142);
        session.SetMaxHeartRate(168);
        session.SetTotalCalories(410);
        session.SetTotalAscent(32);
        encoder.Write(session);

        // A short run near Hyde Park, London: out along a path, a loop round a block at the
        // turnaround, then back — straight legs and corners rather than a perfect circle, so it
        // reads as a real GPS trace rather than an obviously synthetic shape. Waypoints are
        // (t, dLat, dLon) offsets from startLat/startLon; points below are interpolated between
        // them piecewise-linearly by elapsed fraction t.
        const double startLat = 51.5073, startLon = -0.1657;
        (double T, double DLat, double DLon)[] waypoints =
        [
            (0.00, 0.0000, 0.0000),
            (0.22, 0.0058, 0.0048),
            (0.38, 0.0090, 0.0030),
            (0.48, 0.0100, -0.0010),
            (0.58, 0.0078, -0.0048),
            (0.68, 0.0095, 0.0038),
            (0.78, 0.0062, 0.0075),
            (1.00, 0.0006, 0.0004),
        ];

        (double Lat, double Lon) Interpolate(double t)
        {
            var seg = 0;
            while (seg < waypoints.Length - 2 && waypoints[seg + 1].T < t) seg++;
            var (t0, lat0, lon0) = waypoints[seg];
            var (t1, lat1, lon1) = waypoints[seg + 1];
            var f = t1 > t0 ? (t - t0) / (t1 - t0) : 0;
            return (lat0 + (lat1 - lat0) * f, lon0 + (lon1 - lon0) * f);
        }

        const int pointCount = 24;
        for (var i = 0; i < pointCount; i++)
        {
            var t = i / (double)(pointCount - 1);
            var (dLat, dLon) = Interpolate(t);
            var record = new RecordMesg();
            record.SetTimestamp(new Dynastream.Fit.DateTime(startTime.GetDateTime().AddSeconds(i * 75)));
            record.SetPositionLat((int)((startLat + dLat) * (1L << 31) / 180.0));
            record.SetPositionLong((int)((startLon + dLon) * (1L << 31) / 180.0));
            record.SetEnhancedAltitude((float)(35 + 8 * Math.Sin(t * Math.PI * 2)));
            // Ramp effort up through the first half of the run, then ease back off.
            var effort = t < 0.5 ? t * 2 : (1 - t) * 2;
            record.SetHeartRate((byte)(125 + effort * 45));
            encoder.Write(record);
        }

        for (var i = 0; i < 3; i++)
        {
            var mon = new MonitoringMesg();
            mon.SetTimestamp(new Dynastream.Fit.DateTime(startTime.GetDateTime().AddMinutes(i * 10)));
            mon.SetSteps((uint)(1000 * (i + 1)));
            mon.SetActiveCalories((ushort)(50 * (i + 1)));
            mon.SetHeartRate((byte)(130 + i * 5));
            encoder.Write(mon);
        }

        encoder.Close();
        return path;
    }
}
