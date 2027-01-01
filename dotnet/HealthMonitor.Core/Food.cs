using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>A usual amount of a food, such as a slice or a mug, and what it weighs (or its millilitres, for a drink).</summary>
public sealed record FoodPortion(string Label, double Grams);

/// <summary>A food that can be looked up. Its energy and nutrients are per 100 g, or per 100 ml for a drink.</summary>
public sealed class Food
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Brand { get; init; }
    /// <summary>Shops whose own brand it is, or where somebody reported buying it. Empty for most.</summary>
    public List<string> Shops { get; init; } = [];
    public bool Drink { get; init; }
    public double Kcal { get; init; }
    public double? Protein { get; init; }
    public double? Carbs { get; init; }
    public double? Fat { get; init; }
    public List<FoodPortion> Portions { get; init; } = [];
    /// <summary>Saved per serving, without knowing its weight: one serving then counts as 100.</summary>
    public bool NoWeight { get; init; }
    /// <summary>Other words people type for it. Never shown.</summary>
    public string Words { get; init; } = "";

    [System.Text.Json.Serialization.JsonIgnore] public bool Mine => Id.StartsWith("m-", StringComparison.Ordinal);
    [System.Text.Json.Serialization.JsonIgnore] public bool Product => Id.StartsWith("p-", StringComparison.Ordinal);
}

/// <summary>Where an entry's calories came from, so that an estimate is never mistaken for a looked-up number.</summary>
public static class CalorieSource
{
    public const string List = "list", Ai = "ai", You = "you";
}

public static class Meals
{
    public const string Breakfast = "breakfast", Lunch = "lunch", Supper = "supper", Snacks = "snacks";
    public static readonly string[] All = [Breakfast, Lunch, Supper, Snacks];

    public static string Name(string meal) => meal switch { Breakfast => "Breakfast", Lunch => "Lunch", Supper => "Supper", _ => "Snacks and drinks" };

    public static string At(TimeOnly time) => time.Hour switch { >= 4 and < 11 => Breakfast, >= 12 and < 15 => Lunch, >= 17 and < 22 => Supper, _ => Snacks };

    /// <summary>The meal an entry was logged under, or a guess from its time. A drink on its own is not a meal.</summary>
    public static string Of(CompanionEntry entry, TimeZoneInfo zone) =>
        entry.Meal is { } meal && All.Contains(meal) ? meal : entry.Category == "drink" ? Snacks : At(TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(entry.LoggedAt, zone).DateTime));

    /// <summary>When something eaten on this day is taken to have been eaten: now, if that fits the day and the meal, else the meal's usual time.</summary>
    public static DateTimeOffset TimeFor(DateOnly day, string meal, TimeZoneInfo zone, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        if (DateOnly.FromDateTime(local.DateTime) == day && (meal == Snacks || At(TimeOnly.FromDateTime(local.DateTime)) == meal)) return now.ToUniversalTime();
        var usual = day.ToDateTime(meal switch { Breakfast => new TimeOnly(8, 0), Lunch => new TimeOnly(13, 0), Supper => new TimeOnly(19, 0), _ => new TimeOnly(16, 0) });
        return new DateTimeOffset(usual, zone.GetUtcOffset(usual)).ToUniversalTime();
    }
}

/// <summary>Something about to be logged: a food, how much of it, and where its numbers came from.</summary>
public sealed class PlateItem
{
    public required string Name { get; init; }
    public string? Brand { get; init; }
    public bool Drink { get; init; }
    public required List<FoodPortion> Portions { get; init; }
    public required FoodPortion Portion { get; set; }
    public double Count { get; set; } = 1;
    public double KcalPer100 { get; init; }
    public double? ProteinPer100 { get; init; }
    public double? CarbsPer100 { get; init; }
    public double? FatPer100 { get; init; }
    public required string Source { get; init; }
    public bool NoWeight { get; init; }

    public static readonly FoodPortion Gram = new("g", 1), Millilitre = new("ml", 1);

