using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

public enum IssueKind { Spelling, Grammar }

/// <summary>A possible mistake: where it is in the text, what it is, and what could replace it. Suggestions are worked out on first use.</summary>
public sealed class WritingIssue(int start, string text, IssueKind kind, string message, Func<IReadOnlyList<string>> suggest)
{
    private readonly Lazy<IReadOnlyList<string>> _suggestions = new(suggest);
    public int Start { get; } = start;
    public string Text { get; } = text;
    public int Length => Text.Length;
    public int End => Start + Length;
    public IssueKind Kind { get; } = kind;
    public string Message { get; } = message;
    public IReadOnlyList<string> Suggestions => _suggestions.Value;

    /// <summary>
    /// The same mistakes after the text was edited: those behind the edit move along with their words, and those the edit
    /// touched are left out until the next check.
    /// </summary>
    public static IReadOnlyList<WritingIssue> Follow(IReadOnlyList<WritingIssue> issues, string before, string after)
    {
        if (issues.Count == 0 || before == after) return issues;
        var shorter = Math.Min(before.Length, after.Length);
        var from = 0;
        while (from < shorter && before[from] == after[from]) from++;
        var same = 0;
        while (same < shorter - from && before[^(same + 1)] == after[^(same + 1)]) same++;
        var (to, shift) = (before.Length - same, after.Length - before.Length);
        var kept = new List<WritingIssue>();
        foreach (var issue in issues)
        {
            if (issue.End > from && issue.Start < to) continue;
            var start = issue.End <= from ? issue.Start : issue.Start + shift;
            var end = start + issue.Length;
            // Letters typed right against a word make it a different word.
            if (issue.Kind == IssueKind.Spelling && ((start > 0 && char.IsLetterOrDigit(after[start - 1])) || (end < after.Length && char.IsLetterOrDigit(after[end])))) continue;
            kept.Add(start == issue.Start ? issue : new WritingIssue(start, issue.Text, issue.Kind, issue.Message, () => issue.Suggestions));
        }
        return kept;
    }
}

/// <summary>
/// Spelling (against a hunspell dictionary) and a small set of grammar rules, for text written in markdown.
/// It is deliberately cautious: it skips code, links, wiki links, tags and web addresses, ignores ALL-CAPS words and
/// capitalised words in the middle of a sentence (taken to be names), and its grammar rules only cover mistakes that are
/// almost always mistakes. It suggests; it never changes your text.
/// </summary>
public sealed partial class WritingChecker(Hunspell? dictionary, IEnumerable<string>? personalWords = null)
{
    private readonly HashSet<string> _personal = new(personalWords ?? [], StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _ignored = new(StringComparer.OrdinalIgnoreCase);

    public bool HasDictionary => dictionary is not null;
    public string? DictionaryName => dictionary?.Name;

    private readonly object _gate = new(); // checks run on a background thread while words are added from the screen

    public void AddWord(string word) { lock (_gate) _personal.Add(word.Trim()); }
    public void Ignore(WritingIssue issue) { lock (_gate) _ignored.Add($"{issue.Kind}|{issue.Text}"); }
    private bool IsPersonal(string word) { lock (_gate) return _personal.Contains(word); }
    private bool IsIgnored(WritingIssue issue) { lock (_gate) return _ignored.Contains($"{issue.Kind}|{issue.Text}"); }

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*")] private static partial Regex WordRe();
    [GeneratedRegex(@"```[\s\S]*?(```|\z)|`[^`\n]*`|https?://\S+|www\.\S+|\S+@\S+\.\S+|\[\[[^\]\n]*\]\]|\]\([^)\n]*\)|(?<![\p{L}\p{N}])#[\p{L}\p{N}_/\-]+|^---\s*\n[\s\S]*?\n---\s*$", RegexOptions.Multiline)] private static partial Regex ProtectedRe();
    [GeneratedRegex(@"[.!?]['""”’)\]]*\s+$")] private static partial Regex SentenceEndRe();

    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase) { "e.g", "i.e", "etc", "vs", "mr", "mrs", "ms", "dr", "prof", "approx", "no", "st", "eg", "ie", "cf", "al" };
    private static readonly HashSet<string> LegitimateRepeats = new(StringComparer.OrdinalIgnoreCase) { "had", "that", "very", "so", "no", "bye", "ha", "now", "really", "far", "many", "more" };

    private sealed record Token(string Text, int Start) { public int End => Start + Text.Length; }

