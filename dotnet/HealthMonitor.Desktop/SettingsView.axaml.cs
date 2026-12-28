using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// Settings modal — the Avalonia equivalent of the real app's <c>SettingsDialog.tsx</c>, scoped
/// to the two sections this PoC can back with real functionality: appearance
/// (<c>ThemeSwitcher.tsx</c>) and the phone companion (<c>CompanionSettings.tsx</c>). The real
/// dialog's AI/Google Drive/Hevy/Nutrition tabs aren't built — this PoC has no settings
/// persistence (<c>ArchiveConfig</c>) at all, so those would be pure UI with nothing behind
/// them. The phone companion tab pairs phones with a one-time code and lists the paired ones.
/// </summary>
public partial class SettingsView : UserControl
{
    private readonly CompanionServer _companion;
    private readonly DispatcherTimer _countdown = new() { Interval = TimeSpan.FromSeconds(1) };

    public SettingsView(MainWindow owner)
    {
        InitializeComponent();
        _companion = owner.Companion;
        _archive = owner.Archive;
        FoodAddButton.Click += (_, _) => AddFood();
        MealAddButton.Click += (_, _) => AddMeal();
        FoodDrinkToggle.IsCheckedChanged += (_, _) => FoodDrinkToggle.Content = FoodDrinkToggle.IsChecked == true ? "Drink" : "Food";

        CloseButton.Click += (_, _) => owner.CloseSettings();
        GeneralTabButton.Click += (_, _) => SelectTab(general: true);
        PhoneTabButton.Click += (_, _) => SelectTab(general: false);

        ArchiveRootText.Text = owner.Archive.ArchiveRoot;
        BuildThemeOptions();

        var addresses = CompanionServer.LanAddresses();
        CompanionDetailText.Text =
            $"Computer \"{_companion.ComputerName}\" listens on {(addresses.Count > 0 ? string.Join(" or ", addresses.Select(a => $"{a}:{_companion.Port}")) : $"port {_companion.Port}")}. " +
            $"The app finds it by itself on the same Wi-Fi. Over USB the phone would use 127.0.0.1:{_companion.Port}.";

        PairButton.Click += (_, _) => { _companion.StartPairing(); ShowPairing(); };
        CancelPairButton.Click += (_, _) => { _companion.CancelPairing(); ShowPairing(); };
        _countdown.Tick += (_, _) => ShowPairing();
        void OnChanged() => Dispatcher.UIThread.Post(() => { ShowPairing(); ShowDevices(); });
        AttachedToVisualTree += (_, _) => { _companion.Changed += OnChanged; ShowPairing(); ShowDevices(); ShowFoods(); ShowMeals(); };
        DetachedFromVisualTree += (_, _) => { _companion.Changed -= OnChanged; _countdown.Stop(); };
    }

    private readonly ArchiveStore _archive;

