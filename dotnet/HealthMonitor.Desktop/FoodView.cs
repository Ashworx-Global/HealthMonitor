using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// The Food tab: one day's food and drink against its calorie budget. Look a food up, or describe a meal and let AI split it;
/// either way it waits on "your plate", where amounts can be changed, and is only logged when you press Add.
/// </summary>
public sealed class FoodView : UserControl
{
    private const int MaxResults = 6;
    private static Task<FoodList>? s_list; // read once for the whole app; the archive folder only changes with a restart

    private readonly MainWindow _owner;
    private readonly DateOnly _day;
    private DayData _data;
    private IReadOnlyList<DayData> _history = [];
    private Goals _goals = Goals.Default;
    private FoodList? _foods;
    private readonly List<PlateItem> _plate = [];
    private string _meal;
    private string? _shop, _editing;
    private int _searches;
    private bool _asking, _saving;

    private readonly StackPanel _totals = new() { Spacing = 10 }, _results = new() { Spacing = 2 }, _plateList = new() { Spacing = 6 }, _own = new() { Spacing = 8, IsVisible = false }, _again = new() { Spacing = 8 }, _meals = new() { Spacing = 14 }, _week = new() { Spacing = 8 };
    private readonly WrapPanel _shops = new() { ItemSpacing = 4, LineSpacing = 4 };
    private readonly TextBox _search = new() { Classes = { "hm-input" }, FontSize = 15, MaxLength = FoodAi.MaxText, VerticalContentAlignment = VerticalAlignment.Center, PlaceholderText = "2 eggs, or describe a whole meal" };
    private readonly Button _workOut = new() { Classes = { "hm-vital" }, Content = "Work it out", VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly WrapPanel _status = new() { ItemSpacing = 8, IsVisible = false };
    private readonly TextBlock _statusText = new() { FontSize = 12, Foreground = ChartKit.Muted, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(140) };

    /// <summary>Raised after the day's food was changed on disk.</summary>
    public event Action? Changed;

    public FoodView(MainWindow owner, DateOnly day)
    {
        _owner = owner; _day = day;
        _data = new DayData { Day = DayKey(day) };
        _meal = day == Today ? Meals.At(TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone).DateTime)) : Meals.Breakfast;
        _search.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        _search.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = OnEnterAsync(); } };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); _ = SearchAsync(); };
        _workOut.Click += (_, _) => _ = WorkOutAsync();
        ToolTip.SetTip(_workOut, "Splits a meal you describe into foods and amounts with the AI service from Settings. Only the words in this box are sent. You check the result before it is added.");
        DetachedFromVisualTree += (_, _) => _searchTimer.Stop();
        BuildLayout();
        _ = LoadFoodsAsync();
    }

    private TimeZoneInfo Zone => _owner.Settings.Zone;
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone).DateTime);
    private static string DayKey(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private bool Kj => _owner.Settings.Kilojoules;
    private string Unit => Kj ? "kJ" : "kcal";
    private double Shown(double kcal) => Math.Round(Kj ? kcal * FoodLog.KilojoulesPerKcal : kcal);
    private string Energy(double kcal) => $"{Shown(kcal):#,0} {Unit}";

    // ---- layout ----

    private static TextBlock Label(string text, double size = 12, IBrush? brush = null, bool bold = false) =>
        new() { Text = text, FontSize = size, Foreground = brush ?? ChartKit.Muted, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A line for what is wrong, which takes no room while nothing is.</summary>
    private static TextBlock Problem()
    {
        var label = Label("", 12, ChartKit.Warn);
        label.IsVisible = false;
        label.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) label.IsVisible = !string.IsNullOrEmpty(label.Text); };
        return label;
    }

    private static TextBlock Title(string text) => Label(text, 15, ChartKit.TextBrush, bold: true);

    private static Border Card(params Control[] children)
    {
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.AddRange(children);
        return new Border { Classes = { "hm-sunken" }, Child = stack };
    }

    private static Button Small(string text, string tip, Action click)
    {
        var button = new Button { Classes = { "hm-tool" }, Content = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => click();
        return button;
    }

    private static Grid Row(Control left, params Control[] right)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var side = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        side.Children.AddRange(right);
        Grid.SetColumn(side, 1);
        row.Children.Add(left); row.Children.Add(side);
        return row;
    }

    private void BuildLayout()
    {
        var box = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(_workOut, 1);
        box.Children.Add(_search); box.Children.Add(_workOut);
        _status.Children.Add(_statusText);
        var left = new StackPanel { Spacing = 14, Children = { Card(Title("What did you eat or drink?"), box, _shops, _status, _results, _own, _plateList), Card(Title("Add again"), _again), Card(_week) } };
        var right = new StackPanel { Spacing = 14, Children = { Card(_meals) } };
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), Margin = new Thickness(0, 14, 0, 0) };
        columns.Children.Add(left); columns.Children.Add(right);
        void Arrange(double width)
        {
            var narrow = width < 760; // one below the other when there is no room for two
            columns.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "3*,2*");
            columns.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
            Grid.SetColumn(right, narrow ? 0 : 1); Grid.SetRow(right, narrow ? 1 : 0);
            right.Margin = narrow ? new Thickness(0, 14, 0, 0) : new Thickness(14, 0, 0, 0);
        }
        Arrange(1000);
        var wasNarrow = false;
        SizeChanged += (_, e) => { var narrow = e.NewSize.Width < 760; if (narrow != wasNarrow) { wasNarrow = narrow; Arrange(e.NewSize.Width); } };
        // The licence of the product list asks for this credit where the data is shown.
        var credit = Label("Food list: products © Open Food Facts contributors, under the Open Database License, and everyday foods from USDA FoodData Central. Typed in from labels by volunteers, so the label on the packet is always right.", 11, ChartKit.Subtle);
        credit.Margin = new Thickness(0, 14, 0, 0);
        Content = new StackPanel { Children = { Card(_totals), columns, credit } };
        DrawShops();
    }

    // ---- what is shown ----

    /// <summary>Shows the day's food. What is typed or on the plate stays.</summary>
    public async Task ShowAsync(DayData data)
    {
        _data = data;
        _goals = await _owner.Archive.LoadGoalsAsync();
        Draw();
    }

    /// <summary>The other days, for what you usually have and the week's bars.</summary>
    public void SetHistory(IReadOnlyList<DayData> days) { _history = days; DrawAgain(); DrawWeek(); }

    private void Draw() { DrawTotals(); DrawMeals(); DrawAgain(); DrawWeek(); }

    private void DrawTotals()
    {
        var t = FoodLog.Totals(_data);
        var budget = _goals.CaloriesBudget;
        _totals.Children.Clear();
        var big = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = Shown(t.Kcal).ToString("#,0"), FontSize = 30, FontWeight = FontWeight.Bold, Foreground = ChartKit.TextBrush }, new TextBlock { Text = budget > 0 ? $"of {Energy(budget)}" : $"{Unit} eaten", FontSize = 14, Foreground = ChartKit.Muted, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 5) } } };
        var left = budget - t.Kcal;
        Control side = budget > 0
            ? Label(left >= 0 ? $"{Energy(left)} left{(_day == Today ? " today" : "")}" : $"{Energy(-left)} over your budget", 15, left >= 0 ? ChartKit.Good : ChartKit.Warn, bold: true)
            : Small("Set a daily budget", "Opens your goals in Settings", () => _owner.OpenSettings("goals"));
        var unit = Small(Kj ? "Show kcal" : "Show kJ", "South African labels give energy in kJ. 1 kcal is 4.184 kJ.", ToggleUnit);
        _totals.Children.Add(Row(big, side, unit));
        if (budget > 0)
            _totals.Children.Add(new ProgressBar { Minimum = 0, Maximum = budget, Value = Math.Min(budget, t.Kcal), Height = 8, MinHeight = 8, CornerRadius = new CornerRadius(4), Background = Palette.Hover, Foreground = left >= 0 ? ChartKit.Good : ChartKit.Warn });
        var facts = new WrapPanel { ItemSpacing = 26, LineSpacing = 6 };
        void Fact(string name, string value) => facts.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Label(name), Label(value, 13, ChartKit.TextBrush, bold: true) } });
        if (t.AnyNutrients) { Fact("Protein", $"{t.Protein:0} g"); Fact("Carbs", $"{t.Carbs:0} g"); Fact("Fat", $"{t.Fat:0} g"); }
        Fact("Water", _goals.WaterMl > 0 ? $"{t.WaterMl / 1000.0:0.##} of {_goals.WaterMl / 1000.0:0.##} L" : $"{t.WaterMl / 1000.0:0.##} L");
        facts.Children.Add(Small("+ Glass of water", "Adds 250 ml of water", () => _ = AddWaterAsync()));
        _totals.Children.Add(facts);
        var notes = new List<string>();
        if (t.WithoutCalories > 0) notes.Add($"{t.WithoutCalories} item{(t.WithoutCalories == 1 ? " has" : "s have")} no calories yet, so the total is too low. Press Change beside {(t.WithoutCalories == 1 ? "it" : "them")} to add some.");
        if (t.AnyNutrients && t.WithNutrients < t.Items) notes.Add($"Protein, carbs and fat are known for {t.WithNutrients} of {t.Items} items.");
        if (notes.Count > 0) _totals.Children.Add(Label(string.Join(" ", notes), 11.5, ChartKit.Subtle));
    }

    private void ToggleUnit()
    {
        _owner.Settings.Kilojoules = !Kj;
        try { _owner.SaveSettings(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say($"The choice could not be saved: {ex.Message}"); }
        Draw(); DrawPlate(); _ = SearchAsync();
        if (_own.IsVisible) ShowOwnForm(null);
    }

    private static (string Text, IBrush Brush, string Tip) Badge(string? source, bool phone) => source switch
    {
        CalorieSource.List => ("Food list", ChartKit.Good, "From the food list on this computer"),
        CalorieSource.Ai => ("AI estimate", ChartKit.Warn, "Estimated by AI, because the food list does not have it. Change it if you know better."),
        CalorieSource.You => ("Yours", ChartKit.Vital, "Calories you entered"),
        _ => phone ? ("Phone", ChartKit.Muted, "Logged on the phone") : ("", ChartKit.Muted, ""),
    };

    private static Control BadgeOf(string? source, bool phone = false)
    {
        var (text, brush, tip) = Badge(source, phone);
        var badge = new TextBlock { Text = text, FontSize = 11, Foreground = brush, VerticalAlignment = VerticalAlignment.Center };
        if (tip.Length > 0) ToolTip.SetTip(badge, tip);
        return badge;
    }

    private void DrawMeals()
    {
        _meals.Children.Clear();
        // The app opens on the last day with data, so make it hard to log today's lunch on yesterday.
        _meals.Children.Add(_day == Today ? Title("Today") : Row(Title(_day.ToString("dddd d MMMM")), Small("Go to today", "Opens today's Food tab", () => _owner.SelectDay(Today))));
        var byMeal = FoodLog.Entries(_data).ToLookup(e => Meals.Of(e, Zone));
        foreach (var meal in Meals.All)
        {
            var entries = byMeal[meal].ToList();
            var group = new StackPanel { Spacing = 6 };
            group.Children.Add(Row(Label(Meals.Name(meal), 13, ChartKit.TextBrush, bold: true), Label(entries.Count == 0 ? "Nothing yet" : Energy(entries.Sum(e => e.Calories ?? 0)), 12.5, entries.Count == 0 ? ChartKit.Subtle : ChartKit.TextBrush)));
            // Glasses of water would fill the screen one by one.
            var water = entries.Where(FoodLog.IsWater).ToList();
            foreach (var entry in entries.Except(water.Count > 1 ? water : [])) group.Children.Add(EntryRow(entry));
            if (water.Count > 1) group.Children.Add(WaterRow(water));
            _meals.Children.Add(group);
        }
    }

    private Control WaterRow(List<CompanionEntry> water)
    {
        var name = new StackPanel { Spacing = 2, Children = { Label("Water", 13, Palette.Text2), Label($"{water.Count} drinks", 11.5) } };
        return new Border { Classes = { "hm-entry" }, Padding = new Thickness(10, 8), Child = Row(name, Label($"{water.Sum(e => e.VolumeMl ?? 0) / 1000.0:0.##} L", 12.5, ChartKit.TextBrush), Small("Remove one", "Takes out the last one", () => _ = RemoveAsync(water[^1]))) };
    }

    private Control EntryRow(CompanionEntry e)
    {
        var detail = new WrapPanel { ItemSpacing = 8 };
        if (e.Notes is { Length: > 0 }) detail.Children.Add(Label(e.Notes, 11.5));
        detail.Children.Add(BadgeOf(e.CaloriesFrom, e.Device is not null));
        var name = new StackPanel { Spacing = 2, Children = { Label(e.Title, 13, Palette.Text2), detail } };
        var kcal = Label(e.Calories is { } k ? Energy(k) : "no calories", 12.5, e.Calories is null ? ChartKit.Warn : ChartKit.TextBrush);
        var stack = new StackPanel { Spacing = 8, Children = { Row(name, kcal, Small("Change", $"Change the amount, calories or meal of {e.Title}", () => { _editing = _editing == e.Id ? null : e.Id; DrawMeals(); }), Small("✕", $"Remove {e.Title}", () => _ = RemoveAsync(e))) } };
        if (_editing == e.Id) stack.Children.Add(EditForm(e));
        return new Border { Classes = { "hm-entry" }, Padding = new Thickness(10, 8), Child = stack };
    }

    private static TextBox Number(string watermark, double width = 84) => new() { Classes = { "hm-input" }, Width = width, MaxLength = 8, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 5), PlaceholderText = watermark };
    private static ComboBox Choice(IEnumerable<string> options, int selected) => new() { ItemsSource = options.ToList(), SelectedIndex = selected, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A typed number, with either decimal sign. Empty is null; anything else that is not a number is a problem.</summary>
    private static bool TryRead(TextBox box, out double? value, double max)
    {
        value = null;
        var text = box.Text?.Trim().Replace(" ", "").Replace(',', '.') ?? "";
        if (text.Length == 0) return true;
        if (!double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v > max) return false;
        value = v;
        return true;
    }

    private static string Plain(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private Control EditForm(CompanionEntry e)
    {
        var unit = e.Category == "drink" ? "ml" : "g";
        var grams = Number(unit); var energy = Number(Unit);
        grams.Text = e.Grams is { } g ? Plain(g) : "";
        energy.Text = e.Calories is { } k ? Plain(Shown(k)) : "";
        var meal = Choice(Meals.All.Select(Meals.Name), Array.IndexOf(Meals.All, Meals.Of(e, Zone)));
        var problem = Problem();
        var followed = energy.Text; // the calories follow the weight until you type some yourself
        grams.TextChanged += (_, _) =>
        {
            if (energy.Text != followed || e.Grams is not > 0 || e.Calories is not { } was || !TryRead(grams, out var now, 10000) || now is not > 0) return;
            energy.Text = followed = Plain(Shown(was * now.Value / e.Grams.Value));
        };
        var form = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        if (e.Grams is not null) { form.Children.Add(grams); form.Children.Add(Label(unit)); }
        form.Children.Add(energy); form.Children.Add(Label(Unit)); form.Children.Add(meal);
        var save = new Button { Classes = { "hm-secondary" }, Content = "Save", Padding = new Thickness(12, 5), FontSize = 12 };
        save.Click += async (_, _) =>
        {
            if (!TryRead(grams, out var newGrams, 10000) || (e.Grams is not null && newGrams is not > 0)) { problem.Text = $"The amount should be a number of {(unit == "g" ? "grams" : "millilitres")}."; return; }
            if (!TryRead(energy, out var newEnergy, 50000)) { problem.Text = $"The energy should be a number of {Unit}."; return; }
            // An untouched number keeps its exact value instead of the rounded one on screen.
            double? kcal = newEnergy is not { } v ? null : e.Calories is { } old && Plain(Shown(old)) == energy.Text?.Trim() ? old : Math.Round(Kj ? v / FoodLog.KilojoulesPerKcal : v);
            var changed = FoodLog.Corrected(e, kcal, e.Grams is null ? null : newGrams, Meals.All[Math.Max(0, meal.SelectedIndex)]);
            _editing = null;
            await SaveAsync(entries => { var at = entries.FindIndex(x => x.Id == e.Id); if (at >= 0) entries[at] = changed; return at >= 0; }, $"Changed {e.Title}.");
        };
        form.Children.Add(save);
        form.Children.Add(Small("Put on phone", "Adds this, with its amount and calories, to the phone's quick-add buttons", () =>
        {
            try { Say(PhoneSync.OfferOnPhone(_owner.Archive, e)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say($"The phone's list could not be saved: {ex.Message}"); }
        }));
        return new StackPanel { Spacing = 6, Children = { form, problem } };
    }

    private void DrawAgain()
    {
        _again.Children.Clear();
        var usual = FoodLog.Usual(_history, Today, _meal, Zone);
        var yesterday = _history.FirstOrDefault(d => d.Day == DayKey(_day.AddDays(-1)));
        var before = yesterday is null ? [] : FoodLog.Entries(yesterday);
        if (usual.Count == 0 && before.Count == 0) { _again.Children.Add(Label("What you eat often will appear here, to add with one click.", 12.5)); return; }
        var buttons = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var e in usual)
            buttons.Children.Add(Small($"{(e.Title.Length > 34 ? e.Title[..33] + "…" : e.Title)}  {Energy(e.Calories!.Value)}", $"{e.Title}{(e.Notes is { Length: > 0 } n ? $", {n}" : "")}. Adds it to {Meals.Name(_meal).ToLowerInvariant()}.", () => _ = RepeatAsync([e], _meal)));
        if (usual.Count > 0) _again.Children.Add(buttons);
        if (before.Count == 0) return;
        var meals = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var group in before.GroupBy(e => Meals.Of(e, Zone)).OrderBy(g => Array.IndexOf(Meals.All, g.Key)))
        {
            var items = group.ToList();
            meals.Children.Add(Small($"{Meals.Name(group.Key)}  {Energy(items.Sum(e => e.Calories ?? 0))}", string.Join("\n", items.Select(e => e.Title)), () => _ = RepeatAsync(items, group.Key)));
        }
        meals.Children.Add(Small($"Everything  {Energy(before.Sum(e => e.Calories ?? 0))}", "Adds every item of the day before, each to the same meal", () => _ = RepeatAsync(before, null)));
        _again.Children.Add(Label(_day == Today ? "Yesterday" : "The day before", 12));
        _again.Children.Add(meals);
    }

    private void DrawWeek()
    {
        _week.Children.Clear();
        var days = Enumerable.Range(0, 7).Select(i => _day.AddDays(i - 6)).Select(d =>
        {
            var data = d == _day ? _data : _history.FirstOrDefault(x => x.Day == DayKey(d));
            var t = data is null ? null : FoodLog.Totals(data);
            return (Day: d, Kcal: t is not null && t.Items > t.WithoutCalories ? t.Kcal : (double?)null);
        }).ToList();
        var known = days.Where(d => d.Kcal is not null).ToList();
        _week.Children.Add(Title("Seven days"));
        if (known.Count == 0) { _week.Children.Add(Label("Each day's calories will be drawn here.", 12.5)); return; }
        _week.Children.Add(new FoodWeekCanvas(days, _goals.CaloriesBudget, Energy));
        _week.Children.Add(Label($"Average {Energy(known.Average(d => d.Kcal!.Value))} over {known.Count} logged day{(known.Count == 1 ? "" : "s")}.{(_goals.CaloriesBudget > 0 ? " The dashed line is your budget." : "")}", 11.5, ChartKit.Subtle));
    }

    // ---- looking up ----

    private async Task LoadFoodsAsync()
    {
        try
        {
            var root = _owner.Archive.ArchiveRoot;
            _foods = await (s_list ??= Task.Run(() => FoodList.Load(root)));
            if (_search.Text is { Length: > 0 } || _shop is not null) await SearchAsync();
        }
        catch (Exception ex) { s_list = null; Say($"The food list could not be read: {ex.Message}"); }
    }

    private void DrawShops()
    {
        _shops.Children.Clear();
        foreach (var (name, shop) in new (string, string?)[] { ("All", null) }.Concat(FoodList.Shops.Select(s => (s, (string?)s))).Append(("My foods", "mine")))
        {
            var button = new Button { Classes = { "hm-tab" }, Content = name, FontSize = 12, Padding = new Thickness(8, 5) };
            button.Classes.Set("active", _shop == shop);
            button.Click += (_, _) => { _shop = shop; DrawShops(); _ = SearchAsync(); _search.Focus(); };
            _shops.Children.Add(button);
        }
        _shops.Children.Add(Small("+ Add my own", "For a food that is not in the list: copy the numbers from its label", () => ShowOwnForm(_own.IsVisible ? null : FoodList.Amount(_search.Text ?? "").Food, toggle: true)));
    }

    private List<Food> _found = [];
    private FoodAmount? _amount;

    private async Task SearchAsync()
    {
        if (_foods is not { } foods) return;
        var search = ++_searches;
        var (text, shop) = (_search.Text?.Trim() ?? "", _shop);
        var (amount, rest) = FoodList.Amount(text);
        var found = text.Length < 2 && shop != "mine" ? [] : await Task.Run(() => foods.Search(rest, shop, MaxResults) is { Count: > 0 } hits ? hits : amount is null ? [] : foods.Search(text, shop, MaxResults));
        if (search != _searches) return;
        (_found, _amount) = (found, amount);
        _results.Children.Clear();
        foreach (var food in found) _results.Children.Add(ResultRow(food, amount));
        if (found.Count > 0) return;
        if (shop == "mine" && text.Length == 0) _results.Children.Add(Label("Foods you add yourself are kept here.", 12.5));
        else if (text.Length >= 2)
            _results.Children.Add(Label(shop is null or "mine"
                ? "Not in the list. For a meal in your own words press Work it out, or add the food from its label with + Add my own."
                : $"Nothing found for {shop}. The list has more products from some shops than others, so try All.", 12.5));
    }

    private Control ResultRow(Food food, FoodAmount? amount)
    {
        var item = PlateItem.From(food, amount);
        var where = food.Brand ?? food.Shops.FirstOrDefault();
        var name = new StackPanel { Spacing = 1, Children = { Label(food.Name, 13, ChartKit.TextBrush, bold: true), Label(string.Join(" · ", new[] { where, item.Amount }.Where(x => !string.IsNullOrEmpty(x))), 11.5) } };
        var pick = new Button { Classes = { "hm-row" }, Content = Row(name, Label(Energy(item.Kcal), 13, ChartKit.TextBrush)) };
        ToolTip.SetTip(pick, food.NoWeight ? "Put it on your plate" : $"Put it on your plate. {Energy(food.Kcal)} per 100 {(food.Drink ? "ml" : "g")}.");
        pick.Click += (_, _) => Put(food);
        if (!food.Mine) return pick;
        return Row(pick, Small("✕", $"Remove {food.Name} from your foods. Days it was logged on keep it.", () =>
        {
            try { _foods!.RemoveMine(food.Id); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say($"It could not be removed: {ex.Message}"); }
            _ = SearchAsync();
        }));
    }

    private void Put(Food food)
    {
        _plate.Add(PlateItem.From(food, _amount));
        _search.Text = "";
        _results.Children.Clear();
        Say("");
        DrawPlate();
        _search.Focus();
    }

    /// <summary>Enter takes the first result. With none it does nothing, rather than sending the text to AI unasked.</summary>
    private async Task OnEnterAsync()
    {
        _searchTimer.Stop();
        await SearchAsync();
        if (_found.Count > 0 && _search.Text is { Length: >= 2 }) Put(_found[0]);
    }

    private async Task WorkOutAsync()
    {
        if (_asking || _foods is null) return;
        if (_owner.Settings.Ai is not { } ai) { Say("Work it out needs an AI service. Set one up under AI in Settings, or look foods up by name without it."); _owner.OpenSettings("ai"); return; }
        var text = _search.Text?.Trim() ?? "";
        if (text.Length == 0) { Say("Type what you ate first, for example: 2 slices of toast with peanut butter and rooibos with milk."); return; }
        _asking = true; _workOut.IsEnabled = false; _workOut.Content = "Working…";
        Say("Asking the AI service. This can take a moment.");
        try
        {
            var (items, problem) = await FoodAi.WorkOutAsync(text, _foods, ai);
            _plate.AddRange(items);
            if (items.Count > 0 && _search.Text?.Trim() == text) { _search.Text = ""; _results.Children.Clear(); }
            Say(problem ?? "Check the amounts, then press Add.");
            DrawPlate();
        }
        catch (Exception ex) { Say($"That did not work: {ex.Message}"); }
        finally { _asking = false; _workOut.IsEnabled = true; _workOut.Content = "Work it out"; }
    }

    // ---- your plate ----

    private TextBlock? _plateTotal;
    private Button? _addPlate;

    private void DrawPlate()
    {
        _plateList.Children.Clear();
        (_plateTotal, _addPlate) = (null, null);
        if (_plate.Count == 0) return;
        _plateList.Children.Add(new Border { Height = 1, Background = Palette.Line, Margin = new Thickness(0, 4) });
        _plateList.Children.Add(Title("Your plate"));
        foreach (var item in _plate) _plateList.Children.Add(PlateRow(item));
        var meals = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var meal in Meals.All)
        {
            var button = new Button { Classes = { "hm-tab" }, Content = meal == Meals.Snacks ? "Snack" : Meals.Name(meal), FontSize = 12, Padding = new Thickness(10, 5) };
            button.Classes.Set("active", meal == _meal);
            button.Click += (_, _) => { _meal = meal; DrawPlate(); DrawAgain(); };
            meals.Children.Add(button);
        }
        _addPlate = new Button { Classes = { "hm-vital" } };
        _addPlate.Click += (_, _) => _ = AddPlateAsync();
        _plateTotal = Label("", 12);
        _plateList.Children.Add(Row(meals, Small("Clear", "Empties the plate without adding anything", () => { _plate.Clear(); DrawPlate(); }), _addPlate));
        _plateList.Children.Add(_plateTotal);
        ShowPlateTotal();
    }

    private void ShowPlateTotal()
    {
        if (_addPlate is null || _plateTotal is null) return;
        var kcal = _plate.Sum(i => i.Kcal);
        _addPlate.Content = $"Add {Energy(kcal)}";
        var left = _goals.CaloriesBudget - FoodLog.Totals(_data).Kcal - kcal;
        _plateTotal.Text = $"Protein {_plate.Sum(i => i.Protein ?? 0):0} g · carbs {_plate.Sum(i => i.Carbs ?? 0):0} g · fat {_plate.Sum(i => i.Fat ?? 0):0} g"
            + (_goals.CaloriesBudget > 0 ? left >= 0 ? $". Leaves {Energy(left)} for the day." : $". {Energy(-left)} over the day's budget." : "");
    }

    private Control PlateRow(PlateItem item)
    {
        var kcal = Label(Energy(item.Kcal), 13, ChartKit.TextBrush, bold: true); kcal.Width = 78; kcal.TextAlignment = TextAlignment.Right;
        var count = Number("", 62); count.Text = Plain(item.Count);
        ToolTip.SetTip(count, "How many, or how much");
        var portion = Choice(item.Portions.Select(p => p.Label), Math.Max(0, item.Portions.IndexOf(item.Portion)));
        portion.MaxWidth = 150;
        void Update() { kcal.Text = Energy(item.Kcal); ShowPlateTotal(); }
        count.TextChanged += (_, _) => { item.Count = TryRead(count, out var n, 10000) && n is { } v ? v : 0; Update(); };
        portion.SelectionChanged += (_, _) =>
        {
            if (portion.SelectedIndex < 0) return;
            var (old, now) = (item.Portion, item.Portions[portion.SelectedIndex]);
            if (old == now) return;
            // Between grams and a portion the amount stays about the same; between two portions so does the count.
            var (oldIsUnit, nowIsUnit) = (old.Grams == 1, now.Grams == 1);
            var grams = item.Grams;
            item.Portion = now;
            if (oldIsUnit || nowIsUnit) count.Text = Plain(Math.Max(nowIsUnit ? 1 : 0.5, nowIsUnit ? Math.Round(grams) : Math.Round(grams / now.Grams * 2) / 2));
            Update();
        };
        var name = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { Label(item.Brand is { Length: > 0 } b && !item.Name.Contains(b, StringComparison.OrdinalIgnoreCase) ? $"{item.Name} ({b})" : item.Name, 13, Palette.Text2, bold: true), BadgeOf(item.Source) } };
        return new Border { Classes = { "hm-entry" }, Padding = new Thickness(10, 8), Child = Row(name, count, portion, kcal, Small("✕", $"Take {item.Name} off the plate", () => { _plate.Remove(item); DrawPlate(); })) };
    }

    // ---- a food of your own ----

    private void ShowOwnForm(string? name, bool toggle = false)
    {
        if (toggle && _own.IsVisible) { _own.IsVisible = false; return; }
        _own.Children.Clear();
        _own.IsVisible = true;
        var nameBox = new TextBox { Classes = { "hm-input" }, FontSize = 13, MaxLength = 60, PlaceholderText = "Name, as you would search for it", Text = name ?? "" };
        var energy = Number("Energy"); var unit = Choice(["kcal", "kJ"], Kj ? 1 : 0);
        var basis = Choice(["per 100 g", "per 100 ml", "per serving"], 0);
        var serving = Number("1 serving, in g", 120);
        var protein = Number("Protein g"); var carbs = Number("Carbs g"); var fat = Number("Fat g");
        ToolTip.SetTip(serving, "What one serving weighs in grams, or its millilitres: a chicken quarter is about 140. Not how many you ate. Leave it empty if you do not know.");
        var problem = Problem(); double? warnedAbout = null;
        var save = new Button { Classes = { "hm-secondary" }, Content = "Save and put on plate", Padding = new Thickness(12, 7), FontSize = 12 };
        save.Click += (_, _) =>
        {
            var title = nameBox.Text?.Trim() ?? "";
            if (title.Length == 0) { problem.Text = "Give it a name first."; return; }
            if (!TryRead(energy, out var e, 50000) || e is not { } typedEnergy) { problem.Text = "Enter its energy, as a number from the label."; return; }
            if (!TryRead(serving, out var size, 5000) || size is 0) { problem.Text = "The serving size should be a number of grams or millilitres, or empty."; return; }
            if (size < 5 && warnedAbout != size) { warnedAbout = size; problem.Text = $"Does one serving really weigh only {size:0.#} g? Enter its weight, or leave it empty if you do not know. Press Save again if it is right."; return; }
            if (!TryRead(protein, out var p, 1000) || !TryRead(carbs, out var c, 1000) || !TryRead(fat, out var f, 1000)) { problem.Text = "Protein, carbs and fat should be numbers of grams, or empty."; return; }
            var kcal = unit.SelectedIndex == 1 ? typedEnergy / FoodLog.KilojoulesPerKcal : typedEnergy;
            var perServing = basis.SelectedIndex == 2;
            var scale = perServing && size is { } s ? 100 / s : 1;
            if ((!perServing || size is not null) && kcal * scale > 905) { problem.Text = unit.SelectedIndex == 0 ? "That is more than pure fat has. Is the number on the label in kJ?" : "That is more than pure fat has. Check the number and the amount it is for."; return; }
            double? Scaled(double? v) => v is { } x ? Math.Round(x * scale, 2) : null;
            try
            {
                var saved = _foods!.SaveMine(new Food
                {
                    Id = "", Name = title, Drink = basis.SelectedIndex == 1, Kcal = Math.Round(kcal * scale, 2), Protein = Scaled(p), Carbs = Scaled(c), Fat = Scaled(f),
                    Portions = size is { } g ? [new("serving", g)] : perServing ? [new("serving", 100)] : [], NoWeight = perServing && size is null,
                });
                _own.IsVisible = false;
                _amount = null;
                Put(saved);
                Say($"Saved {saved.Name} to My foods.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problem.Text = $"It could not be saved: {ex.Message}"; }
        };
        _own.Children.Add(Label("Copy these from the label. Only the name and energy are needed.", 12));
        _own.Children.Add(nameBox);
        _own.Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { energy, unit, basis, serving } });
        _own.Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { protein, carbs, fat, save } });
        _own.Children.Add(problem);
        nameBox.Focus();
    }

    // ---- logging ----

    private void Say(string text, Action? undo = null)
    {
        _statusText.Text = text;
        _status.IsVisible = text.Length > 0;
        while (_status.Children.Count > 1) _status.Children.RemoveAt(1);
        if (undo is not null) _status.Children.Add(Small("Undo", "Puts it back as it was", undo));
    }

    private async Task AddPlateAsync()
    {
        if (_plate.Any(i => i.Count <= 0)) { Say("Enter an amount above 0 for everything on your plate, or take it off with ✕."); return; }
        var at = Meals.TimeFor(_day, _meal, Zone, DateTimeOffset.UtcNow);
        var (items, meal) = (_plate.ToList(), _meal);
        var added = items.Select(i => i.ToEntry(at, meal)).ToList();
        if (!await AddAsync(added, $"Added {(added.Count == 1 ? added[0].Title : $"{added.Count} items")} to {Meals.Name(meal).ToLowerInvariant()}.")) return;
        _plate.RemoveAll(items.Contains);
        DrawPlate();
    }

    private Task AddWaterAsync()
    {
        var glass = new PlateItem { Name = "Water", Drink = true, Portions = [new("glass", 250)], Portion = new("glass", 250), Source = CalorieSource.List, ProteinPer100 = 0, CarbsPer100 = 0, FatPer100 = 0 };
        return AddAsync([glass.ToEntry(Meals.TimeFor(_day, Meals.Snacks, Zone, DateTimeOffset.UtcNow), Meals.Snacks)], "Added a glass of water.");
    }

    /// <summary>Adds copies, all to one meal or, with none given, each to the meal it was part of.</summary>
    private Task RepeatAsync(IReadOnlyList<CompanionEntry> entries, string? meal) =>
        AddAsync(entries.Select(e => { var m = meal ?? Meals.Of(e, Zone); return FoodLog.Again(e, Meals.TimeFor(_day, m, Zone, DateTimeOffset.UtcNow), m); }).ToList(), $"Added {(entries.Count == 1 ? entries[0].Title : $"{entries.Count} items")}.");

    private Task<bool> AddAsync(List<CompanionEntry> added, string done)
    {
        var ids = added.Select(e => e.Id).ToHashSet();
        return SaveAsync(all => { all.AddRange(added); return true; }, done, () => _ = SaveAsync(all => all.RemoveAll(e => ids.Contains(e.Id)) > 0, "Taken out again."));
    }

    private Task<bool> RemoveAsync(CompanionEntry entry) =>
        SaveAsync(all => all.RemoveAll(e => e.Id == entry.Id) > 0, $"Removed {entry.Title}.", () => _ = SaveAsync(all => { if (all.Any(e => e.Id == entry.Id)) return false; all.Add(entry); return true; }, $"{entry.Title} is back."));

    private async Task<bool> SaveAsync(Func<List<CompanionEntry>, bool> change, string done, Action? undo = null)
    {
        if (_saving) return false; // a second click while the first is being saved
        if (_owner.ArchiveMissing) { Say("The archive folder is not available, so nothing can be saved. Connect its drive and start Health Monitor again."); return false; }
        _saving = true;
        try
        {
            await _owner.Archive.UpdateDayAsync(_day, d => change(d.CompanionEntries));
            _data = await _owner.Archive.LoadOrCreateAsync(_day);
            // A summary written earlier would still describe the day without this.
            if (await _owner.Archive.LoadSummaryAsync(_day) is not null) await _owner.Archive.RefreshSummaryAsync(_day);
            _owner.Backup.Soon();
            Say(done, undo);
            Draw(); ShowPlateTotal();
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { Say($"That could not be saved: {ex.Message}"); return false; }
        finally { _saving = false; }
    }
}

