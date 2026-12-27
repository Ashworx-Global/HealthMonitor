using System.Globalization;

namespace HealthMonitor.Core;

public enum FocusKind { Climb, HighEffortLowSpeed, LostPace, PeakEffort, Stop }

/// <summary>A stretch of a route worth working on. Indexes refer to the activity's track points.</summary>
public sealed record FocusArea(FocusKind Kind, string Title, string Metrics, string Advice, int StartIndex, int EndIndex, double StartMeters);

/// <summary>
/// Finds the stretches of a GPS route where training effort would pay off. Everything is relative to
/// the same activity (its own typical flat speed and heart-rate spread), so no profile or zones are
/// needed. The causes are only suggested: GPS data cannot tell a headwind or traffic from tired legs.
/// </summary>
public static class RouteFocus
{
    private const double StoppedMetersPerSecond = 0.6, MinStopSeconds = 60, MinSecondsLost = 10;
    private const int MaxAreas = 6;

    private sealed record Bin(int Start, int End, double Meters, double Seconds, double? Heart, double Grade)
    {
        public double Speed => Meters / Seconds;
    }

    public static List<FocusArea> Analyze(Activity activity)
    {
        var track = activity.Track;
        if (track is not { Count: >= 10 }) return [];
        var distance = CumulativeMeters(track);
        if (distance[^1] < 500) return [];

        var running = !activity.Sport.Contains("cycl", StringComparison.OrdinalIgnoreCase) && !activity.Sport.Contains("bik", StringComparison.OrdinalIgnoreCase);
        var bins = MakeBins(track, distance);
        if (bins.Count < 5) return [];

        var flat = bins.Where(b => Math.Abs(b.Grade) < 0.02).ToList();
        var typical = Percentile((flat.Count >= 5 ? flat : bins).Select(b => b.Speed), 0.5);
        var hearts = bins.Where(b => b.Heart is not null).Select(b => b.Heart!.Value).ToList();
        // Without a real spread in heart rate, "high effort" would only be picking out noise.
        var hasHeart = hearts.Count >= bins.Count / 2 && Percentile(hearts, 0.9) - Percentile(hearts, 0.1) >= 8;
        double high = hasHeart ? Percentile(hearts, 0.6) : double.MaxValue, peak = hasHeart ? Percentile(hearts, 0.9) : double.MaxValue;

        double Lost(List<Bin> g) => g.Sum(b => b.Seconds) - g.Sum(b => b.Meters) / typical;
        double Gain(List<Bin> g) => g.Sum(b => b.Grade * b.Meters);
        double AverageHeart(List<Bin> g) => g.Where(b => b.Heart is not null).Select(b => b.Heart!.Value).DefaultIfEmpty().Average();

        string Describe(List<Bin> g, string extra)
        {
            var meters = g.Sum(b => b.Meters);
            var heart = AverageHeart(g);
            return string.Join(" · ", new[] { Length(meters), extra, Speed(meters / g.Sum(b => b.Seconds), running), heart > 0 ? $"{heart:0} bpm" : "" }.Where(s => s.Length > 0));
        }

        var candidates = new List<FocusArea>();
        void Add(FocusKind kind, string title, string advice, List<Bin> g, string extra) =>
            candidates.Add(new FocusArea(kind, title, Describe(g, extra), advice, g[0].Start, g[^1].End, distance[g[0].Start]));

        foreach (var g in Groups(bins, b => b.Grade >= 0.03).Where(g => Gain(g) >= 10).OrderByDescending(Gain).Take(2))
            Add(FocusKind.Climb, "Climb", "Repeat this hill at a steady effort to build climbing strength.", g,
                FormattableString.Invariant($"+{Gain(g):0} m at {Gain(g) / g.Sum(b => b.Meters) * 100:0.0}%"));

        foreach (var g in Groups(bins, b => b.Heart >= high && b.Speed < typical * 0.9 && Math.Abs(b.Grade) < 0.03).Where(g => Lost(g) >= MinSecondsLost).OrderByDescending(Lost).Take(1))
            Add(FocusKind.HighEffortLowSpeed, "High effort, low speed", "Work on pacing: ease off earlier so speed holds here. Wind or surface may play a part.", g, $"{Duration(Lost(g))} lost");

        foreach (var g in Groups(bins, b => !(b.Heart >= high) && b.Speed < typical * 0.85 && Math.Abs(b.Grade) < 0.02).Where(g => Lost(g) >= MinSecondsLost).OrderByDescending(Lost).Take(2))
            Add(FocusKind.LostPace, "Lost pace", hasHeart ? "Heart rate had room to spare. Hold your pace here, if traffic and turns allow." : "Slower than your typical flat pace. Hold it here, if traffic and turns allow.", g, $"{Duration(Lost(g))} lost");

        foreach (var g in Groups(bins, b => b.Heart >= peak).OrderByDescending(g => g.Sum(b => b.Seconds * (b.Heart!.Value - peak + 1))).Take(1))
            Add(FocusKind.PeakEffort, "Hardest effort", "Your highest sustained heart rate. A good stretch for intervals.", g, "");

        if (LongestStop(track, distance) is { } stop)
            candidates.Add(new FocusArea(FocusKind.Stop, "Longest stop", $"{Duration(stop.Seconds)} standing still", "Avoid breaking your rhythm here, if the stop was a choice.", stop.Start, stop.End, distance[stop.Start]));

        // Candidates are in priority order; a stretch already called out is not called out twice.
        var chosen = new List<FocusArea>();
        foreach (var c in candidates)
        {
            var length = Math.Max(1, c.EndIndex - c.StartIndex);
            if (chosen.Count < MaxAreas && chosen.All(o => Math.Min(o.EndIndex, c.EndIndex) - Math.Max(o.StartIndex, c.StartIndex) <= length * 0.3)) chosen.Add(c);
        }
        return chosen.OrderBy(a => a.StartIndex).ToList();
    }

