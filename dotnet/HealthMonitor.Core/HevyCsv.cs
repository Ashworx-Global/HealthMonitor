using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>
/// Reads Hevy's CSV export (Hevy → Settings → Export &amp; Import data → Export workouts), which free accounts have too.
/// One row per set; times are wall-clock times without a zone, read in the archive's time zone.
/// </summary>
public static partial class HevyCsv
{
    private const double PoundsToKg = 0.45359237, MilesToMeters = 1609.344;

    public static List<HevyWorkout> Read(string text, TimeZoneInfo zone)
    {
        var rows = Rows(text);
        if (rows.Count == 0) return [];
        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        foreach (var required in new[] { "title", "start_time", "end_time", "exercise_title" })
            if (!header.Contains(required)) throw new HevyException($"This is not a Hevy workout export: the column \"{required}\" is missing");
        string Get(List<string> row, string name) => header.IndexOf(name) is >= 0 and var i && i < row.Count ? row[i].Trim() : "";
        double? Number(List<string> row, string name) => double.TryParse(Get(row, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;

        var found = new List<HevyWorkout>();
        foreach (var group in rows.Skip(1).Where(r => r.Any(f => f.Trim().Length > 0)).GroupBy(r => string.Join('\0', Get(r, "title"), Get(r, "start_time"), Get(r, "end_time"))))
        {
            var first = group.First();
            var exercises = new List<StrengthExercise>();
            foreach (var row in group)
            {
                if (Get(row, "exercise_title") is not { Length: > 0 } name) continue;
                var index = (int)(Number(row, "set_index") ?? 0);
                // A new exercise starts when the name changes or the set numbers restart (the same exercise done twice).
                if (exercises.Count == 0 || exercises[^1].Title != name || index == 0 && exercises[^1].Sets.Count > 0)
                    exercises.Add(new StrengthExercise { Title = name, Notes = Get(row, "exercise_notes") is { Length: > 0 } notes ? notes : null });
                exercises[^1].Sets.Add(new StrengthSet
                {
                    Index = index, Type = Get(row, "set_type") is { Length: > 0 } type ? type : "normal",
                    WeightKg = Number(row, "weight_kg") ?? (Number(row, "weight_lbs") is { } pounds ? Math.Round(pounds * PoundsToKg, 2) : null),
                    Reps = (int?)Number(row, "reps"),
                    DistanceMeters = Number(row, "distance_meters") ?? Number(row, "distance_km") * 1000 ?? (Number(row, "distance_miles") is { } miles ? Math.Round(miles * MilesToMeters) : null),
                    DurationSeconds = Number(row, "duration_seconds"), Rpe = Number(row, "rpe"),
                });
            }
            // The export has no workout IDs, so one is made from what identifies a workout.
            var id = "csv-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(group.Key)))[..16];
            var workout = new StrengthWorkout
            {
                WorkoutId = id, Origin = "csv", Title = Get(first, "title") is { Length: > 0 } title ? title : "Workout",
                Description = Get(first, "description") is { Length: > 0 } about ? about : null,
                StartedAt = Time(Get(first, "start_time"), zone), EndedAt = Time(Get(first, "end_time"), zone), Exercises = exercises,
            };
            static string Line(List<string> fields) => string.Join(',', fields.Select(f => $"\"{f.Replace("\"", "\"\"")}\"")) + "\r\n";
            found.Add(new HevyWorkout(workout, Encoding.UTF8.GetBytes(Line(rows[0]) + string.Concat(group.Select(Line))), $"hevy-{id}.csv", "hevy-csv"));
        }
        return found.OrderBy(w => w.Workout.StartedAt).ToList();
    }

    /// <summary>CSV with quoted fields, doubled quotes, and commas or line breaks inside quotes.</summary>
    internal static List<List<string>> Rows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        text = text.TrimStart('\uFEFF');
        void EndRow() { row.Add(field.ToString()); field.Clear(); if (row.Count > 1 || row[0].Length > 0) rows.Add(row); row = []; }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (c is '\n' or '\r') { if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++; EndRow(); }
            else field.Append(c);
        }
        if (quoted) throw new HevyException("The CSV file ends in the middle of a quoted field. Export it again.");
        EndRow();
        return rows;
    }

    private static readonly string[] Formats =
    [
        "MMM d, yyyy, h:mm tt", "MMM d, yyyy, h:mm:ss tt", "MMM d yyyy, h:mm tt", // the app's current export
        "d MMM yyyy, H:mm", "d MMM yyyy, H:mm:ss", "d MMM yyyy H:mm", // older and other-language exports
        "yyyy-MM-dd H:mm", "yyyy-MM-dd H:mm:ss", "yyyy-MM-dd'T'H:mm", "yyyy-MM-dd'T'H:mm:ss",
    ];

    internal static DateTimeOffset Time(string text, TimeZoneInfo zone)
    {
        if (WithZone().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var exact)) return exact;
        // Newer exports put a narrow no-break space before AM/PM.
        text = Spaces().Replace(text.Trim(), " ");
        if (!DateTime.TryParseExact(text, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var wall)) throw new HevyException($"The time \"{text}\" in the CSV file was not understood");
        // The hour skipped when clocks go forward does not exist; read it as an hour later, as phones do.
        if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1);
        return new DateTimeOffset(wall, zone.GetUtcOffset(wall)).ToUniversalTime();
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T.*(Z|[+-]\d{2}:?\d{2})$")] private static partial Regex WithZone();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