    public double Grams => Math.Round(Count * Portion.Grams, 1);
    public double Kcal => Math.Round(KcalPer100 * Grams / 100);
    private double? Of(double? per100) => per100 is { } p ? Math.Round(p * Grams / 100, 1) : null;
    public double? Protein => Of(ProteinPer100);
    public double? Carbs => Of(CarbsPer100);
    public double? Fat => Of(FatPer100);

    /// <summary>The amount in words: "2 × slice, 76 g".</summary>
    public string Amount
    {
        get
        {
            var n = Count.ToString("0.##", CultureInfo.InvariantCulture);
            if (Portion == Gram || Portion == Millilitre) return $"{n} {Portion.Label}";
            return NoWeight ? $"{n} × {Portion.Label}" : $"{n} × {Portion.Label}, {Grams.ToString("0.#", CultureInfo.InvariantCulture)} {(Drink ? "ml" : "g")}";
        }
    }

    public static PlateItem From(Food food, FoodAmount? amount = null)
    {
        List<FoodPortion> portions = [.. food.Portions];
        var unit = food.Drink ? Millilitre : Gram;
        if (!food.NoWeight) portions.Add(unit);
        if (portions.Count == 0) portions.Add(new("serving", 100));
        // With no usual amount to offer, 100 g is a better start than 1 g.
        var (portion, count) = portions[0] == unit ? (unit, 100.0) : (portions[0], 1.0);
        if (amount is { Grams: { } grams } && !food.NoWeight) (portion, count) = (unit, grams);
        else if (amount is { Count: { } n })
        {
            if (amount.Unit is { } word && portions.FirstOrDefault(p => FoodList.Tokens(p.Label).Contains(word)) is { } named) portion = named;
            count = portion == unit ? n * 100 : n;
        }
        return new PlateItem { Name = food.Name, Brand = food.Brand, Drink = food.Drink, Portions = portions, Portion = portion, Count = count, KcalPer100 = food.Kcal, ProteinPer100 = food.Protein, CarbsPer100 = food.Carbs, FatPer100 = food.Fat, Source = food.Mine ? CalorieSource.You : CalorieSource.List, NoWeight = food.NoWeight };
    }

    public CompanionEntry ToEntry(DateTimeOffset at, string meal) => new()
    {
        Id = Guid.NewGuid().ToString(), Kind = "nutrition", LoggedAt = at, Meal = meal, Category = Drink ? "drink" : "food",
        Title = Brand is { Length: > 0 } brand && !Name.Contains(brand, StringComparison.OrdinalIgnoreCase) ? $"{Name} ({brand})" : Name,
        Notes = Amount, Grams = NoWeight ? null : Grams, VolumeMl = Drink && !NoWeight ? (int)Math.Round(Grams) : null,
        Calories = Kcal, ProteinG = Protein, CarbsG = Carbs, FatG = Fat, CaloriesFrom = Source,
    };
}

/// <summary>An amount typed before a food: "2 slices", "250 ml", "half".</summary>
public sealed record FoodAmount(double? Count, string? Unit, double? Grams);

/// <summary>A day's food added up. Nutrients only cover the entries that have them, which <see cref="WithNutrients"/> counts. Water has none to know.</summary>
public sealed record FoodTotals(int Items, double Kcal, int WithoutCalories, double Protein, double Carbs, double Fat, int WithNutrients, int WaterMl)
{
    public bool AnyNutrients => Protein + Carbs + Fat > 0;
}

/// <summary>Adds up and repeats what was eaten and drunk. Entries from the phone and from this computer count the same.</summary>
public static class FoodLog
{
    public const double KilojoulesPerKcal = 4.184;

    public static List<CompanionEntry> Entries(DayData day) => day.CompanionEntries.Where(e => e.Kind == "nutrition").OrderBy(e => e.LoggedAt).ToList();