    /// <param name="skip">Extra ranges (start, end) to leave alone, such as inline code the caller already knows about.</param>
    public List<WritingIssue> Check(string text, IReadOnlyList<(int Start, int End)>? skip = null)
    {
        var issues = new List<WritingIssue>();
        if (string.IsNullOrWhiteSpace(text)) return issues;
        var blocked = new bool[text.Length];
        foreach (Match m in ProtectedRe().Matches(text)) for (var i = m.Index; i < m.Index + m.Length; i++) blocked[i] = true;
        if (skip is not null) foreach (var (s, e) in skip) for (var i = Math.Max(0, s); i < Math.Min(text.Length, e); i++) blocked[i] = true;
        bool Blocked(int start, int length) { for (var i = start; i < start + length; i++) if (blocked[i]) return true; return false; }

        var tokens = WordRe().Matches(text).Where(m => !Blocked(m.Index, m.Length)).Select(m => new Token(m.Value, m.Index)).ToList();
        CheckSpelling(text, tokens, issues);
        CheckWordRules(text, tokens, issues);
        CheckPhrases(text, Blocked, issues);
        CheckPunctuation(text, Blocked, issues);

        // Keep the earliest of any issues that overlap, and drop what the user has chosen to ignore.
        var result = new List<WritingIssue>();
        foreach (var issue in issues.OrderBy(i => i.Start).ThenBy(i => i.Kind).ThenByDescending(i => i.Length))
        {
            if (IsIgnored(issue)) continue;
            if (result.Count > 0 && issue.Start < result[^1].End) continue;
            result.Add(issue);
        }
        return result;
    }

    // ---- spelling ----

    private static bool StartsSentence(string text, Token token)
    {
        var before = text[..token.Start];
        return before.Trim().Length == 0 || SentenceEndRe().IsMatch(before) || before.TrimEnd(' ', '\t').EndsWith('\n') || Regex.IsMatch(before, @"(^|\n)\s*(#{1,6}|[-*+]|\d+[.)]|>|- \[[ xX]\])\s+$");
    }

    private void CheckSpelling(string text, List<Token> tokens, List<WritingIssue> issues)
    {
        if (dictionary is null) return;
        foreach (var token in tokens)
        {
            var word = token.Text.Replace('’', '\'');
            if (Regex.IsMatch(word, @"^[iI]'(m|ve|ll|d)$")) continue; // the grammar rule below says to capitalise it
            if (word.Length < 2 || word.Any(char.IsDigit)) continue;
            if (word.All(c => !char.IsLetter(c) || char.IsUpper(c))) continue; // BPM, HRV: acronyms
            if (IsPersonal(word) || (word.Contains('\'') && IsPersonal(word.Split('\'')[0]))) continue;
            if (char.IsUpper(word[0]) && !StartsSentence(text, token)) continue; // in mid-sentence, a capital means a name
            if (dictionary.Spell(word)) continue;
            if (word.Contains('-') && word.Split('-').All(p => p.Length == 0 || p.Any(char.IsDigit) || dictionary.Spell(p) || IsPersonal(p))) continue;
            var captured = word;
            issues.Add(new WritingIssue(token.Start, token.Text, IssueKind.Spelling, $"“{token.Text}” may be misspelled", () => dictionary.Suggest(captured)));
        }
    }

    // ---- grammar rules that look at neighbouring words ----

    private static string Same(string original, string replacement) =>
        original.Length > 0 && char.IsUpper(original[0]) && replacement.Length > 0 ? char.ToUpperInvariant(replacement[0]) + replacement[1..] : replacement;

    /// <summary>A number at the start of a line ("1. went home") is a list marker, not the end of a sentence.</summary>
    private static bool IsListNumber(string text, Token token) =>
        token.Text.All(char.IsDigit) && text[(text.LastIndexOf('\n', token.Start == 0 ? 0 : token.Start - 1) + 1)..token.Start].Trim().Length == 0;

    private static bool OnlySpaces(string gap) => gap.Length > 0 && gap.All(c => c is ' ' or '\t');

    private static bool NeedsAn(string lower)
    {
        if (lower.Length == 0 || !char.IsLetter(lower[0])) return false;
        string[] silentH = ["hour", "honest", "honor", "honour", "heir"];
        if (silentH.Any(lower.StartsWith)) return true;
        string[] soundsLikeY = ["uni", "use", "usu", "uti", "uro", "ubi", "eu", "one", "once", "ewe"];
        string[] longUWithUni = ["unimportant", "unintend", "uninterest", "uninform", "unidentif", "unimagin", "unimpress", "uninstall", "unintention", "unilateral"]; // these start with a short u
        if (soundsLikeY.Any(lower.StartsWith) && !longUWithUni.Any(lower.StartsWith) && !(lower.StartsWith("uni") && lower.Length > 3 && !"vfotcqs".Contains(lower[3]))) return false;
        return "aeiou".Contains(lower[0]);
    }

    private void CheckWordRules(string text, List<Token> tokens, List<WritingIssue> issues)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            var lower = t.Text.ToLowerInvariant();

