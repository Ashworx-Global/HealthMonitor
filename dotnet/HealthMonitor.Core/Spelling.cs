using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>
/// A spell checker that reads standard hunspell dictionaries (.aff and .dic, the format LibreOffice and Firefox use):
/// words with prefix and suffix rules, a "do not suggest" flag, forbidden words and the REP table of common mistakes.
/// Compound words and two-level affixes are not supported, so a few rare valid forms may be reported as unknown.
/// </summary>
public sealed class Hunspell
{
    private sealed record Affix(char Flag, bool Cross, string Strip, string Add, Regex? Condition);

    private readonly Dictionary<string, string> _words = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Affix>> _suffixes = new(StringComparer.Ordinal), _prefixes = new(StringComparer.Ordinal);
    private readonly List<(string From, string To)> _rep = [];
    private readonly HashSet<char> _crossSuffix = [], _crossPrefix = [];
    private string[] _lowerKeys = [];
    private string[] _keys = [];
    private int _maxSuffix, _maxPrefix;
    private char? _noSuggest, _forbidden;
    private string _alphabet = "abcdefghijklmnopqrstuvwxyz'-";

    public string Name { get; }
    public int WordCount => _words.Count;

    private Hunspell(string name) => Name = name;

    public static Hunspell Load(string affPath, string dicPath)
    {
        var dictionary = new Hunspell(Path.GetFileNameWithoutExtension(dicPath));
        dictionary.ReadAffixes(File.ReadAllLines(affPath));
        dictionary.ReadWords(File.ReadAllLines(dicPath));
        return dictionary;
    }

    public static Hunspell FromText(string name, string aff, string dic)
    {
        var dictionary = new Hunspell(name);
        dictionary.ReadAffixes(aff.Split('\n'));
        dictionary.ReadWords(dic.Split('\n'));
        return dictionary;
    }

