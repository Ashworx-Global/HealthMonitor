using System.Text.Json;
using HealthMonitor.Core;

/// <summary>Self-checks for the dictionary reader and the spelling and grammar helper: <c>dotnet run --project HealthMonitor.Smoke -- spelling</c>.</summary>
static class SpellingChecks
{
    private static int _failed, _passed;

    private static void Eq<T>(T actual, T expected, string name)
    {
        var a = JsonSerializer.Serialize(actual); var e = JsonSerializer.Serialize(expected);
        if (a == e) { _passed++; return; }
        _failed++; Console.WriteLine($"FAIL {name}\n  expected {e}\n  actual   {a}");
    }

    private const string Aff = "SET UTF-8\nTRY esianrtolcdugmphbyfvkwzxjq'-\nNOSUGGEST !\nREP 2\nREP ie ei\nREP ei ie\nSFX S Y 2\nSFX S 0 s [^sy]\nSFX S y ies [^aeiou]y\nSFX D N 1\nSFX D 0 ed [^e]\nPFX R Y 1\nPFX R 0 re .\n";
    private const string Dic = "30\nwalk/SDR\ncity/S\ntea/S\nbelieve/S\nreceive/S\nthe\na\nan\nof\nlot\ndog/S\napple/S\nhour/S\nuniversity\ndid\ngo\ngoing\nwent\nthink\nthere\nis\nare\nam\nwas\nday\nwrote\nMonday\nbad!\nhave\nit's\ndon't\nis\ntoday\nfriend/S\nwith\nI\nwe\nthey\nyou\nsaw\nrun\nran\nsaid\nvery\nlong\nwalked\nwalker\nto\nshop\nmet\ncame\ntoo\nend\nand\nok\n";

    private static T await_<T>(Task<T> task) => task.GetAwaiter().GetResult();
    private static void await_(Task task) => task.GetAwaiter().GetResult();

    private static List<WritingIssue> Check(WritingChecker c, string text) => c.Check(text);
    private static string[] Words(List<WritingIssue> issues, IssueKind kind) => issues.Where(i => i.Kind == kind).Select(i => i.Text).ToArray();

