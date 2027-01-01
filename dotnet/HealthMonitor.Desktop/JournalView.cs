using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// "Your journal": a markdown editor for one day with a formatting toolbar and a live preview. It saves as you write,
/// records how long you actually spent writing (so journaling shows up as a stress-relief habit on the timeline),
/// lets you rate how you felt before and after, and exports notes for Obsidian.
/// </summary>
public sealed partial class JournalView : UserControl
{
    private static readonly string[] Prompts =
    [
        "What is one thing that went well today?",
        "What is on my mind right now, and what would help me put it down for tonight?",
        "What am I grateful for today, however small?",
        "What drained me today, and what gave me energy?",
        "What do I need more of tomorrow, and less of?",
        "How does my body feel right now? Where am I holding tension?",
        "What am I looking forward to?",
        "What is one small thing I can let go of?",
    ];

    [GeneratedRegex(@"^(\s*)(- \[[ xX]\] |[-*+] |\d+\. )(.*)$")] private static partial Regex ListLineRe();
    [GeneratedRegex(@"^\s*(#{1,6} |- \[[ xX]\] |[-*+] |\d+\. )")] private static partial Regex AnyMarkerRe();
    [GeneratedRegex(@"^\s*\d+\. ")] private static partial Regex NumberedRe();
    [GeneratedRegex(@"^\s*- \[[ xX]\] ")] private static partial Regex TaskRe();
    [GeneratedRegex(@"^\s*[-*+] (?!\[[ xX]\] )")] private static partial Regex BulletRe();