    private void ReadAffixes(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var line = raw.Trim('\uFEFF', ' ', '\t', '\r');
            if (line.Length == 0 || line[0] == '#') continue;
            var t = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            switch (t[0])
            {
                case "FLAG" when t.Length > 1 && !t[1].Equals("ASCII", StringComparison.OrdinalIgnoreCase):
                    throw new NotSupportedException($"dictionary flag format {t[1]} is not supported");
                case "NOSUGGEST" when t.Length > 1: _noSuggest = t[1][0]; break;
                case "FORBIDDENWORD" when t.Length > 1: _forbidden = t[1][0]; break;
                case "TRY" when t.Length > 1:
                    _alphabet = new string(_alphabet.Concat(t[1].ToLowerInvariant().Where(c => char.IsLetter(c) || c is '\'' or '-')).Distinct().ToArray());
                    break;
                case "REP" when t.Length == 3 && !t[1].Contains('_'): _rep.Add((t[1], t[2].Replace('_', ' '))); break; // an underscore in the replacement is a space (alot -> a lot)
                case "SFX" or "PFX":
                    var prefix = t[0] == "PFX";
                    if (t.Length < 5) { if (t.Length >= 4 && t[2] == "Y") (prefix ? _crossPrefix : _crossSuffix).Add(t[1][0]); break; }
                    var add = t[3].Split('/')[0]; if (add == "0") add = "";
                    var strip = t[2] == "0" ? "" : t[2];
                    Regex? condition = null;
                    if (t[4] != ".") { try { condition = new Regex(prefix ? "^" + t[4] : t[4] + "$", RegexOptions.CultureInvariant); } catch (ArgumentException) { continue; } }
                    var flag = t[1][0];
                    var rule = new Affix(flag, (prefix ? _crossPrefix : _crossSuffix).Contains(flag), strip, add, condition);
                    var table = prefix ? _prefixes : _suffixes;
                    if (!table.TryGetValue(add, out var list)) table[add] = list = [];
                    list.Add(rule);
                    if (prefix) _maxPrefix = Math.Max(_maxPrefix, add.Length); else _maxSuffix = Math.Max(_maxSuffix, add.Length);
                    break;
            }
        }
    }

    private void ReadWords(IEnumerable<string> lines)
    {
        var first = true;
        foreach (var raw in lines)
        {
            var line = raw.Trim('\uFEFF', '\r');
            if (line.Length == 0) continue;
            if (first && int.TryParse(line.Trim(), out _)) { first = false; continue; }
            first = false;
            var word = line.Split([' ', '\t'], 2)[0];
            var slash = word.IndexOf('/');
            var flags = slash >= 0 ? word[(slash + 1)..] : "";
            if (slash >= 0) word = word[..slash];
            if (word.Length == 0) continue;
            _words[word] = _words.TryGetValue(word, out var existing) ? existing + flags : flags;
        }
        _keys = [.. _words.Keys];
        _lowerKeys = _keys.Select(k => k.ToLowerInvariant()).ToArray();
    }

    private bool Forbidden(string flags) => _forbidden is { } f && flags.Contains(f);

    private bool Lookup(string w)
    {
        if (_words.TryGetValue(w, out var flags)) return !Forbidden(flags);
        if (TrySuffix(w, null)) return true;
        for (var i = 0; i <= Math.Min(_maxPrefix, w.Length - 1); i++)
        {
            if (!_prefixes.TryGetValue(w[..i], out var rules)) continue;
            foreach (var rule in rules)
            {
                var stem = rule.Strip + w[i..];
                if (rule.Condition is not null && !rule.Condition.IsMatch(stem)) continue;
                if (_words.TryGetValue(stem, out var sf) && sf.Contains(rule.Flag) && !Forbidden(sf)) return true;
                if (rule.Cross && TrySuffix(stem, rule)) return true;
            }
        }
        return false;
    }

    private bool TrySuffix(string w, Affix? prefix)
    {
        for (var i = 0; i <= Math.Min(_maxSuffix, w.Length - 1); i++)
        {
            if (!_suffixes.TryGetValue(w[(w.Length - i)..], out var rules)) continue;
            foreach (var rule in rules)
            {
                var stem = w[..^i] + rule.Strip;
                if (rule.Condition is not null && !rule.Condition.IsMatch(stem)) continue;
                if (_words.TryGetValue(stem, out var sf) && sf.Contains(rule.Flag) && !Forbidden(sf)
                    && (prefix is null || (rule.Cross && sf.Contains(prefix.Flag)))) return true;
            }
        }
        return false;
    }

    /// <summary>True if the word is spelled correctly. A capitalised word may also be its lower-case form (a sentence start).</summary>
    public bool Spell(string word)
    {
        word = word.Replace('’', '\'');
        if (word.Length == 0 || Lookup(word)) return true;
        var upper = word.Length > 1 && word.All(c => !char.IsLetter(c) || char.IsUpper(c));
        var lower = word.ToLowerInvariant();
        if (upper) return Lookup(lower) || Lookup(char.ToUpperInvariant(lower[0]) + lower[1..]);
        return char.IsUpper(word[0]) && word[1..].All(c => !char.IsLetter(c) || char.IsLower(c)) && Lookup(lower);
    }

    private static string MatchCase(string original, string candidate)
    {
        if (original.Length > 1 && original.All(c => !char.IsLetter(c) || char.IsUpper(c))) return candidate.ToUpperInvariant();
        if (original.Length > 0 && char.IsUpper(original[0]) && candidate.Length > 0 && char.IsLower(candidate[0]))
            return char.ToUpperInvariant(candidate[0]) + candidate[1..];
        return candidate;
    }

    /// <summary>Likely corrections for a misspelled word, best first. Words typed in capitals or with a capital keep that style.</summary>
    public List<string> Suggest(string word, int max = 6)
    {
        word = word.Replace('’', '\'');
        var lw = word.ToLowerInvariant();
        var found = new Dictionary<string, double>(StringComparer.Ordinal);
        void Offer(string candidate, double distance, double bonus = 0)
        {
            var key = MatchCase(word, candidate);
            if (key.Equals(word, StringComparison.Ordinal) || !SuggestAllowed(candidate)) return;
            var score = distance * 10 + (candidate.Length > 0 && lw.Length > 0 && char.ToLowerInvariant(candidate[0]) != lw[0] ? 3 : 0) + Math.Abs(candidate.Length - lw.Length) - bonus;
            if (!found.TryGetValue(key, out var old) || score < old) found[key] = score;
        }
        // Same letters, wrong case ("monday" is "Monday").
        if (!Spell(word) && Lookup(char.ToUpperInvariant(lw[0]) + lw[1..])) Offer(char.ToUpperInvariant(lw[0]) + lw[1..], 0.2);
        foreach (var (rawFrom, to) in _rep)
        {
            // ^ and $ pin the pattern to the start or end of the word.
            var (atStart, atEnd) = (rawFrom.StartsWith('^'), rawFrom.EndsWith('$'));
            var from = rawFrom.TrimStart('^').TrimEnd('$');
            if (from.Length == 0) continue;
            for (var at = lw.IndexOf(from, StringComparison.Ordinal); at >= 0; at = lw.IndexOf(from, at + 1, StringComparison.Ordinal))
            {
                if ((atStart && at != 0) || (atEnd && at + from.Length != lw.Length)) continue;
                var candidate = lw[..at] + to + lw[(at + from.Length)..];
                if (candidate.Split(' ').All(part => part.Length > 0 && Spell(part))) Offer(candidate, 1, 2);
            }
        }
        foreach (var candidate in Edits(lw)) if (Spell(candidate)) Offer(candidate, 1);
        // Two words run together ("alot" is "a lot"): both halves must be real words.
        for (var i = 1; i < lw.Length; i++)
        {
            var (a, b) = (lw[..i], lw[i..]);
            if ((a.Length >= 2 || a is "a" or "i") && (b.Length >= 2 || b is "a" or "i") && Spell(a) && Spell(b) && SuggestAllowed(a) && SuggestAllowed(b))
                Offer(a + " " + b, 1, 3);
        }
        if (found.Count < 3)
        {
            for (var i = 0; i < _lowerKeys.Length; i++)
            {
                var key = _lowerKeys[i];
                if (Math.Abs(key.Length - lw.Length) > 2) continue;
                var d = Distance(lw, key, 2);
                if (d is 1 or 2) Offer(_keys[i], d);
            }
        }
        return found.OrderBy(kv => kv.Value).ThenBy(kv => kv.Key.Length).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key).Take(max).ToList();
    }

    private bool SuggestAllowed(string candidate)
    {
        if (_noSuggest is not { } flag) return true;
        return !(_words.TryGetValue(candidate, out var f) && f.Contains(flag));
    }

    private IEnumerable<string> Edits(string w)
    {
        var seen = new HashSet<string>();
        for (var i = 0; i <= w.Length; i++)
        {
            if (i < w.Length && seen.Add(w[..i] + w[(i + 1)..])) yield return w[..i] + w[(i + 1)..];
            if (i < w.Length - 1) { var s = w[..i] + w[i + 1] + w[i] + w[(i + 2)..]; if (seen.Add(s)) yield return s; }
            foreach (var c in _alphabet)
            {
                if (i < w.Length) { var r = w[..i] + c + w[(i + 1)..]; if (seen.Add(r)) yield return r; }
                var ins = w[..i] + c + w[i..];
                if (seen.Add(ins)) yield return ins;
            }
        }
    }

    /// <summary>Optimal string alignment distance (a swap of neighbours counts as one edit), or -1 beyond <paramref name="limit"/>.</summary>
    public static int Distance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit) return -1;
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var rowMin = int.MaxValue;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                rowMin = Math.Min(rowMin, d[i, j]);
            }
            if (rowMin > limit) return -1;
        }
        return d[a.Length, b.Length] <= limit ? d[a.Length, b.Length] : -1;
    }
}