    public static int Run()
    {
        var dict = Hunspell.FromText("test", Aff, Dic);

        // The dictionary and its affix rules
        Eq(new[] { "walk", "walks", "walked", "rewalk", "rewalks", "cities", "teas", "dogs", "Monday", "monday" }.Select(dict.Spell).ToArray(),
            new[] { true, true, true, true, true, true, true, true, true, false }, "words, suffix and prefix rules, case");
        Eq(new[] { "WALK", "Walk", "Cities", "CITY" }.Select(dict.Spell).ToArray(), new[] { true, true, true, true }, "a capitalised or upper-case form of a known word is fine");
        Eq(new[] { "citys", "wlak", "dogss" }.Select(dict.Spell).ToArray(), new[] { false, false, false }, "wrong forms are not accepted");
        Eq(dict.Spell("don’t"), true, "typographic apostrophe is read as a plain one");

        // Suggestions
        Eq(dict.Suggest("wlak").First(), "walk", "transposed letters");
        Eq(dict.Suggest("beleive").Contains("believe"), true, "ie/ei mistake");
        Eq(dict.Suggest("alot").Contains("a lot"), true, "two words run together");
        Eq(dict.Suggest("monday").First(), "Monday", "wrong case suggests the proper form");
        Eq(dict.Suggest("Wlak").First(), "Walk", "a capital is kept");
        Eq(dict.Suggest("WLAK").First(), "WALK", "all capitals are kept");
        Eq(dict.Suggest("bda").Contains("bad"), false, "words flagged do-not-suggest are never offered");
        Eq(Hunspell.Distance("teh", "the", 2), 1, "swapping neighbours is one edit");
        Eq(Hunspell.Distance("abc", "xyz", 2), -1, "too far apart");

        var checker = new WritingChecker(dict, ["Sipho"]);

        // Spelling in text: what is and is not flagged
        Eq(Words(Check(checker, "I went to the shop wlak"), IssueKind.Spelling), new[] { "wlak" }, "a misspelled word is flagged");
        Eq(Words(Check(checker, "I saw Zandile and the BPM was HRV 5k mp3 `wlak` [[wlak note]] #wlak https://wlak.com/wlak"), IssueKind.Spelling), Array.Empty<string>(), "names, acronyms, numbers, code, links and tags are left alone");
        Eq(Words(Check(checker, "Today I met Sipho and Zandile came too. teh end"), IssueKind.Spelling), new[] { "teh" }, "a personal-dictionary word is fine, mid-sentence capitals are names");
        Eq(Words(Check(checker, "Wlak to the shop"), IssueKind.Spelling), new[] { "Wlak" }, "a capitalised misspelling at the start of a sentence is still flagged");
        Eq(Words(Check(checker, "```\nwlak wlak\n```\nok"), IssueKind.Spelling), Array.Empty<string>(), "fenced code is skipped");
        Eq(Check(checker, "wlak").Single().Suggestions.First(), "walk", "issues carry suggestions");
        var ignoring = new WritingChecker(dict); var first = Check(ignoring, "Wlak").Single(); ignoring.Ignore(first);
        Eq(Check(ignoring, "Wlak").Count, 0, "ignoring hides that word");
        ignoring.AddWord("wlak"); Eq(new WritingChecker(dict, ["wlak"]).Check("Wlak").Count, 0, "a word added to the dictionary is accepted");
        Eq(new WritingChecker(null).Check("Wlak the the").Select(i => i.Kind).ToArray(), new[] { IssueKind.Grammar }, "without a dictionary only grammar is checked");

        // Grammar (no dictionary, so only the grammar rules speak)
        // The underlines follow their words between checks
        WritingIssue At(int start, string word, IssueKind kind = IssueKind.Spelling) => new(start, word, kind, "", () => []);
        string[] Followed(string before, string after, params WritingIssue[] marks) => WritingIssue.Follow(marks, before, after).Select(i => $"{i.Start} {after.Substring(i.Start, i.Length)}").ToArray();
        Eq(Followed("a teh b wlak", "so a teh b wlak", At(2, "teh"), At(8, "wlak")), new[] { "5 teh", "11 wlak" }, "marks move when something is typed before them");
        Eq(Followed("a teh b wlak", "a teh wlak", At(2, "teh"), At(8, "wlak")), new[] { "2 teh", "6 wlak" }, "marks move back when words between them are removed");
        Eq(Followed("a teh b wlak", "a the b wlak", At(2, "teh"), At(8, "wlak")), new[] { "8 wlak" }, "a corrected word loses its mark at once");
        Eq(Followed("a teh", "a tehm", At(2, "teh")), Array.Empty<string>(), "a word that is still being typed loses its mark");
        Eq(Followed("a teh", "a teh ", At(2, "teh")), new[] { "2 teh" }, "a space after a word keeps its mark");
        Eq(Followed("a teh b", "", At(2, "teh")), Array.Empty<string>(), "no marks are left when the text is cleared");
        var none = new WritingChecker(null);
        string[] G(string text) => none.Check(text).Select(i => $"{i.Text}->{i.Suggestions.FirstOrDefault()}").ToArray();
        Eq(G("I think the the day"), new[] { "the the->the" }, "repeated word");
        Eq(G("It was had had a day"), Array.Empty<string>(), "legitimate repeats are not flagged");
        Eq(G("I saw a apple and an dog"), new[] { "a->an", "an->a" }, "a and an");
        Eq(G("An hour with a university friend, an university"), new[] { "an->a" }, "silent h and the y sound of u");
        Eq(G("An HRV reading and a HRV reading"), Array.Empty<string>(), "acronyms are not judged");
        Eq(G("i think i'm fine"), new[] { "i->I", "i'm->I'm" }, "lower-case i");
        Eq(G("It was a day. the dog went home. e.g. the dog."), new[] { "the->The" }, "sentence capital, not after e.g.");
        Eq(G("I should of gone, your welcome, their is more"), new[] { "should of->should have", "your welcome->you're welcome", "their is->there is" }, "common confusions");
        Eq(G("He don't know. They is late. She are here. I is tired."), new[] { "He don't->He doesn't", "They is->They are", "She are->She is", "I is->I am" }, "agreement");
        Eq(G("She didn't went and did not said it."), new[] { "didn't went->didn't go", "did not said->did not say" }, "base form after didn't");
        Eq(G("More better than it's own way, bigger then the day, its a day"), new[] { "More better->Better", "it's own->its own", "bigger then->bigger than", "its a->it's a" }, "comparisons, its and it's");
        Eq(G("today was fine"), new[] { "today->Today" }, "the first word of an entry gets a capital");
        Eq(G("  Today was fine"), Array.Empty<string>(), "and not when it already has one");
        Eq(G("A day , right.The next"), new[] { " ->", ".->. " }, "spacing around punctuation");
        Eq(G("Well,it was  fine"), new[] { ",->, ", "  -> " }, "comma spacing and double space");
        Eq(G("Cost 1,000 and 3.5 and file.txt and 5 ."), new[] { " ->" }, "numbers and file names are fine; a space before a final full stop is not");
        Eq(G("- tea with a friend\n- a long day\n1. went home"), Array.Empty<string>(), "list lines starting in lower case are not sentence starts");
        Eq(none.Check("I should of the the").Count, 2, "separate issues are each reported once");
        Eq(none.Check("the the").Single().Start, 0, "positions are offsets in the text");
        var overlap = new WritingChecker(dict).Check("I should of the day");
        Eq(overlap.Count(x => x.Start == 2), 1, "a misspelled word and a grammar phrase starting at the same place give one issue");

        // Personal dictionary storage (in a throwaway folder)
        var scratch = Path.Combine(Path.GetTempPath(), "hm-spelling-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ArchiveStore(scratch);
            Eq((await_(store.LoadPersonalWordsAsync())).Count, 0, "no personal words to begin with");
            await_(store.AddPersonalWordAsync(" Sipho "));
            await_(store.AddPersonalWordAsync("sipho"));
            await_(store.AddPersonalWordAsync("Zandile"));
            Eq(await_(store.LoadPersonalWordsAsync()), new List<string> { "Sipho", "Zandile" }, "words are saved trimmed, once each, in order");
            Eq(new WritingChecker(dict, await_(store.LoadPersonalWordsAsync())).Check("Wlak and Sipho met Zandile").Count, 1, "saved words are accepted by the checker next time");
        }
        finally { if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true); }

