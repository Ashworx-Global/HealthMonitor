using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>
/// What a paired phone can send and fetch: sleep read from Health Connect, gym workouts, food and drink, and the list of
/// quick-add foods. Everything that comes in is checked. Every route is idempotent by id, so a phone that is unsure whether a sync arrived can safely send it again.
/// </summary>
public static class PhoneSync
{
    private const int MaxWorkouts = 50, MaxNutrition = 200, MaxSleep = 60, MaxDeletions = 200, MaxStages = 2000;
    private static readonly Regex Uuid = new("^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$", RegexOptions.Compiled);
    private static readonly Regex Instant = new(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,9})?)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.Compiled);
    private static readonly string[] SetKinds = ["warmup", "normal", "drop", "failure"];
    private static readonly string[] SleepStages = ["awake", "light", "deep", "rem", "sleeping"];

    /// <summary>Quick-add drinks the phone shows until a different list is saved as nutrition-library.json in the archive folder.</summary>
    public const string DefaultLibraryJson = """
    {"presets":[
      {"id":"water","name":"Water","category":"drink","servings":[{"label":"Glass","volumeMl":250},{"label":"Tin","volumeMl":330}]},
      {"id":"coffee","name":"Coffee","category":"drink","servings":[{"label":"Cup","volumeMl":250}]},
      {"id":"coke","name":"Coke","category":"drink","servings":[{"label":"Tin","volumeMl":330},{"label":"Glass","volumeMl":250}]},
      {"id":"coke-zero","name":"Coke Zero","category":"drink","servings":[{"label":"Tin","volumeMl":330},{"label":"Glass","volumeMl":250}]},
      {"id":"zip","name":"Zip","category":"drink","servings":[{"label":"Tin","volumeMl":330},{"label":"Glass","volumeMl":250}]},
      {"id":"zip-zero","name":"Zip Zero","category":"drink","servings":[{"label":"Tin","volumeMl":330},{"label":"Glass","volumeMl":250}]}],
     "mealTemplates":[]}
    """;

    /// <summary>Adds the phone routes to <paramref name="server"/>. <paramref name="zone"/> decides which calendar day a time falls on; by default the time zone in settings, else this computer's.</summary>
    public static void Register(CompanionServer server, ArchiveStore archive, Func<Task<TimeZoneInfo>>? zone = null, Func<DateTimeOffset>? now = null)
    {
        zone ??= () => Task.FromResult(AppSettings.Load().Zone);
        now ??= () => DateTimeOffset.UtcNow;
        server.MapPost("/v1/sleep", async (device, body) => Done(server, await Sleep(archive, await zone(), device, body, now())));
        server.MapPost("/v1/workouts", async (device, body) => Done(server, await Workouts(archive, await zone(), device, body, now())));
        server.MapPost("/v1/nutrition", async (device, body) => Done(server, await Nutrition(archive, await zone(), device, body, now())));
        server.MapPost("/v1/deletions", async (_, body) => Done(server, await Deletions(archive, await zone(), body)));
        server.MapGet("/v1/nutrition-library", _ => Task.FromResult(Library(archive)));
    }

    /// <summary>Tells open screens something arrived, once the reply is ready.</summary>
    private static object Done(CompanionServer server, Results results)
    {
        if (results.Changed) server.NotifyDataReceived();
        return new { results = results.List };
    }

    private sealed record Results(List<object> List, bool Changed);

    // ---- sleep ----

    private static async Task<Results> Sleep(ArchiveStore archive, TimeZoneInfo zone, PairedDevice device, JsonElement body, DateTimeOffset now)
    {
        var list = Array("sessions", body, MaxSleep);
        var results = new List<object>(); var changed = false;
        foreach (var raw in list)
        {
            var id = Id(raw);
            try
            {
                var session = ValidateSleep(raw, device, now);
                var day = DayOf(session.End, zone);
                var result = await archive.UpsertSleepAsync(day, session);
                changed |= result != "unchanged";
                results.Add(new { id, result });
            }
            catch (InvalidDataException e) { results.Add(new { id, error = e.Message }); }
        }
        return new Results(results, changed);
    }

    public static SleepSession ValidateSleep(JsonElement raw, PairedDevice device, DateTimeOffset now)
    {
        if (raw.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Sleep session must be an object");
        var id = Text(raw, "id", 120, required: true)!;
        var start = Time(raw, "startedAt"); var end = Time(raw, "endedAt");
        if (end <= start || end - start > TimeSpan.FromHours(24)) throw new InvalidDataException("Sleep must end after it starts and last under 24 hours");
        if (end > now.AddHours(24)) throw new InvalidDataException("Sleep ends in the future");
        var stages = new List<SleepStage>();
        if (raw.TryGetProperty("stages", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            if (list.GetArrayLength() > MaxStages) throw new InvalidDataException($"stages must be a list of up to {MaxStages}");
            foreach (var item in list.EnumerateArray())
            {
                var stage = Text(item, "stage", 20, required: true)!.ToLowerInvariant();
                if (!SleepStages.Contains(stage)) throw new InvalidDataException($"Unknown sleep stage \"{stage}\"");
                var s = Time(item, "startedAt"); var e = Time(item, "endedAt");
                // A stage that strays outside the night is clipped rather than trusted, so totals can never exceed the night.
                s = s < start ? start : s; e = e > end ? end : e;
                if (e > s) stages.Add(new SleepStage { Stage = stage, Start = s, End = e });
            }
        }
        return new SleepSession { Id = id, Start = start, End = end, Stages = stages.OrderBy(s => s.Start).ToList(), Device = Text(raw, "device", 80, required: false) ?? device.Name };
    }

    // ---- workouts ----

    private static async Task<Results> Workouts(ArchiveStore archive, TimeZoneInfo zone, PairedDevice device, JsonElement body, DateTimeOffset now)
    {
        var list = Array("workouts", body, MaxWorkouts);
        var results = new List<object>(); var changed = false;
        foreach (var raw in list)
        {
            var id = Id(raw);
            try
            {
                var (activity, workout) = ValidateWorkout(raw, device, now);
                var day = DayOf(activity.StartedAt, zone);
                var result = await archive.AddPhoneWorkoutAsync(day, activity);
                if (result == "updated") await CorrectSummaryAsync(archive, day);
                changed |= result != "unchanged";
                results.Add(new { id, result });
            }
            catch (InvalidDataException e) { results.Add(new { id, error = e.Message }); }
        }
        return new Results(results, changed);
    }

    public static (Activity Activity, StrengthWorkout Workout) ValidateWorkout(JsonElement raw, PairedDevice device, DateTimeOffset now)
    {
        if (raw.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Workout must be an object");
        if (!raw.TryGetProperty("schemaVersion", out var v) || v.ValueKind != JsonValueKind.Number || v.GetInt32() != 1) throw new InvalidDataException("Unsupported workout schemaVersion");
        var id = Text(raw, "id", 40, required: true)!;
        if (!Uuid.IsMatch(id)) throw new InvalidDataException("Workout id must be a lowercase UUID");
        var start = Time(raw, "startedAt"); var end = Time(raw, "endedAt");
        if (end < start || end - start > TimeSpan.FromHours(24)) throw new InvalidDataException("Workout must end after it starts and last under 24 hours");
        if (start > now.AddHours(24)) throw new InvalidDataException("Workout starts in the future");
        if (!raw.TryGetProperty("exercises", out var exercises) || exercises.ValueKind != JsonValueKind.Array || exercises.GetArrayLength() > 100) throw new InvalidDataException("exercises must be a list of up to 100");
        var list = new List<StrengthExercise>(); var n = 0;
        foreach (var e in exercises.EnumerateArray())
        {
            n++;
            if (e.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Exercise {n} is malformed");
            if (!e.TryGetProperty("sets", out var sets) || sets.ValueKind != JsonValueKind.Array || sets.GetArrayLength() > 100) throw new InvalidDataException($"Exercise {n}: sets must be a list of up to 100");
            var name = Text(e, "name", 80, required: true)!;
            var muscle = Text(e, "muscle", 40, required: false);
            var parsed = new List<StrengthSet>(); var j = 0;
            foreach (var s in sets.EnumerateArray())
            {
                j++;
                if (s.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Exercise {n} set {j} is malformed");
                var kind = Text(s, "kind", 20, required: false) ?? "normal";
                if (!SetKinds.Contains(kind)) throw new InvalidDataException($"Exercise {n} set {j}: unknown kind");
                var weight = Number(s, "weightKg", 1000); var reps = Number(s, "reps", 1000); var seconds = Number(s, "durationSeconds", 86400);
                parsed.Add(new StrengthSet { Index = j - 1, Type = kind == "warmup" ? "warmup" : kind == "drop" ? "dropset" : kind, WeightKg = weight, Reps = reps is { } r ? (int)Math.Round(r) : null, DurationSeconds = seconds });
            }
            list.Add(new StrengthExercise { Title = name, Notes = muscle, Sets = parsed });
        }
        var title = Text(raw, "name", 80, required: false) ?? "Workout";
        var workout = new StrengthWorkout { WorkoutId = id, Title = title, Description = Text(raw, "notes", 2000, required: false), Exercises = list };
        var activity = new Activity { Id = id, Sport = "strength_training", StartedAt = start, DurationSeconds = (end - start).TotalSeconds, Source = "phone", Workout = workout };
        return (activity, workout);
    }

    // ---- food and drink ----

    private static async Task<Results> Nutrition(ArchiveStore archive, TimeZoneInfo zone, PairedDevice device, JsonElement body, DateTimeOffset now)
    {
        var list = Array("entries", body, MaxNutrition);
        var results = new List<object>(); var changed = false;
        foreach (var raw in list)
        {
            var id = Id(raw);
            try
            {
                var entry = ValidateNutrition(raw, device, now);
                var result = await archive.AddCompanionEntryIfNewAsync(DayOf(entry.LoggedAt, zone), entry);
                changed |= result != "unchanged";
                results.Add(new { id, result });
            }
            catch (InvalidDataException e) { results.Add(new { id, error = e.Message }); }
        }
        return new Results(results, changed);
    }

    public static CompanionEntry ValidateNutrition(JsonElement raw, PairedDevice device, DateTimeOffset now)
    {
        if (raw.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Nutrition entry must be an object");
        if (!raw.TryGetProperty("schemaVersion", out var v) || v.ValueKind != JsonValueKind.Number || v.GetInt32() != 1) throw new InvalidDataException("Unsupported nutrition schemaVersion");
        var id = Text(raw, "id", 40, required: true)!;
        if (!Uuid.IsMatch(id)) throw new InvalidDataException("Nutrition entry id must be a lowercase UUID");
        var category = Text(raw, "category", 10, required: true)!;
        if (category is not ("drink" or "food")) throw new InvalidDataException("category must be \"drink\" or \"food\"");
        var at = Time(raw, "loggedAt");
        if (at > now.AddHours(24)) throw new InvalidDataException("loggedAt is in the future");
        double? volume = null;
        if (raw.TryGetProperty("volumeMl", out var vol) && vol.ValueKind != JsonValueKind.Null)
        {
            if (vol.ValueKind != JsonValueKind.Number || vol.GetDouble() is <= 0 or > 5000) throw new InvalidDataException("volumeMl must be a number between 0 and 5000");
            volume = Math.Round(vol.GetDouble());
        }
        double? calories = null;
        if (raw.TryGetProperty("calories", out var kc) && kc.ValueKind != JsonValueKind.Null)
        {
            if (kc.ValueKind != JsonValueKind.Number || kc.GetDouble() is < 0 or > 10000) throw new InvalidDataException("calories must be a number between 0 and 10000");
            calories = Math.Round(kc.GetDouble());
        }
        var name = Text(raw, "name", 80, required: true)!;
        var quantity = Text(raw, "quantity", 40, required: false);
        var amount = volume is { } ml ? $"{ml:0} ml" : quantity;
        return new CompanionEntry
        {
            Id = id, Kind = "nutrition", LoggedAt = at,
            Title = amount is null ? name : $"{name}, {amount}",
            Notes = Text(raw, "notes", 500, required: false),
            Device = Text(raw, "device", 80, required: false) ?? device.Name,
            Category = category, VolumeMl = volume is { } v2 ? (int)v2 : null, Calories = calories,
        };
    }

    // ---- deletions ----

    /// <summary>Workouts and food removed on the phone. Something that is not here counts as done, so a repeat is harmless.</summary>
    private static async Task<Results> Deletions(ArchiveStore archive, TimeZoneInfo zone, JsonElement body)
    {
        var list = Array("deletions", body, MaxDeletions);
        var results = new List<object>(); var days = new HashSet<DateOnly>();
        foreach (var raw in list)
        {
            var id = Id(raw);
            try
            {
                var kind = Text(raw, "kind", 20, required: true);
                if (kind is not ("workout" or "nutrition")) throw new InvalidDataException("kind must be \"workout\" or \"nutrition\"");
                if (!Uuid.IsMatch(id)) throw new InvalidDataException("id must be a lowercase UUID");
                var removedFrom = await archive.RemovePhoneItemAsync(DayOf(Time(raw, "at"), zone), id, kind == "workout");
                if (removedFrom is { } day) days.Add(day);
                results.Add(new { id, result = removedFrom is null ? "missing" : "deleted" });
            }
            catch (InvalidDataException e) { results.Add(new { id, error = e.Message }); }
        }
        foreach (var day in days) await CorrectSummaryAsync(archive, day);
        return new Results(results, days.Count > 0);
    }

    /// <summary>A day summary written earlier still describes what was there before, so its facts are redone. Your notes in it stay.</summary>
    private static async Task CorrectSummaryAsync(ArchiveStore archive, DateOnly day)
    {
        if (await archive.LoadSummaryAsync(day) is not null) await archive.RefreshSummaryAsync(day);
    }

    private static readonly JsonSerializerOptions CamelCase = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <summary>A drink or food on the phone's quick-add list, with the serving sizes it offers.</summary>
    public sealed class Preset
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Category { get; set; } = "drink";
        public List<Serving> Servings { get; set; } = [];
    }
    /// <summary>One serving size. Drinks have a volume; foods may have none, and the phone then logs the label itself ("1 breast").</summary>
    public sealed class Serving { public string Label { get; set; } = ""; public int? VolumeMl { get; set; } public int? Calories { get; set; } }
    public sealed class MealItem { public string Name { get; set; } = ""; public int? VolumeMl { get; set; } public string? Quantity { get; set; } public int? Calories { get; set; } }
    /// <summary>A meal logged in one tap: each item becomes its own entry on the phone.</summary>
    public sealed class MealCombo { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public List<MealItem> Items { get; set; } = []; }
    /// <summary>The quick-add list: single items with serving sizes, and meal combos.</summary>
    public sealed class NutritionLibrary
    {
        public List<Preset> Presets { get; set; } = [];
        public List<MealCombo> MealTemplates { get; set; } = [];
    }

    /// <summary>The quick-add list the phone gets: yours from nutrition-library.json in the archive folder, or the standard drinks.</summary>
    public static NutritionLibrary LoadLibrary(ArchiveStore archive)
    {
        var file = Path.Combine(archive.ArchiveRoot, "nutrition-library.json");
        try { if (File.Exists(file) && JsonSerializer.Deserialize<NutritionLibrary>(File.ReadAllText(file), CamelCase) is { } mine) return mine; }
        catch (Exception e) when (e is IOException or JsonException) { /* a damaged file falls back to the defaults rather than breaking the phone */ }
        return JsonSerializer.Deserialize<NutritionLibrary>(DefaultLibraryJson, CamelCase)!;
    }

    public static void SaveLibrary(ArchiveStore archive, NutritionLibrary library)
    {
        Directory.CreateDirectory(archive.ArchiveRoot);
        var file = Path.Combine(archive.ArchiveRoot, "nutrition-library.json");
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(library, CamelCase));
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>Puts something eaten on the phone's quick-add list. Returns what to tell the user.</summary>
    public static string OfferOnPhone(ArchiveStore archive, CompanionEntry entry)
    {
        var name = entry.Title.Length > 40 ? entry.Title[..40].TrimEnd() : entry.Title;
        // The phone's label is short: the amount without its weight.
        var label = (entry.Notes ?? "").Split(',')[0].Replace("1 × ", "", StringComparison.Ordinal).Trim();
        label = label.Length == 0 ? "Serving" : label.Length > 20 ? label[..20].TrimEnd() : label;
        var serving = new Serving { Label = char.ToUpperInvariant(label[0]) + label[1..], VolumeMl = entry.Category == "drink" ? entry.VolumeMl : null, Calories = entry.Calories is { } kcal ? (int)Math.Round(kcal) : null };
        var library = LoadLibrary(archive);
        if (library.Presets.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            var at = existing.Servings.FindIndex(s => s.Label.Equals(serving.Label, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) existing.Servings[at] = serving;
            else if (existing.Servings.Count < 6) existing.Servings.Add(serving);
            else return $"{name} already has six amounts on the phone. Remove one in Settings, Phone companion first.";
        }
        else if (library.Presets.Count >= 60) return "The phone's quick-add list is full (60 items). Remove one in Settings, Phone companion first.";
        else library.Presets.Add(new Preset { Id = NewPresetId(name, library.Presets), Name = name, Category = entry.Category == "drink" && serving.VolumeMl is > 0 ? "drink" : "food", Servings = [serving] });
        SaveLibrary(archive, library);
        return $"{name} will be a quick-add button on the phone after its next sync.";
    }

    /// <summary>Makes a short lowercase id from a name ("Coke Zero" becomes "coke-zero") that is not already used.</summary>
    public static string NewPresetId(string name, IEnumerable<Preset> existing) => NewId(name, existing.Select(p => p.Id));

    public static string NewId(string name, IEnumerable<string> taken)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length == 0) slug = "item";
        if (slug.Length > 36) slug = slug[..36].TrimEnd('-');
        var used = taken.ToHashSet();
        var id = slug; for (var n = 2; used.Contains(id); n++) id = $"{slug}-{n}";
        return id;
    }

    private static object Library(ArchiveStore archive) => JsonSerializer.SerializeToElement(LoadLibrary(archive), CamelCase);

    // ---- checking what came in ----

    private static List<JsonElement> Array(string name, JsonElement body, int max)
    {
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > max)
            throw new CompanionServer.HttpError(400, $"Send between 0 and {max} in \"{name}\"");
        return list.EnumerateArray().Select(e => e.Clone()).ToList();
    }

    private static string Id(JsonElement raw) => raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? (id.GetString() ?? "?")[..Math.Min(40, id.GetString()!.Length)] : "?";

    private static DateOnly DayOf(DateTimeOffset at, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

    private static string? Text(JsonElement o, string field, int max, bool required)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(field, out var v) || v.ValueKind is JsonValueKind.Null || (v.ValueKind == JsonValueKind.String && v.GetString() == ""))
            return required ? throw new InvalidDataException($"{field} is required") : null;
        if (v.ValueKind != JsonValueKind.String) throw new InvalidDataException($"{field} must be text");
        var clean = new string(v.GetString()!.Select(c => c < 32 || c == 127 ? ' ' : c).ToArray()).Trim();
        if (required && clean.Length == 0) throw new InvalidDataException($"{field} is required");
        if (clean.Length > max) throw new InvalidDataException($"{field} is longer than {max} characters");
        return clean.Length == 0 ? null : clean;
    }

    private static DateTimeOffset Time(JsonElement o, string field)
    {
        if (o.ValueKind != JsonValueKind.Object || !o.TryGetProperty(field, out var v) || v.ValueKind != JsonValueKind.String || !Instant.IsMatch(v.GetString()!)
            || !DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            throw new InvalidDataException($"{field} must be an ISO date-time with a time zone");
        return t.ToUniversalTime();
    }

    private static double? Number(JsonElement o, string field, double max)
    {
        if (!o.TryGetProperty(field, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.Number || v.GetDouble() < 0 || v.GetDouble() > max) throw new InvalidDataException($"{field} must be a number between 0 and {max}");
        return Math.Round(v.GetDouble(), 2);
    }
}