    /// <summary>Only drinks named water count towards the water goal, and only without calories: tonic water is a cooldrink.</summary>
    public static bool IsWater(CompanionEntry e) => e.Category == "drink" && e.VolumeMl is > 0 and var ml && e.Title.Contains("water", StringComparison.OrdinalIgnoreCase) && !(e.Calories > ml * 0.05);

    public static FoodTotals Totals(DayData day)
    {
        var all = Entries(day);
        return new FoodTotals(all.Count, all.Sum(e => e.Calories ?? 0), all.Count(e => e.Calories is null), all.Sum(e => e.ProteinG ?? 0), all.Sum(e => e.CarbsG ?? 0), all.Sum(e => e.FatG ?? 0),
            all.Count(e => e.Calories == 0 || (e.ProteinG is not null && e.CarbsG is not null && e.FatG is not null)), all.Where(IsWater).Sum(e => e.VolumeMl!.Value));
    }

    /// <summary>The same thing eaten again: a copy with its own id.</summary>
    public static CompanionEntry Again(CompanionEntry e, DateTimeOffset at, string meal) => Change(e, e.Calories, e.Grams, meal, Guid.NewGuid().ToString(), at, device: null);

    /// <summary>An entry with another amount. The nutrients follow the weight, and so do the calories unless they are given.</summary>
    public static CompanionEntry Corrected(CompanionEntry e, double? kcal, double? grams, string meal) => Change(e, kcal, grams, meal, e.Id, e.LoggedAt, e.Device);

    private static CompanionEntry Change(CompanionEntry e, double? kcal, double? grams, string meal, string id, DateTimeOffset at, string? device)
    {
        var resized = e.Grams is > 0 && grams is > 0 && Math.Abs(grams.Value - e.Grams.Value) > 0.05;
        var scale = resized ? grams!.Value / e.Grams!.Value : 1;
        double? Scaled(double? v) => v is { } x ? Math.Round(x * scale, 1) : null;
        return new CompanionEntry
        {
            Id = id, Kind = "nutrition", LoggedAt = at, Title = e.Title, Category = e.Category, Device = device, Meal = meal,
            Notes = resized ? $"{grams!.Value.ToString("0.#", CultureInfo.InvariantCulture)} {(e.Category == "drink" ? "ml" : "g")}" : e.Notes,
            Grams = resized ? grams : e.Grams, VolumeMl = resized && e.VolumeMl is not null ? (int)Math.Round(grams!.Value) : e.VolumeMl,
            Calories = kcal, ProteinG = Scaled(e.ProteinG), CarbsG = Scaled(e.CarbsG), FatG = Scaled(e.FatG),
            CaloriesFrom = kcal == e.Calories || (resized && e.Calories is { } old && kcal is { } now && Math.Abs(now - old * scale) < 1) ? e.CaloriesFrom : CalorieSource.You,
        };
    }

    /// <summary>What you have most often, lately more than long ago, and what you usually have at this meal first.</summary>
    public static List<CompanionEntry> Usual(IEnumerable<DayData> days, DateOnly today, string meal, TimeZoneInfo zone, int max = 12)
    {
        var from = today.AddDays(-60).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return days.Where(d => string.CompareOrdinal(d.Day, from) >= 0).SelectMany(Entries).Where(e => e.Calories is not null && !IsWater(e)) // water has a button of its own
            .GroupBy(e => (Title: e.Title.ToLowerInvariant(), e.Notes, e.VolumeMl))
            .Select(g => (Last: g.MaxBy(e => e.LoggedAt)!, Score: g.Sum(e => (Meals.Of(e, zone) == meal ? 5 : 1) / (1 + Math.Max(0, (today.ToDateTime(default) - e.LoggedAt.UtcDateTime).TotalDays) / 14))))
            .OrderByDescending(x => x.Score).ThenBy(x => x.Last.Title, StringComparer.OrdinalIgnoreCase).Select(x => x.Last).Take(max).ToList();
    }