    private readonly MainWindow _owner;
    private readonly TextBox _editor = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 320, FontSize = 14, Padding = new Thickness(14, 12), VerticalContentAlignment = VerticalAlignment.Top, Watermark = "Write freely. Nothing here is graded, and it stays on your computer." };
    private readonly ContentControl _preview = new();
    private readonly TextBlock _words = new() { FontSize = 12, Foreground = ChartKit.Muted }, _status = new() { FontSize = 12, Foreground = ChartKit.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _statsLine = new() { FontSize = 12.5, Foreground = ChartKit.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<(bool After, int Value), Button> _chips = [];
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly SemaphoreSlim _saving = new(1, 1);
    private Dictionary<string, JournalMeta> _all = [];
    private JournalMeta _meta = new();
    private JournalSession? _session;
    private DateTimeOffset _lastEdit;
    private bool _loading = true, _dirty;
    private string _lastText = ""; // the text as last seen, so a change event that carries no change (such as loading) is not counted as writing
    private int _promptIndex = Random.Shared.Next(Prompts.Length);

    // spelling and grammar helper
    private const int MaxIssuesShown = 6;
    private static Task<Hunspell?>? s_dictionary; // loaded once for the whole app; it takes a moment
    private static WritingChecker? s_checker;
    private readonly DispatcherTimer _checkTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly TextBlock _helperTitle = new() { FontSize = 12.5, Foreground = ChartKit.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _issueList = new() { Spacing = 6 };
    private readonly WritingMarks _marks;
    private IReadOnlyList<WritingIssue> _issues = [];
    private string _checkedText = "";
    private int _checkVersion;

    public DateOnly Day { get; }

    /// <summary>Raised after the day's journal was written to disk.</summary>
    public event Action? Saved;

    public JournalView(MainWindow owner, DateOnly day)
    {
        _owner = owner; Day = day;
        _marks = new WritingMarks(_editor);
        _editor.TextChanged += (_, _) => OnEdited();
        _editor.AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);
        _saveTimer.Tick += async (_, _) => { _saveTimer.Stop(); await SaveAsync(); };
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); _preview.Content = MarkdownPreview.Render(_editor.Text ?? ""); };
        _checkTimer.Tick += (_, _) => { _checkTimer.Stop(); _ = RunCheckAsync(); };
        DetachedFromVisualTree += (_, _) => { _saveTimer.Stop(); _previewTimer.Stop(); _checkTimer.Stop(); _checkVersion++; };
        BuildLayout();
        _ = LoadAsync();
    }

    // ---- layout ----

    private void BuildLayout()
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new StackPanel { Children = { new TextBlock { Classes = { "hm-kicker" }, Text = "WRITE / JOURNAL" }, new TextBlock { Classes = { "hm-h2" }, Text = "Your journal", Margin = new Thickness(0, 7, 0, 0) } } });
        var date = new TextBlock { Text = Day.ToString("dddd d MMMM yyyy"), FontSize = 12, Foreground = ChartKit.Muted, VerticalAlignment = VerticalAlignment.Bottom, [Grid.ColumnProperty] = 1 };
        var refresh = new Button { Classes = { "hm-secondary" }, Content = "⟳ Refresh", Padding = new Thickness(12, 6), FontSize = 12, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 14, 0) };
        ToolTip.SetTip(refresh, "Saves, then redraws the preview, the spelling list, the stats and the layout. Use it if anything looks stale.");
        refresh.Click += async (_, _) => { try { await RefreshAsync(); } catch (Exception ex) { _status.Text = $"Could not refresh: {ex.Message}"; } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, [Grid.ColumnProperty] = 1, Children = { refresh, date } };
        date.ClearValue(Grid.ColumnProperty);
        header.Children.Add(right);

        var intro = new TextBlock { Classes = { "hm-subtle" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
            Text = "A few minutes of writing is a simple way to unwind. Each day you write is tracked on the health timeline, and you can rate how you felt before and after to see whether it helps you." };

        var toolbar = new WrapPanel { ItemSpacing = 5, LineSpacing = 5, Margin = new Thickness(0, 12, 0, 8) };
        void Tool(string label, string tip, Action action, bool bold = false, bool italic = false)
        {
            var button = new Button { Classes = { "hm-tool" }, Content = new TextBlock { Text = label, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, FontStyle = italic ? FontStyle.Italic : FontStyle.Normal } };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) => { action(); _editor.Focus(); };
            toolbar.Children.Add(button);
        }
        Tool("B", "Bold (Ctrl+B)", () => Wrap("**", "**", "bold text"), bold: true);
        Tool("I", "Italic (Ctrl+I)", () => Wrap("*", "*", "italic text"), italic: true);
        Tool("S", "Strikethrough", () => Wrap("~~", "~~", "struck text"));
        Tool("H1", "Large heading", () => Heading(1));
        Tool("H2", "Heading", () => Heading(2));
        Tool("•", "Bulleted list", () => ToggleLines(LineKind.Bullet));
        Tool("1.", "Numbered list", () => ToggleLines(LineKind.Numbered));
        Tool("☐", "Checklist", () => ToggleLines(LineKind.Task));
        Tool("❝", "Quote", () => ToggleLines(LineKind.Quote));
        Tool("</>", "Inline code", () => Wrap("`", "`", "code"));
        Tool("Link", "Link (Ctrl+K)", InsertLink);
        Tool("[[ ]]", "Obsidian [[wiki link]]", () => Wrap("[[", "]]", "note name"));
        Tool("―", "Divider", () => InsertBlock("---"));
        var prompt = new Button { Classes = { "hm-secondary" }, Content = "Give me a prompt", Padding = new Thickness(12, 6), FontSize = 12, Margin = new Thickness(10, 0, 0, 0) };
        prompt.Click += (_, _) => { InsertBlock("> " + Prompts[_promptIndex++ % Prompts.Length]); _editor.Focus(); };
        toolbar.Children.Add(prompt);

        var editorBox = new Border { Classes = { "hm-sunken" }, Padding = new Thickness(0), Child = new Panel { Children = { _editor, _marks } } };
        // The Fluent theme paints its own box behind a TextBox in each state; make them all see-through so the panel's sunken background shows.
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            _editor.Resources[key] = Brushes.Transparent;
        var previewBox = new Border { Classes = { "hm-sunken" }, VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(12, 0, 0, 0), Child = new ScrollViewer { MinHeight = 296, Content = _preview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        Grid.SetColumn(previewBox, 1);
        split.Children.Add(editorBox); split.Children.Add(previewBox);

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 10, 0, 0) };
        footer.Children.Add(_words);
        _status.HorizontalAlignment = HorizontalAlignment.Right; Grid.SetColumn(_status, 1);
        footer.Children.Add(_status);

        var helper = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Spacing = 6, Children = { _helperTitle, _issueList } };
        _helperTitle.Text = "Spelling and grammar are checked as you write. Mistakes are underlined; your words are never changed unless you click a suggestion.";

        var exportRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        Button Action(string text, string tip, Func<Task> run)
        {
            var b = new Button { Classes = { "hm-secondary" }, Content = text, Padding = new Thickness(12, 7), FontSize = 12 };
            ToolTip.SetTip(b, tip);
            b.Click += async (_, _) => { try { await run(); } catch (Exception ex) { _status.Text = $"Could not finish: {ex.Message}"; } };
            exportRow.Children.Add(b);
            return b;
        }
        Action("Export this day", "Writes this day as an Obsidian-ready note (YYYY-MM-DD.md) into your export folder.", () => ExportAsync(all: false));
        Action("Export all journals", "Writes every day you have written into your export folder. Notes with the same name are replaced.", () => ExportAsync(all: true));
        Action("Export folder…", "Choose where exported notes go. The default is Documents/HealthMonitor Journal.", ChooseFolderAsync);
        Action("Copy text", "Copies the markdown to the clipboard.", CopyAsync);

        Content = new Border
        {
            Classes = { "hm-panel" }, Margin = new Thickness(0, 18, 0, 0),
            Child = new StackPanel
            {
                Children =
                {
                    header, intro, _statsLine,
                    FeelingRow("Before writing", after: false), FeelingRow("After writing", after: true),
                    toolbar, split, helper, footer, exportRow,
                    new TextBlock { Classes = { "hm-subtle" }, FontSize = 11, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, Text = "Journaling is a habit worth tracking, not a medical measure. The before and after ratings are yours alone, and nothing here is a diagnosis." },
                },
            },
        };
    }

    private Control FeelingRow(string label, bool after)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(new TextBlock { Text = label, Width = 110, FontSize = 12.5, Foreground = ChartKit.Muted, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = "Tense", FontSize = 11, Foreground = ChartKit.Subtle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        for (var v = 1; v <= 5; v++)
        {
            var value = v;
            var chip = new Button { Classes = { "hm-chip" }, Content = v.ToString() };
            ToolTip.SetTip(chip, $"{(after ? "After" : "Before")} writing: {value} of 5 (1 tense, 5 calm). Click again to clear.");
            chip.Click += (_, _) => SetFeeling(after, value);
            _chips[(after, v)] = chip;
            row.Children.Add(chip);
        }
        row.Children.Add(new TextBlock { Text = "Calm", FontSize = 11, Foreground = ChartKit.Subtle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        return row;
    }

    private void ShowFeelings()
    {
        foreach (var ((after, value), chip) in _chips)
            chip.Classes.Set("active", (after ? _meta.FeelingAfter : _meta.FeelingBefore) == value);
    }

    private void SetFeeling(bool after, int value)
    {
        var current = after ? _meta.FeelingAfter : _meta.FeelingBefore;
        int? next = current == value ? null : value;
        if (after) _meta.FeelingAfter = next; else _meta.FeelingBefore = next;
        ShowFeelings();
        MarkDirty();
    }

    // ---- loading, editing, saving ----

    private async Task LoadAsync()
    {
        var (text, meta) = await _owner.Archive.LoadJournalAsync(Day);
        _all = await _owner.Archive.LoadAllJournalMetaAsync();
        _meta = meta;
        _loading = true;
        _editor.Text = text;
        _lastText = text;
        _loading = false;
        _preview.Content = MarkdownPreview.Render(text);
        ShowFeelings(); ShowCounts(); ShowStats();
        await PrepareCheckerAsync();
        await RunCheckAsync();
    }

    private void OnEdited()
    {
        var current = _editor.Text ?? "";
        if (_loading || current == _lastText) return;
        _lastText = current;
        var now = DateTimeOffset.Now;
        // Count time spent typing: pauses longer than a minute count as one minute (thinking), longer than ten start a new session.
        if (_session is null || (now - _lastEdit).TotalMinutes > 10)
        {
            _session = new JournalSession { StartedAt = now, DurationSeconds = 2 };
            _meta.Sessions.Add(_session);
        }
        else _session.DurationSeconds += Math.Min((now - _lastEdit).TotalSeconds, 60);
        _lastEdit = now;
        _previewTimer.Stop(); _previewTimer.Start();
        _checkTimer.Stop(); _checkTimer.Start();
        ShowCounts();
        MarkDirty();
    }

    private void MarkDirty()
    {
        _dirty = true;
        _status.Text = "Writing…";
        _saveTimer.Stop(); _saveTimer.Start();
    }

    private void ShowCounts()
    {
        var words = MarkdownLite.WordCount(_editor.Text ?? "");
        _words.Text = $"{words} word{(words == 1 ? "" : "s")}" + (_meta.WritingMinutes >= 1 ? $"  ·  {Math.Round(_meta.WritingMinutes):0} min writing today" : "");
    }

    private void ShowStats()
    {
        var today = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd");
        var stats = JournalInsights.Stats(_all, today);
        var parts = new List<string> { stats.TotalDays == 0 ? "No entries yet. Today is a good day to start." : $"Written on {stats.DaysLast28} of the last 28 days" };
        if (stats.Streak >= 2) parts.Add($"{stats.Streak}-day streak");
        if (stats.RatedDays >= 3 && stats.AverageChange is { } change)
            parts.Add($"you rated yourself calmer after writing on {stats.CalmerDays} of {stats.RatedDays} days (average {(change >= 0 ? "+" : "")}{change:0.#})");
        _statsLine.Text = string.Join("  ·  ", parts);
    }

    public async Task SaveAsync()
    {
        await _saving.WaitAsync();
        try
        {
            if (!_dirty) return;
            _dirty = false;
            var text = _editor.Text ?? "";
            await _owner.Archive.SaveJournalAsync(Day, text, _meta);
            var key = Day.ToString("yyyy-MM-dd");
            if (_meta.HasEntry) _all[key] = _meta; else _all.Remove(key);
            _status.Text = $"Saved {DateTime.Now:HH:mm}";
            ShowStats();
            Saved?.Invoke();
        }
        finally { _saving.Release(); }
    }

    /// <summary>Writes any pending changes now (used before switching days).</summary>
    public async Task FlushAsync() { _saveTimer.Stop(); await SaveAsync(); }

    /// <summary>Same, but waits for it. For closing the window, where there is no later chance.</summary>
    public void FlushBlocking()
    {
        _saveTimer.Stop();
        if (!_dirty) return;
        _dirty = false;
        var (text, meta, archive, day) = (_editor.Text ?? "", _meta, _owner.Archive, Day);
        Task.Run(() => archive.SaveJournalAsync(day, text, meta)).GetAwaiter().GetResult();
    }

    // ---- keyboard ----

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Control)
        {
            if (e.Key == Key.B) { Wrap("**", "**", "bold text"); e.Handled = true; }
            else if (e.Key == Key.I) { Wrap("*", "*", "italic text"); e.Handled = true; }
            else if (e.Key == Key.K) { InsertLink(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None) e.Handled = ContinueList();
    }

    /// <summary>Enter on a list line starts the next item; Enter on an empty item ends the list.</summary>
    private bool ContinueList()
    {
        var text = _editor.Text ?? "";
        var caret = _editor.CaretIndex;
        if (_editor.SelectionStart != _editor.SelectionEnd) return false;
        var start = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var end = text.IndexOf('\n', caret); if (end < 0) end = text.Length;
        var line = text[start..end];
        if (ListLineRe().Match(line) is not { Success: true } m || caret < start + m.Groups[1].Length + m.Groups[2].Length) return false;
        if (m.Groups[3].Value.Trim().Length == 0)
        {
            // Empty item: remove the marker and leave a blank line, ending the list.
            Replace(start, end, "", start);
            return true;
        }
        var marker = m.Groups[2].Value;
        var next = Regex.Match(marker, @"^\d+") is { Success: true } num ? $"{int.Parse(num.Value) + 1}. " : marker.StartsWith("- [", StringComparison.Ordinal) ? "- [ ] " : marker;
        var insert = "\n" + m.Groups[1].Value + next;
        Replace(caret, caret, insert, caret + insert.Length);
        return true;
    }

    /// <summary>Forces everything on screen to be drawn again from the current text: preview, checks, counts, ratings and layout.</summary>
    private async Task RefreshAsync()
    {
        _previewTimer.Stop(); _checkTimer.Stop();
        await SaveAsync();
        _all = await _owner.Archive.LoadAllJournalMetaAsync();
        var text = _editor.Text ?? "";
        _preview.Content = null;
        _preview.Content = MarkdownPreview.Render(text);
        ShowFeelings(); ShowCounts(); ShowStats();
        await RunCheckAsync();
        InvalidateMeasure(); InvalidateArrange(); InvalidateVisual();
        (Content as Control)?.InvalidateMeasure();
        _status.Text = $"Refreshed {DateTime.Now:HH:mm:ss}";
    }

    // ---- spelling and grammar helper ----

    private async Task PrepareCheckerAsync()
    {
        if (s_checker is not null) return;
        var dictionary = await (s_dictionary ??= Task.Run(() => SpellingService.Dictionary(System.Globalization.CultureInfo.CurrentCulture)));
        var words = await _owner.Archive.LoadPersonalWordsAsync();
        if (dictionary is not null) words.AddRange(SpellingService.EnchantPersonalWords(dictionary.Name));
        s_checker ??= new WritingChecker(dictionary, words);
    }

    private async Task RunCheckAsync()
    {
        if (s_checker is not { } checker) return;
        var version = ++_checkVersion;
        var text = _editor.Text ?? "";
        // Checking, and working out the suggestions that will be shown, happen off the screen's thread.
        var issues = await Task.Run(() =>
        {
            var found = checker.Check(text);
            foreach (var issue in found.Take(MaxIssuesShown)) _ = issue.Suggestions;
            return found;
        });
        if (version != _checkVersion) return; // the text moved on while this was working
        _issues = issues; _checkedText = text;
        _marks.Show(text, issues);
        ShowIssues();
    }

    private void ShowIssues()
    {
        _issueList.Children.Clear();
        var checker = s_checker;
        if (checker is null) return;
        var spelling = _issues.Count(i => i.Kind == IssueKind.Spelling);
        var grammar = _issues.Count - spelling;
        var dictionaryNote = checker.HasDictionary ? "" : "  No spelling dictionary was found on this computer, so only grammar is checked.";
        if (string.IsNullOrWhiteSpace(_checkedText)) _helperTitle.Text = "Spelling and grammar are checked as you write. Mistakes are underlined; your words are never changed unless you click a suggestion." + dictionaryNote;
        else if (_issues.Count == 0) _helperTitle.Text = "✓ Spelling and grammar look good." + dictionaryNote;
        else
        {
            var parts = new List<string>();
            if (spelling > 0) parts.Add($"{spelling} spelling");
            if (grammar > 0) parts.Add($"{grammar} grammar");
            _helperTitle.Text = $"{_issues.Count} to look at ({string.Join(", ", parts)}). They are underlined in your text; click one to go to it." + dictionaryNote;
        }
        foreach (var issue in _issues.Take(MaxIssuesShown)) _issueList.Children.Add(IssueRow(issue));
        if (_issues.Count > MaxIssuesShown)
            _issueList.Children.Add(new TextBlock { Text = $"and {_issues.Count - MaxIssuesShown} more after these", FontSize = 11.5, Foreground = ChartKit.Subtle });
    }

    private Control IssueRow(WritingIssue issue)
    {
        var colour = issue.Kind == IssueKind.Spelling ? ChartKit.Heart : ChartKit.Warn;
        var line = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(new TextBlock { Text = issue.Kind == IssueKind.Spelling ? "Spelling" : "Grammar", FontSize = 11, Foreground = colour, VerticalAlignment = VerticalAlignment.Center, Width = 54 });
        var shown = issue.Text.Trim().Length == 0 ? "space" : issue.Text.Length > 32 ? issue.Text[..32] + "…" : issue.Text;
        line.Children.Add(new TextBlock { Text = shown.Replace("\n", " "), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = ChartKit.TextBrush });
        if (issue.Kind == IssueKind.Grammar)
            line.Children.Add(new TextBlock { Text = issue.Message, FontSize = 11.5, Foreground = ChartKit.Subtle, VerticalAlignment = VerticalAlignment.Center });
        foreach (var suggestion in issue.Suggestions.Take(3))
        {
            var label = suggestion.Length == 0 ? "remove it" : suggestion.Trim().Length == 0 ? "one space" : suggestion.Trim().Length < suggestion.Length && !suggestion.Any(char.IsLetter) ? $"“{suggestion}”" : suggestion;
            var button = new Button { Classes = { "hm-tool" }, Content = new TextBlock { Text = "→ " + label } };
            ToolTip.SetTip(button, suggestion.Length == 0 ? "Remove this" : $"Replace with “{suggestion}”");
            var chosen = suggestion;
            button.Click += (_, _) => ApplySuggestion(issue, chosen);
            line.Children.Add(button);
        }
        if (issue.Suggestions.Count == 0 && issue.Kind == IssueKind.Spelling)
            line.Children.Add(new TextBlock { Text = "no suggestion", FontSize = 11.5, Foreground = ChartKit.Subtle, VerticalAlignment = VerticalAlignment.Center });
        var ignore = new Button { Classes = { "hm-tool" }, Content = new TextBlock { Text = "Ignore" } };
        ToolTip.SetTip(ignore, "Stop flagging this in this session");
        ignore.Click += (_, _) => { s_checker?.Ignore(issue); _ = RunCheckAsync(); };
        line.Children.Add(ignore);
        if (issue.Kind == IssueKind.Spelling)
        {
            var add = new Button { Classes = { "hm-tool" }, Content = new TextBlock { Text = "Add to dictionary" } };
            ToolTip.SetTip(add, "Always accept this word (for names and terms of your own)");
            add.Click += async (_, _) => { s_checker?.AddWord(issue.Text); await _owner.Archive.AddPersonalWordAsync(issue.Text); await RunCheckAsync(); };
            line.Children.Add(add);
        }

        var rowBox = new Border { Classes = { "hm-row" }, Padding = new Thickness(10, 6), Child = line };
        ToolTip.SetTip(rowBox, issue.Message);
        rowBox.PointerPressed += (_, e) =>
        {
            if (e.Source is Avalonia.StyledElement el && el.GetSelfAndLogicalAncestors().OfType<Button>().Any()) return;
            SelectIssue(issue);
        };
        return rowBox;
    }

    /// <summary>True when the text still has this issue's words where the check found them.</summary>
    private bool StillThere(WritingIssue issue) =>
        (_editor.Text ?? "") == _checkedText && issue.End <= _checkedText.Length && string.CompareOrdinal(_checkedText, issue.Start, issue.Text, 0, issue.Length) == 0;

    private void SelectIssue(WritingIssue issue)
    {
        if (!StillThere(issue)) { _ = RunCheckAsync(); return; }
        _editor.Focus();
        _editor.SelectionStart = issue.Start;
        _editor.SelectionEnd = issue.End;
        _editor.CaretIndex = issue.End;
    }

    private void ApplySuggestion(WritingIssue issue, string replacement)
    {
        if (!StillThere(issue)) { _ = RunCheckAsync(); return; }
        // Keep the spacing as typed when a suggestion only changes the punctuation or spaces.
        Replace(issue.Start, issue.End, replacement, issue.Start + replacement.Length);
        _editor.Focus();
        _ = RunCheckAsync();
    }

    // ---- formatting helpers ----

    private enum LineKind { Bullet, Numbered, Task, Quote }

    private void Replace(int from, int to, string with, int caretAfter, int? selectionEnd = null)
    {
        var text = _editor.Text ?? "";
        _editor.Text = text[..from] + with + text[to..];
        _editor.SelectionStart = caretAfter;
        _editor.SelectionEnd = selectionEnd ?? caretAfter;
        _editor.CaretIndex = selectionEnd ?? caretAfter;
    }

    private (int Start, int End) Selection() => (Math.Min(_editor.SelectionStart, _editor.SelectionEnd), Math.Max(_editor.SelectionStart, _editor.SelectionEnd));

    private void Wrap(string before, string after, string placeholder)
    {
        var text = _editor.Text ?? "";
        var (s, e) = Selection();
        if (s > 0 && s >= before.Length && e + after.Length <= text.Length && text[(s - before.Length)..s] == before && text[e..(e + after.Length)] == after && e > s)
        {
            // Already wrapped: take the markers off.
            Replace(s - before.Length, e + after.Length, text[s..e], s - before.Length, e - before.Length);
            return;
        }
        var inner = e > s ? text[s..e] : placeholder;
        Replace(s, e, before + inner + after, s + before.Length, s + before.Length + inner.Length);
    }

    private void InsertLink()
    {
        var text = _editor.Text ?? "";
        var (s, e) = Selection();
        var label = e > s ? text[s..e] : "link text";
        var insert = $"[{label}](https://)";
        var urlStart = s + label.Length + 3;
        Replace(s, e, insert, urlStart, urlStart + "https://".Length);
    }

    private void Heading(int level)
    {
        var (start, end, lines) = SelectedLines();
        var marker = new string('#', level) + " ";
        var allSame = lines.All(l => l.StartsWith(marker, StringComparison.Ordinal));
        var result = lines.Select(l => (allSame ? "" : marker) + Regex.Replace(l, @"^#{1,6} ", ""));
        var block = string.Join("\n", result);
        Replace(start, end, block, start, start + block.Length);
    }

    private void ToggleLines(LineKind kind)
    {
        var (start, end, lines) = SelectedLines();
        bool Is(string l) => kind switch { LineKind.Bullet => BulletRe().IsMatch(l), LineKind.Numbered => NumberedRe().IsMatch(l), LineKind.Task => TaskRe().IsMatch(l), _ => l.TrimStart().StartsWith("> ", StringComparison.Ordinal) };
        var allThis = lines.All(l => l.Trim().Length == 0 || Is(l));
        var number = 0;
        var result = lines.Select(l =>
        {
            var bare = kind == LineKind.Quote ? (l.TrimStart().StartsWith("> ", StringComparison.Ordinal) ? l.TrimStart()[2..] : l) : AnyMarkerRe().Replace(l, "");
            if (allThis) return bare;
            return kind switch { LineKind.Bullet => "- " + bare, LineKind.Task => "- [ ] " + bare, LineKind.Numbered => $"{++number}. " + bare, _ => "> " + bare };
        });
        var block = string.Join("\n", result);
        Replace(start, end, block, start, start + block.Length);
    }

    private (int Start, int End, string[] Lines) SelectedLines()
    {
        var text = _editor.Text ?? "";
        var (s, e) = Selection();
        var start = s == 0 ? 0 : text.LastIndexOf('\n', s - 1) + 1;
        // A selection that ends right after a line break should not drag the next line in.
        var from = e > s && text[e - 1] == '\n' ? e - 1 : e;
        var end = text.IndexOf('\n', from); if (end < 0) end = text.Length;
        return (start, end, text[start..end].Split('\n'));
    }

    /// <summary>Inserts a block (a prompt, a divider) on its own lines at the caret.</summary>
    private void InsertBlock(string block)
    {
        var text = _editor.Text ?? "";
        var (s, e) = Selection();
        var lead = s == 0 || text[s - 1] == '\n' ? "" : "\n\n";
        var insert = lead + block + "\n\n";
        Replace(s, e, insert, s + insert.Length);
    }

    // ---- export ----

    private static string DefaultExportFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) is { Length: > 0 } docs ? docs : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "HealthMonitor Journal");

    private async Task<string> ExportFolderAsync()
    {
        var folder = await _owner.Archive.LoadJournalExportFolderAsync();
        return string.IsNullOrWhiteSpace(folder) ? DefaultExportFolder : folder;
    }

    private async Task ChooseFolderAsync()
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null || !top.StorageProvider.CanPickFolder) { _status.Text = $"Folder picking is not available here. Notes go to {await ExportFolderAsync()}."; return; }
        var picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder for exported journal notes (for example, your Obsidian vault)", AllowMultiple = false });
        if (picked.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        await _owner.Archive.SaveJournalExportFolderAsync(path);
        _status.Text = $"Exports will go to {path}";
    }

    /// <summary>The note for a day: the markdown with date, tag, ratings and that day's readings as properties.</summary>
    private async Task<string> NoteAsync(DateOnly day)
    {
        var key = day.ToString("yyyy-MM-dd");
        var (text, meta) = day == Day ? (_editor.Text ?? "", _meta) : await _owner.Archive.LoadJournalAsync(day);
        var data = await _owner.Archive.LoadOrCreateAsync(day);
        var point = Insights.TimelinePoints([data], key, key)[0];
        var activities = Insights.ActivityRows([data]).Select(r => $"{char.ToUpper(r.Sport[0])}{r.Sport[1..]} {Math.Round(r.DurationSeconds / 60):0} min");
        return JournalExport.Render(key, text, meta, point, activities);
    }

    private async Task ExportAsync(bool all)
    {
        await FlushAsync();
        var folder = await ExportFolderAsync();
        Directory.CreateDirectory(folder);
        var days = all ? _all.Where(kv => kv.Value.HasEntry).Select(kv => DateOnly.ParseExact(kv.Key, "yyyy-MM-dd")).OrderBy(d => d).ToList()
            : (_meta.HasEntry || !string.IsNullOrWhiteSpace(_editor.Text) ? [Day] : []);
        if (days.Count == 0) { _status.Text = all ? "No journal entries to export yet." : "Write something first, then export it."; return; }
        foreach (var day in days)
            await File.WriteAllTextAsync(Path.Combine(folder, JournalExport.FileName(day.ToString("yyyy-MM-dd"))), await NoteAsync(day));
        _status.Text = days.Count == 1 ? $"Exported {JournalExport.FileName(days[0].ToString("yyyy-MM-dd"))} to {folder}" : $"Exported {days.Count} notes to {folder}. Notes with the same name were replaced.";
    }

    private async Task CopyAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) { _status.Text = "The clipboard is not available."; return; }
        await clipboard.SetTextAsync(_editor.Text ?? "");
        _status.Text = "Copied the text.";
    }
}
