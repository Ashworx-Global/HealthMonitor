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
    public static string WriteToTempFile(System.DateTime? day = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"healthmonitor-sample-{Guid.NewGuid():N}.fit");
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

        // A short out-and-back loop near Hyde Park, London, with heart rate ramping up then
        // easing off, so RouteMapView has something to colour by effort.
        const double startLat = 51.5073, startLon = -0.1657;
        const int pointCount = 24;
        for (var i = 0; i < pointCount; i++)
        {
            var t = i / (double)(pointCount - 1);
            var angle = t * 2 * Math.PI;
            var record = new RecordMesg();
            record.SetTimestamp(new Dynastream.Fit.DateTime(startTime.GetDateTime().AddSeconds(i * 75)));
            record.SetPositionLat((int)((startLat + 0.01 * Math.Sin(angle)) * (1L << 31) / 180.0));
            record.SetPositionLong((int)((startLon + 0.012 * (1 - Math.Cos(angle))) * (1L << 31) / 180.0));
            record.SetEnhancedAltitude((float)(35 + 8 * Math.Sin(angle * 2)));
            // Ramp effort up through the first half of the loop, then ease back off.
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
