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
        AttachedToVisualTree += (_, _) => { _companion.Changed += OnChanged; ShowPairing(); ShowDevices(); };
        DetachedFromVisualTree += (_, _) => { _companion.Changed -= OnChanged; _countdown.Stop(); };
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