        // The dictionaries shipped with the app, each one by itself
        foreach (var (name, british) in new[] { ("en_GB", true), ("en_ZA", true), ("en_US", false) })
        {
            var shipped = Hunspell.Load(Path.Combine(SpellingService.BundledFolder, name + ".aff"), Path.Combine(SpellingService.BundledFolder, name + ".dic"));
            RealDictionary(shipped);
            Eq(new[] { "colour", "color" }.Select(shipped.Spell).ToArray(), new[] { british, !british }, $"{name}: colour or color");
            Eq(File.Exists(Path.Combine(SpellingService.BundledFolder, $"README_{name}.txt")), true, $"{name}: its licence notices are shipped with it");
        }

        // The one the app picks here: this computer's own, or a shipped one
        var english = new System.Globalization.CultureInfo("en-ZA");
        Eq(SpellingService.FoldersFor(english)[^1], SpellingService.BundledFolder, "the shipped dictionaries are looked at last");
        Eq(SpellingService.FoldersFor(new System.Globalization.CultureInfo("fr-FR")).Contains(SpellingService.BundledFolder), false, "and not on a computer set to another language");
        var real = SpellingService.Dictionary(english);
        Eq(real is not null, true, "a computer set to English always has a dictionary");
        if (real is not null) RealDictionary(real);

        Console.WriteLine($"spelling checks: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void RealDictionary(Hunspell real)
    {
        var n = real.Name;
        Eq(n.StartsWith("en_"), true, $"{n}: an English dictionary");
        Eq(new[] { "walking", "walked", "cities", "believe", "don't", "unbelievable", "Monday", "yesterday" }.Where(w => !real.Spell(w)).ToArray(), Array.Empty<string>(), $"{n}: everyday words and their forms are accepted");
        Eq(new[] { "wlaking", "beleive", "recieve", "definately", "seperate", "tommorow", "grammer" }.Where(real.Spell).ToArray(), Array.Empty<string>(), $"{n}: classic misspellings are caught");
        Eq(new[] { ("recieve", "receive"), ("seperate", "separate"), ("definately", "definitely"), ("tommorow", "tomorrow"), ("grammer", "grammar"), ("beleive", "believe"), ("wich", "which") }.Where(p => !real.Suggest(p.Item1).Contains(p.Item2)).Select(p => p.Item1).ToArray(), Array.Empty<string>(), $"{n}: the right word is among the suggestions");
        Eq(real.Suggest("recieve").Take(3).Contains("receive"), true, $"{n}: and near the top");
        Eq(real.Suggest("alot").First() == "a lot" && real.Suggest("ofthe").Contains("of the"), true, $"{n}: two words run together are offered first");
        var text = "Today I went for a long walk and felt calmer afterwards. I want to rest, read a book and write about my day. Tomorrow I will train again.";
        Eq(new WritingChecker(real).Check(text).Select(i => i.Text).ToArray(), Array.Empty<string>(), $"{n}: ordinary clean writing has no false alarms");
    }
}