    /// <summary>Distance from the start to each track point, in metres.</summary>
    public static double[] CumulativeMeters(IReadOnlyList<TrackPoint> track)
    {
        var result = new double[track.Count];
        for (var i = 1; i < track.Count; i++) result[i] = result[i - 1] + Meters(track[i - 1], track[i]);
        return result;
    }

    private static double Meters(TrackPoint a, TrackPoint b)
    {
        const double rad = Math.PI / 180;
        double dLat = (b.Lat - a.Lat) * rad, dLon = (b.Lon - a.Lon) * rad;
        var h = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(a.Lat * rad) * Math.Cos(b.Lat * rad) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * 6371000 * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    private static bool Stopped(IReadOnlyList<TrackPoint> track, double[] distance, int i)
    {
        var seconds = track[i].ElapsedSeconds - track[i - 1].ElapsedSeconds;
        return seconds > 0 && (distance[i] - distance[i - 1]) / seconds < StoppedMetersPerSecond;
    }

    /// <summary>Cut the route into stretches of about 100 m or more, which smooths out GPS jitter. Standing still is left out.</summary>
    private static List<Bin> MakeBins(List<TrackPoint> track, double[] distance)
    {
        var target = Math.Max(100, distance[^1] / 80);
        var altitude = SmoothedAltitude(track, distance);
        var bins = new List<Bin>();
        for (var start = 0; start < track.Count - 1;)
        {
            double meters = 0, seconds = 0, heartSeconds = 0, heartSum = 0;
            var end = start;
            while (end < track.Count - 1 && meters < target)
            {
                end++;
                var dt = track[end].ElapsedSeconds - track[end - 1].ElapsedSeconds;
                if (dt <= 0 || Stopped(track, distance, end)) continue;
                meters += distance[end] - distance[end - 1];
                seconds += dt;
                if (track[end].HeartRateBpm is { } bpm) { heartSum += bpm * dt; heartSeconds += dt; }
            }
            // A short leftover at the finish is too small to judge.
            if (meters >= target / 2 && seconds > 0)
            {
                var grade = altitude is null ? 0 : (altitude[end] - altitude[start]) / meters;
                bins.Add(new Bin(start, end, meters, seconds, heartSeconds > 0 ? heartSum / heartSeconds : null, Math.Clamp(grade, -0.4, 0.4)));
            }
            start = end;
        }
        return bins;
    }

    /// <summary>Average altitude within 50 m either side, or null when the route has gaps in its altitude.</summary>
    private static double[]? SmoothedAltitude(List<TrackPoint> track, double[] distance)
    {
        if (track.Any(p => p.AltitudeMeters is null)) return null;
        var result = new double[track.Count];
        int from = 0, to = 0;
        double sum = 0;
        for (var i = 0; i < track.Count; i++)
        {
            while (to < track.Count && distance[to] <= distance[i] + 50) sum += track[to++].AltitudeMeters!.Value;
            while (distance[from] < distance[i] - 50) sum -= track[from++].AltitudeMeters!.Value;
            result[i] = sum / (to - from);
        }
        return result;
    }

    private static List<List<Bin>> Groups(List<Bin> bins, Func<Bin, bool> match)
    {
        var groups = new List<List<Bin>>();
        List<Bin>? current = null;
        foreach (var bin in bins)
        {
            if (!match(bin)) { current = null; continue; }
            if (current is null) groups.Add(current = []);
            current.Add(bin);
        }
        return groups;
    }

    private static (int Start, int End, double Seconds)? LongestStop(List<TrackPoint> track, double[] distance)
    {
        (int Start, int End, double Seconds)? best = null;
        for (var i = 1; i < track.Count; i++)
        {
            if (!Stopped(track, distance, i)) continue;
            var start = i - 1;
            while (i + 1 < track.Count && Stopped(track, distance, i + 1)) i++;
            var seconds = track[i].ElapsedSeconds - track[start].ElapsedSeconds;
            if (seconds >= MinStopSeconds && seconds > (best?.Seconds ?? 0)) best = (start, i, seconds);
        }
        return best;
    }

    private static double Percentile(IEnumerable<double> values, double p)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var at = (sorted.Count - 1) * p;
        var low = (int)at;
        return low + 1 < sorted.Count ? sorted[low] + (sorted[low + 1] - sorted[low]) * (at - low) : sorted[low];
    }

    private static string Length(double meters) => meters < 1000 ? $"{Math.Round(meters / 10) * 10:0} m" : string.Create(CultureInfo.InvariantCulture, $"{meters / 1000:0.0} km");
    private static string Duration(double seconds) => seconds < 60 ? $"{seconds:0} s" : $"{(int)Math.Round(seconds) / 60} min {(int)Math.Round(seconds) % 60} s";
    private static string Speed(double metersPerSecond, bool pace)
    {
        if (!pace) return string.Create(CultureInfo.InvariantCulture, $"{metersPerSecond * 3.6:0.0} km/h");
        var perKm = (int)Math.Round(1000 / metersPerSecond);
        return $"{perKm / 60}:{perKm % 60:00} /km";
    }
}