    /// <summary>Redraws the quick-add list with a Remove button on each item.</summary>
    private void ShowFoods()
    {
        FoodList.Children.Clear();
        var library = PhoneSync.LoadLibrary(_archive);
        foreach (var preset in library.Presets)
        {
            var remove = new Button { Classes = { "hm-secondary" }, Content = "Remove", Padding = new Thickness(10, 4), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            var id = preset.Id;
            remove.Click += (_, _) =>
            {
                var current = PhoneSync.LoadLibrary(_archive);
                current.Presets.RemoveAll(p => p.Id == id);
                PhoneSync.SaveLibrary(_archive, current);
                ShowFoods();
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = $"{preset.Name} ({preset.Category})", FontWeight = FontWeight.SemiBold, FontSize = 13, Foreground = this.FindResource("HmText") as IBrush },
                    new TextBlock { Text = string.Join(", ", preset.Servings.Select(s => s.VolumeMl is { } ml ? $"{s.Label} {ml} ml" : s.Label)), FontSize = 11.5, Foreground = this.FindResource("HmMuted") as IBrush },
                },
            });
            Grid.SetColumn(remove, 1); row.Children.Add(remove);
            FoodList.Children.Add(new Border { Classes = { "hm-sunken" }, Padding = new Thickness(12, 8), Child = row });
        }
    }

    private void AddFood()
    {
        var name = FoodNameBox.Text?.Trim() ?? "";
        var serving = FoodServingBox.Text?.Trim() ?? "";
        if (name.Length == 0) { FoodMessage.Text = "Type a name first."; return; }
        if (name.Length > 40) { FoodMessage.Text = "Keep the name under 40 characters."; return; }
        var isDrink = FoodDrinkToggle.IsChecked == true;
        int? ml = null;
        if (FoodMlBox.Text?.Trim() is { Length: > 0 } typed || isDrink)
        {
            if (!int.TryParse(FoodMlBox.Text?.Trim(), out var parsed) || parsed is <= 0 or > 5000) { FoodMessage.Text = "The amount should be a number of millilitres between 1 and 5000, or empty for a food with no volume."; return; }
            ml = parsed;
        }
        if (serving.Length == 0) serving = "Serving";
        var library = PhoneSync.LoadLibrary(_archive);
        if (library.Presets.Count >= 60) { FoodMessage.Text = "The list is full (60 items). Remove one first."; return; }
        if (library.Presets.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { FoodMessage.Text = $"{name} is already on the list."; return; }
        library.Presets.Add(new PhoneSync.Preset
        {
            Id = PhoneSync.NewPresetId(name, library.Presets), Name = name, Category = isDrink ? "drink" : "food",
            Servings = [new PhoneSync.Serving { Label = serving.Length > 20 ? serving[..20] : serving, VolumeMl = ml }],
        });
        PhoneSync.SaveLibrary(_archive, library);
        FoodNameBox.Text = ""; FoodMessage.Text = $"Added {name}. It will appear on the phone after its next sync.";
        ShowFoods();
    }

    /// <summary>Redraws the meal combos with a Remove button on each.</summary>
    private void ShowMeals()
    {
        MealList.Children.Clear();
        foreach (var meal in PhoneSync.LoadLibrary(_archive).MealTemplates)
        {
            var remove = new Button { Classes = { "hm-secondary" }, Content = "Remove", Padding = new Thickness(10, 4), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            var id = meal.Id;
            remove.Click += (_, _) =>
            {
                var current = PhoneSync.LoadLibrary(_archive);
                current.MealTemplates.RemoveAll(m => m.Id == id);
                PhoneSync.SaveLibrary(_archive, current);
                ShowMeals();
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = meal.Name, FontWeight = FontWeight.SemiBold, FontSize = 13, Foreground = this.FindResource("HmText") as IBrush },
                    new TextBlock { Text = string.Join(", ", meal.Items.Select(i => i.Name)), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = this.FindResource("HmMuted") as IBrush },
                },
            });
            Grid.SetColumn(remove, 1); row.Children.Add(remove);
            MealList.Children.Add(new Border { Classes = { "hm-sunken" }, Padding = new Thickness(12, 8), Child = row });
        }
    }

    private void AddMeal()
    {
        var name = MealNameBox.Text?.Trim() ?? "";
        var items = (MealItemsBox.Text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(i => i.Length > 80 ? i[..80] : i).ToList();
        if (name.Length == 0) { MealMessage.Text = "Type a name for the meal first."; return; }
        if (name.Length > 60) { MealMessage.Text = "Keep the name under 60 characters."; return; }
        if (items.Count == 0 || items.Count > 20) { MealMessage.Text = "List between 1 and 20 items, separated by commas."; return; }
        var library = PhoneSync.LoadLibrary(_archive);
        if (library.MealTemplates.Count >= 60) { MealMessage.Text = "The list is full (60 meals). Remove one first."; return; }
        if (library.MealTemplates.Any(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { MealMessage.Text = $"{name} is already on the list."; return; }
        library.MealTemplates.Add(new PhoneSync.MealCombo { Id = PhoneSync.NewId(name, library.MealTemplates.Select(m => m.Id)), Name = name, Items = items.Select(i => new PhoneSync.MealItem { Name = char.ToUpper(i[0]) + i[1..] }).ToList() });
        PhoneSync.SaveLibrary(_archive, library);
        MealNameBox.Text = ""; MealItemsBox.Text = ""; MealMessage.Text = $"Added {name}. It will appear on the phone after its next sync.";
        ShowMeals();
    }

    /// <summary>Shows the code on offer with a countdown, or hides the card when there is none.</summary>
    private void ShowPairing()
    {
        var pairing = _companion.ActivePairing;
        PairingCard.IsVisible = pairing is not null;
        CancelPairButton.IsVisible = pairing is not null;
        PairButton.Content = pairing is null ? "Pair a phone" : "New code";
        if (pairing is null) { _countdown.Stop(); return; }
        PairingCodeText.Text = $"{pairing.Code[..3]} {pairing.Code[3..]}";
        var left = pairing.ExpiresAt - DateTimeOffset.UtcNow;
        PairingExpiryText.Text = $"Works once, for {Math.Max(0, (int)left.TotalMinutes)}:{Math.Max(0, left.Seconds):00} more. In the phone app, choose your computer and type the code.";
        _countdown.Start();
    }

    private void ShowDevices()
    {
        DevicesList.Children.Clear();
        var devices = _companion.Devices;
        PairedDevicesLabel.Text = devices.Count == 0 ? "No phones are paired yet." : "";
        PairedDevicesLabel.IsVisible = devices.Count == 0;
        foreach (var device in devices)
        {
            var remove = new Button { Classes = { "hm-secondary" }, Content = "Remove", Padding = new Thickness(10, 4), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            var id = device.Id;
            remove.Click += (_, _) => _companion.RemoveDevice(id); // Changed redraws the list
            var seen = device.LastSeen is { } at ? $"last seen {at.LocalDateTime:d MMM HH:mm}" : "not seen since pairing";
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = device.Name, FontWeight = FontWeight.SemiBold, FontSize = 13, Foreground = this.FindResource("HmText") as IBrush },
                    new TextBlock { Text = $"paired {device.PairedAt.LocalDateTime:d MMM yyyy}, {seen}", FontSize = 11.5, Foreground = this.FindResource("HmMuted") as IBrush },
                },
            });
            Grid.SetColumn(remove, 1); row.Children.Add(remove);
            DevicesList.Children.Add(new Border { Classes = { "hm-sunken" }, Padding = new Thickness(12, 8), Child = row });
        }
    }

    private void SelectTab(bool general)
    {
        GeneralTabButton.Classes.Set("active", general);
        PhoneTabButton.Classes.Set("active", !general);
        GeneralPanel.IsVisible = general;
        PhonePanel.IsVisible = !general;
    }

    private void BuildThemeOptions()
    {
        ThemeOptions.Children.Add(MakeThemeOption("System", "Match your computer", "#F5F8F7", "#0B1416", selected: false));
        ThemeOptions.Children.Add(MakeThemeOption("Dark", "Easy on the eyes", "#0B1416", "#5ED3B5", selected: true));
        ThemeOptions.Children.Add(MakeThemeOption("Light", "Reports and daylight", "#F5F8F7", "#0B7A62", selected: false));
    }

    private Border MakeThemeOption(string label, string hint, string previewBg, string accent, bool selected)
    {
        var border = new Border
        {
            Classes = { "hm-theme-option" },
            Margin = new Thickness(4),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new Border
                    {
                        Height = 40, CornerRadius = new CornerRadius(8), Background = Brush.Parse(previewBg),
                        Child = new Border
                        {
                            Width = 20, Height = 5, CornerRadius = new CornerRadius(3),
                            Background = Brush.Parse(accent),
                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                            Margin = new Thickness(0, 0, 0, 7),
                        },
                    },
                    new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = this.FindResource("HmText") as IBrush },
                    new TextBlock { Text = hint, FontSize = 11, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = this.FindResource("HmMuted") as IBrush },
                },
            },
        };
        if (selected) border.Classes.Add("selected");
        return border;
    }
}