/// <summary>Finds the dictionary for the user's language on this computer and keeps it loaded.</summary>
public static class SpellingService
{
    private static readonly string[] Folders = ["/usr/share/hunspell", "/usr/share/myspell", "/usr/share/myspell/dicts", "/usr/local/share/hunspell", "/app/share/hunspell"];
    /// <summary>The English dictionaries shipped with the app.</summary>
    public static string BundledFolder => Path.Combine(AppContext.BaseDirectory, "dictionaries");
    private static Hunspell? _cached;
    private static bool _tried;
    private static readonly object Gate = new();

    /// <summary>The dictionary names to try, best first: the user's own locale (en_ZA), then its language, then British and US English.</summary>
    public static List<string> Candidates(CultureInfo culture)
    {
        var tag = culture.Name.Replace('-', '_');
        var language = culture.TwoLetterISOLanguageName;
        var list = new List<string>();
        if (tag.Length > 0) list.Add(tag);
        if (language is { Length: 2 } and not "iv") list.Add(language);
        foreach (var fallback in new[] { "en_GB", "en_ZA", "en_US", "en_AU" }) if (!list.Contains(fallback)) list.Add(fallback);
        return list;
    }

    /// <summary>
    /// Where to look, best first. The shipped dictionaries come last, and only on computers set to English: anywhere else every
    /// word of a journal in the user's own language would be marked as wrong.
    /// </summary>
    public static IReadOnlyList<string> FoldersFor(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName == "en" ? [.. Folders, BundledFolder] : Folders;

    /// <summary>The loaded dictionary, or null when none can be found or read. Loaded once and reused.</summary>
    public static Hunspell? Dictionary(CultureInfo? culture = null)
    {
        lock (Gate)
        {
            if (_tried) return _cached;
            _tried = true;
            culture ??= CultureInfo.CurrentCulture;
            foreach (var name in Candidates(culture))
                foreach (var folder in FoldersFor(culture))
                {
                    var (aff, dic) = (Path.Combine(folder, name + ".aff"), Path.Combine(folder, name + ".dic"));
                    if (!File.Exists(aff) || !File.Exists(dic)) continue;
                    try { return _cached = Hunspell.Load(aff, dic); }
                    catch (Exception ex) when (ex is NotSupportedException or IOException or UnauthorizedAccessException) { /* try the next one */ }
                }
            return null;
        }
    }

    /// <summary>Words the user already keeps in the Enchant personal list for this dictionary (read only).</summary>
    public static IEnumerable<string> EnchantPersonalWords(string dictionaryName)
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "enchant", dictionaryName + ".dic");
        if (!File.Exists(file)) return [];
        try { return File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList(); }
        catch (IOException) { return []; }
    }

    public static string Label(string dictionaryName)
    {
        try { var c = CultureInfo.GetCultureInfo(dictionaryName.Replace('_', '-')); return c.EnglishName; }
        catch (CultureNotFoundException) { return dictionaryName; }
    }
}