            // Lower-case "i" on its own or in I'm, I've, I'll, I'd.
            if (lower == "i" && t.Text == "i" || Regex.IsMatch(t.Text, @"^i['’](m|ve|ll|d)$"))
            {
                var fixedText = "I" + t.Text[1..];
                issues.Add(new WritingIssue(t.Start, t.Text, IssueKind.Grammar, "“I” is always a capital letter", () => [fixedText]));
            }

            // The very first word of the entry starts a sentence (but a list item or heading marker in front means it may not).
            if (i == 0 && char.IsLower(t.Text[0]) && t.Text.All(c => !char.IsLetter(c) || char.IsLower(c)) && lower != "i" && text[..t.Start].Trim().Length == 0
                && !(t.End < text.Length - 1 && text[t.End] == '.' && char.IsLetter(text[t.End + 1])))
            {
                var capital = char.ToUpperInvariant(t.Text[0]) + t.Text[1..];
                issues.Add(new WritingIssue(t.Start, t.Text, IssueKind.Grammar, "A sentence starts with a capital letter", () => [capital]));
            }

            // Sentence capital, after . ! or ? (not after abbreviations, not for words like iPhone).
            if (i > 0 && t.Text.Length > 0 && char.IsLower(t.Text[0]) && t.Text.All(c => !char.IsLetter(c) || char.IsLower(c)) && lower != "i")
            {
                var gap = text[tokens[i - 1].End..t.Start];
                if (!IsListNumber(text, tokens[i - 1]) && !(t.End < text.Length - 1 && text[t.End] == '.' && char.IsLetter(text[t.End + 1])) && SentenceEndRe().IsMatch(gap) && !gap.Contains('\n') && !Abbreviations.Contains(tokens[i - 1].Text) && !Abbreviations.Contains(Regex.Replace(text[..tokens[i - 1].End].Split([' ', '\n']).Last(), @"[.,;:]+$", "")))
                {
                    var capital = char.ToUpperInvariant(t.Text[0]) + t.Text[1..];
                    issues.Add(new WritingIssue(t.Start, t.Text, IssueKind.Grammar, "A sentence starts with a capital letter", () => [capital]));
                }
            }

            if (i + 1 >= tokens.Count) continue;
            var next = tokens[i + 1];
            var between = text[t.End..next.Start];
            var nextLower = next.Text.ToLowerInvariant();

            // The same word twice in a row.
            if (lower == nextLower && OnlySpaces(between) && t.Text.Length >= 2 && !LegitimateRepeats.Contains(lower) && !t.Text.Any(char.IsDigit))
            {
                var once = t.Text;
                issues.Add(new WritingIssue(t.Start, text[t.Start..next.End], IssueKind.Grammar, $"“{t.Text}” is repeated", () => [once]));
            }