/// <summary>Seven days of calories as bars, with the budget as a dashed line. A day with nothing logged is a gap, not a zero.</summary>
public sealed class FoodWeekCanvas(IReadOnlyList<(DateOnly Day, double? Kcal)> days, int budget, Func<double, string> energy) : Control
{
    private const double High = 130, Foot = 20;

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width, High);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var i = (int)Math.Floor(e.GetPosition(this).X / (Bounds.Width / days.Count));
        ToolTip.SetTip(this, i >= 0 && i < days.Count ? $"{days[i].Day:ddd d MMM}: {(days[i].Kcal is { } k ? energy(k) : "nothing logged")}" : null);
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size)); // so that the whole area has tooltips
        var max = Math.Max(1, Math.Max(budget, days.Max(d => d.Kcal ?? 0))) * 1.05;
        var slot = Bounds.Width / days.Count; var floor = High - Foot;
        for (var i = 0; i < days.Count; i++)
        {
            if (days[i].Kcal is { } kcal)
            {
                var h = Math.Max(2, floor * kcal / max);
                context.DrawRectangle(budget > 0 && kcal > budget ? ChartKit.Warn : ChartKit.Good, null, new Rect(i * slot + slot * 0.2, floor - h, slot * 0.6, h), 3, 3);
            }
            var label = ChartKit.Text(days[i].Day.ToString("ddd"), 10.5, i == days.Count - 1 ? ChartKit.TextBrush : ChartKit.Subtle, i == days.Count - 1);
            context.DrawText(label, new Point((i + 0.5) * slot - label.Width / 2, floor + 5));
        }
        context.DrawLine(ChartKit.AxisPen, new Point(0, floor), new Point(Bounds.Width, floor));
        if (budget <= 0) return;
        var y = floor - floor * budget / max;
        context.DrawLine(new Pen(ChartKit.Muted, 1, new DashStyle([4, 4], 0)), new Point(0, y), new Point(Bounds.Width, y));
    }
}