    /// <summary>The line about food in a day's summary, or null when nothing was logged.</summary>
    public static string? Describe(DayData day)
    {
        var t = Totals(day);
        if (t.Items == 0) return null;
        static string N(double v) => v.ToString("#,0", CultureInfo.InvariantCulture);
        var parts = new List<string>();
        if (t.Items > t.WithoutCalories) parts.Add($"{N(t.Kcal)} kcal from {t.Items - t.WithoutCalories} item{(t.Items - t.WithoutCalories == 1 ? "" : "s")}");
        if (t.AnyNutrients) parts.Add($"protein {N(t.Protein)} g, carbs {N(t.Carbs)} g, fat {N(t.Fat)} g{(t.WithNutrients < t.Items ? $" (known for {t.WithNutrients} of {t.Items} items)" : "")}");
        if (t.WaterMl > 0) parts.Add($"water {N(t.WaterMl)} ml");
        if (t.WithoutCalories > 0) parts.Add($"{t.WithoutCalories} item{(t.WithoutCalories == 1 ? "" : "s")} without calories");
        return string.Join(" · ", parts);
    }
}

/// <summary>
/// The foods that can be looked up: everyday foods and combinations, products sold in South Africa, and your own. All of it
/// is on this computer. See foods/README.md beside the program for where the numbers come from.
/// </summary>
public sealed partial class FoodList
{
    private sealed record Entry(Food Food, string[] Name, string[] Other, string[] Meant, int Length);

    private readonly List<Entry> _foods;
    private readonly string _mineFile;
    private List<Entry> _mine;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static string BundledFolder => Path.Combine(AppContext.BaseDirectory, "foods");
    public static readonly string[] Shops = ["Woolworths", "Checkers", "Pick n Pay"];

    public int Count => _foods.Count + _mine.Count;
    public IReadOnlyList<Food> Mine => _mine.Select(e => e.Food).ToList();

    private FoodList(IEnumerable<Food> foods, string mineFile)
    {
        _foods = foods.Select(Index).ToList();
        _mineFile = mineFile;
        _mine = ReadMine(mineFile).Select(Index).ToList();
    }

    public static FoodList Load(string archiveRoot, string? folder = null)
    {
        folder ??= BundledFolder;
        var foods = new List<Food>();
        foreach (var file in new[] { "basics.tsv", "products.tsv" })
            if (File.Exists(Path.Combine(folder, file))) foods.AddRange(File.ReadLines(Path.Combine(folder, file)).Skip(1).Select(Parse).OfType<Food>());
        return new FoodList(foods, Path.Combine(archiveRoot, "my-foods.json"));
    }