            // a / an
            if (lower is "a" or "an" && OnlySpaces(between) && next.Text.Length > 0 && char.IsLetter(next.Text[0]) && !next.Text.All(c => !char.IsLetter(c) || char.IsUpper(c)))
            {
                var wantsAn = NeedsAn(nextLower);
                if (wantsAn && lower == "a") issues.Add(new WritingIssue(t.Start, t.Text, IssueKind.Grammar, $"Use “an” before “{next.Text}”", () => [Same(t.Text, "an")]));
                else if (!wantsAn && lower == "an") issues.Add(new WritingIssue(t.Start, t.Text, IssueKind.Grammar, $"Use “a” before “{next.Text}”", () => [Same(t.Text, "a")]));
            }
        }
    }

    // ---- grammar rules for common phrases ----

    private sealed record Phrase(Regex Pattern, string Message, Func<Match, string[]> Fix);

    private static readonly string[] BaseForms = ["went:go", "came:come", "saw:see", "ate:eat", "took:take", "gave:give", "did:do", "got:get", "made:make", "wrote:write", "ran:run", "said:say"];

    private static Phrase P(string pattern, string message, Func<Match, string[]> fix) => new(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), message, fix);

    private static readonly Phrase[] Phrases =
    [
        P(@"\b(could|should|would|must|might)\s+of\b", "Use “have”, not “of”", m => [$"{m.Groups[1].Value} have"]),
        P(@"\byour\s+(welcome|right|wrong|so|very|too|always|never|not|ready|sure)\b", "“you’re” (you are) fits here, not “your”", m => [$"{Same(m.Value, "you're")} {m.Groups[1].Value}"]),
        P(@"\byour\s+going\s+to\b", "“you’re” (you are) fits here, not “your”", m => [Same(m.Value, "you're going to")]),
        P(@"\btheir\s+(is|are|was|were)\b", "“there” fits here, not “their”", m => [$"{Same(m.Value, "there")} {m.Groups[1].Value}"]),
        P(@"\bto\s+much\b", "“too much” needs a double o", m => [Same(m.Value, "too much")]),
        P(@"\bi?rregardless\b", "Use “regardless”", m => ["regardless"]),
        P(@"\bI\s+(is|are)\b", "Use “I am”", m => ["I am"]),
        P(@"\b(we|you|they)\s+is\b", "Use “are” with this word", m => [$"{m.Groups[1].Value} are"]),
        P(@"\b(he|she|it)\s+are\b", "Use “is” with this word", m => [$"{m.Groups[1].Value} is"]),
        P(@"\b(he|she|it)\s+don['’]t\b", "Use “doesn’t” with this word", m => [$"{m.Groups[1].Value} doesn't"]),
        P(@"\b(I|we|you|they)\s+doesn['’]t\b", "Use “don’t” with this word", m => [$"{m.Groups[1].Value} don't"]),
        P(@"\bmore\s+(better|worse|easier|faster|bigger|smaller|happier|calmer)\b", "“more” is not needed here", m => [m.Groups[1].Value]),
        P(@"\b(more|less|better|worse|bigger|smaller|rather|other|greater|fewer|taller|older|younger)\s+then\b", "Use “than” to compare", m => [$"{m.Groups[1].Value} than"]),
        P(@"\bbetween\s+(you|him|her|them|us)\s+and\s+I\b", "Use “me” after “between”", m => [$"between {m.Groups[1].Value} and me"]),
        P(@"\bto\s+loose\b", "“lose” (not “loose”) means to misplace or fail to keep", m => ["to lose"]),
        P(@"\bloose\s+(weight|my|your|his|her|our|sleep|track|focus)\b", "“lose” (not “loose”) means to misplace or fail to keep", m => [$"lose {m.Groups[1].Value}"]),
        P(@"\bI\s+seen\b", "Use “I saw” or “I have seen”", m => ["I saw", "I have seen"]),
        P(@"\bits\s+(a|an|the|not|been|going|time|very|so|too|just|my|because|about|getting|raining)\b", "“it’s” (it is) fits here, not “its”", m => [$"{Same(m.Value, "it's")} {m.Groups[1].Value}"]),
        P(@"\bit['’]s\s+(own|name|colou?r|owner|tail|way)\b", "“its” (belonging to it) fits here, not “it’s”", m => [$"{Same(m.Value, "its")} {m.Groups[1].Value}"]),
        P(@"\b(didn['’]t|did\s+not|doesn['’]t|does\s+not|don['’]t|do\s+not|won['’]t|can['’]t|couldn['’]t|wouldn['’]t|shouldn['’]t)\s+(went|came|saw|ate|took|gave|did|got|made|wrote|ran|said)\b",
            "Use the base form of the verb here", m => [$"{m.Groups[1].Value} {BaseForms.First(b => b.StartsWith(m.Groups[2].Value.ToLowerInvariant() + ":")).Split(':')[1]}"]),
    ];

    private void CheckPhrases(string text, Func<int, int, bool> blocked, List<WritingIssue> issues)
    {
        foreach (var phrase in Phrases)
            foreach (Match m in phrase.Pattern.Matches(text))
            {
                if (blocked(m.Index, m.Length)) continue;
                var fixes = phrase.Fix(m).Select(f => m.Value.Length > 0 && char.IsUpper(m.Value[0]) ? Same(m.Value, f) : f).Where(f => f != m.Value).ToArray();
                if (fixes.Length == 0) continue;
                issues.Add(new WritingIssue(m.Index, m.Value, IssueKind.Grammar, phrase.Message, () => fixes));
            }
    }

    // ---- punctuation and spacing ----

    private void CheckPunctuation(string text, Func<int, int, bool> blocked, List<WritingIssue> issues)
    {
        void Add(Match m, string message, string replacement) { if (!blocked(m.Index, m.Length)) issues.Add(new WritingIssue(m.Index, m.Value, IssueKind.Grammar, message, () => [replacement])); }
        foreach (Match m in Regex.Matches(text, @"(?<=\S)[ \t]+(?=[,;!?])")) Add(m, "No space before this punctuation", "");
        foreach (Match m in Regex.Matches(text, @"(?<=[\p{L}\p{N}])[ \t]+(?=\.(?!\.)(\s|$))")) Add(m, "No space before a full stop", "");
        foreach (Match m in Regex.Matches(text, @"(?<=\p{L}),(?=\p{L})")) Add(m, "Add a space after the comma", ", ");
        foreach (Match m in Regex.Matches(text, @"(?<=\p{Ll})\.(?=\p{Lu}\p{Ll})")) Add(m, "Add a space after the full stop", ". ");
        foreach (Match m in Regex.Matches(text, @"(?<=\S)[ ]{2,}(?=\S)")) Add(m, "Use a single space", " ");
    }
}