    private static Food? Parse(string line)
    {
        var c = line.Split('\t');
        if (c.Length < 11 || Number(c[5]) is not { } kcal) return null;
        return new Food
        {
            Id = c[0], Name = c[1], Brand = c[2].Length > 0 ? c[2] : null, Shops = [.. c[3].Split('|', StringSplitOptions.RemoveEmptyEntries)], Drink = c[4] == "drink",
            Kcal = kcal, Protein = Number(c[6]), Carbs = Number(c[7]), Fat = Number(c[8]), Words = c[10],
            Portions = c[9].Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).Where(p => p.Length == 2 && Number(p[1]) is > 0).Select(p => new FoodPortion(p[0], Number(p[1])!.Value)).ToList(),
        };
    }

    private static double? Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    // ---- your own foods ----

    private static List<Food> ReadMine(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<List<Food>>(File.ReadAllText(file), Json) ?? [] : []; }
        catch (JsonException)
        {
            // Keep the damaged file, or the next food saved would replace everything in it.
            File.Copy(file, file + ".damaged", overwrite: true);
            return [];
        }
    }

    /// <summary>Saves a food of your own, in place of one with the same name.</summary>
    public Food SaveMine(Food food)
    {
        var others = _mine.Select(e => e.Food).Where(f => !f.Name.Equals(food.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var saved = new Food { Id = "m-" + PhoneSync.NewId(food.Name, others.Select(f => f.Id[2..])), Name = food.Name, Brand = food.Brand, Drink = food.Drink, Kcal = food.Kcal, Protein = food.Protein, Carbs = food.Carbs, Fat = food.Fat, Portions = food.Portions, NoWeight = food.NoWeight };
        WriteMine([.. others, saved]);
        return saved;
    }

    public void RemoveMine(string id) => WriteMine(_mine.Select(e => e.Food).Where(f => f.Id != id).ToList());

    private void WriteMine(List<Food> foods)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_mineFile)!);
        var temp = _mineFile + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(foods.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase), Json));
        File.Move(temp, _mineFile, overwrite: true);
        _mine = foods.Select(Index).ToList();
    }

    // ---- looking up ----

    private static Entry Index(Food f) => new(f, Tokens(f.Name), Tokens($"{f.Brand} {string.Join(' ', f.Shops)} {f.Words} {(f.Drink ? "drink" : "")}"),
        // "=egg" in the list marks the food that is meant by that word alone.
        f.Words.Split(' ').Where(w => w.StartsWith('=')).SelectMany(Tokens).ToArray(), Math.Max(1, Tokens(f.Name).Count(t => !Filler.Contains(t))));

    /// <summary>Lower-case words without accents, and without a plural s, so "slices" finds "slice".</summary>
    public static string[] Tokens(string text)
    {
        var clean = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormKD).ToLowerInvariant())
            if (char.IsLetterOrDigit(c)) clean.Append(c);
            else if (c is not ('\'' or '’') && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) clean.Append(' ');
        return clean.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Singular).ToArray();
    }

    private static string Singular(string w) => w.Length > 4 && w.EndsWith("oes", StringComparison.Ordinal) ? w[..^2] : w.Length > 3 && w[^1] == 's' && w[^2] is not ('s' or 'u' or 'i') ? w[..^1] : w;

    [GeneratedRegex(@"^\s*(?:(\d+(?:[.,]\d+)?)\s*(kg|g|grams?|ml|l|lit(?:re|er)s?)?|(half|one|two|three|four|five|six|an?))(?![\p{L}\d%])\s*(?:x\s+|×\s*)?(.*)$", RegexOptions.IgnoreCase)] private static partial Regex AmountRe();
    private static readonly string[] Measures = ["slice", "cup", "glas", "glass", "mug", "bowl", "tin", "can", "bottle", "piece", "tablespoon", "tbsp", "teaspoon", "tsp", "handful", "packet", "serving", "plate", "scoop", "rasher", "block", "tub", "tot", "fillet", "splash", "small", "medium", "large"];

    /// <summary>Takes an amount off the front: "2 slices of brown bread" is two, by the slice, of "brown bread".</summary>
    public static (FoodAmount? Amount, string Food) Amount(string text)
    {
        if (AmountRe().Match(text) is not { Success: true } m || m.Groups[4].Value.Trim().Length == 0) return (null, text.Trim());
        var rest = m.Groups[4].Value.Trim();
        static string WithoutOf(string s) => s.StartsWith("of ", StringComparison.OrdinalIgnoreCase) ? s[3..].TrimStart() : s;
        double count;
        if (m.Groups[1].Success)
        {
            count = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            if (m.Groups[2].Value.ToLowerInvariant() is { Length: > 0 } unit) return (new(null, null, count * (unit == "kg" || unit[0] == 'l' ? 1000 : 1)), WithoutOf(rest));
        }
        else count = m.Groups[3].Value.ToLowerInvariant() switch { "half" => 0.5, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "six" => 6, _ => 1 };
        if (count is <= 0 or > 1000) return (null, text.Trim());
        var words = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var first = Tokens(words[0]).FirstOrDefault();
        var measure = first switch { "tbsp" => "tablespoon", "tsp" => "teaspoon", "can" => "tin", _ => first };
        return words.Length == 2 && Measures.Contains(first) ? (new(count, measure, null), WithoutOf(words[1])) : (new(count, null, null), WithoutOf(rest));
    }

    /// <summary>Foods in which every typed word is found, best first. Unfinished words count, and with no result a small typing mistake is forgiven.</summary>
    /// <param name="shop">Only products of this shop, or "mine" for your own foods.</param>
    public List<Food> Search(string text, string? shop = null, int max = 12)
    {
        var query = Tokens(text);
        if (query.Length == 0) return shop == "mine" ? _mine.Select(e => e.Food).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Take(max).ToList() : [];
        var all = (shop == "mine" ? _mine : _mine.Concat(_foods)).Where(e => shop is null or "mine" || e.Food.Shops.Contains(shop)).ToList();
        List<Food> Ranked(bool forgiving) => all.Select(e => (e.Food, Score: Score(e, query, forgiving))).Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Food.Name.Length).ThenBy(x => x.Food.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Food).Take(max).ToList();
        var found = Ranked(false);
        return found.Count > 0 ? found : Ranked(true);
    }

    private static double Score(Entry e, string[] query, bool forgiving)
    {
        double score = 0;
        foreach (var word in query)
        {
            double best = 0;
            foreach (var (tokens, weight) in new[] { (e.Name, 3.0), (e.Other, 1.5) })
                foreach (var t in tokens)
                {
                    if (t == word) best = Math.Max(best, weight * 2);
                    else if (t.StartsWith(word, StringComparison.Ordinal)) best = Math.Max(best, weight);
                    else if (forgiving && word.Length >= 4 && Hunspell.Distance(word, t.Length > word.Length + 1 ? t[..word.Length] : t, 1) is 0 or 1) best = Math.Max(best, weight * 0.5);
                }
            if (best == 0) return 0;
            score += best;
        }
        if (e.Name.Length > 0 && e.Name[0].StartsWith(query[0], StringComparison.Ordinal)) score += 2;
        if (e.Length == query.Length) score += 2;
        if (query.Length == 1 && e.Meant.Contains(query[0])) score += 10;
        return score + (e.Food.Mine ? 6 : e.Food.Product ? 0 : 4) - 0.25 * e.Length;
    }

    private static readonly HashSet<string> Filler = [.. Tokens("a an the of with and in on cooked raw fresh plain toasted toast grilled boiled baked roasted fried steamed slice sliced small medium large piece half cup glass mug bowl serving home made homemade regular your own")];

    /// <summary>
    /// The listed food that is surely the one meant, or null. The names have to agree, and so does the energy the caller
    /// expects, which tells a baked potato from potato crisps when the words alone do not.
    /// </summary>
    public Food? Match(string name, string? brand, double expectedKcalPer100)
    {
        var wanted = Tokens(name).Except(Filler).ToHashSet();
        var maker = Tokens(brand ?? "");
        if (wanted.Count == 0) return null;
        (Food Food, double Score)? best = null;
        foreach (var e in _mine.Concat(_foods))
        {
            if (e.Food.NoWeight) continue;
            var has = e.Name.Except(Filler).ToHashSet();
            var shared = has.Count(wanted.Contains);
            if (shared == 0) continue;
            var fit = 2.0 * shared / (has.Count + wanted.Count);
            if (maker.Length > 0 && maker.All(m => e.Other.Contains(m))) fit += 0.2;
            else if (e.Food.Product) fit -= 0.15; // somebody else's brand
            var off = Math.Abs(e.Food.Kcal - expectedKcalPer100);
            if (fit < 0.75 || off > Math.Max(15, 0.35 * Math.Max(e.Food.Kcal, expectedKcalPer100))) continue;
            var score = fit - 0.2 * off / Math.Max(50, expectedKcalPer100) + (e.Food.Mine ? 0.3 : 0);
            if (best is null || score > best.Value.Score) best = (e.Food, score);
        }
        return best?.Food;
    }
}
