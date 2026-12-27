using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HealthMonitor.Desktop;

/// <summary>
/// Settings modal — the Avalonia equivalent of the real app's <c>SettingsDialog.tsx</c>, scoped
/// to the two sections this PoC can back with real functionality: appearance
/// (<c>ThemeSwitcher.tsx</c>) and the phone companion (<c>CompanionSettings.tsx</c>). The real
/// dialog's AI/Google Drive/Hevy/Nutrition tabs aren't built — this PoC has no settings
/// persistence (<c>ArchiveConfig</c>) at all, so those would be pure UI with nothing behind
/// them. The phone companion tab shows the server's real live status rather than faking the
/// real app's pairing-code flow, since <c>CompanionServer</c> has no pairing concept
/// (see its own doc comment) — honest about the gap instead of pretending it's implemented.
/// </summary>
public partial class SettingsView : UserControl
{
    public SettingsView(MainWindow owner)
    {
        InitializeComponent();

        CloseButton.Click += (_, _) => owner.CloseSettings();
        GeneralTabButton.Click += (_, _) => SelectTab(general: true);
        PhoneTabButton.Click += (_, _) => SelectTab(general: false);

        ArchiveRootText.Text = owner.Archive.ArchiveRoot;
        BuildThemeOptions();

        var address = LocalIPv4() ?? "this computer";
        CompanionDetailText.Text =
            $"Listening on {address}:{owner.Companion.Port} (POST /v1/sync). " +
            $"Over USB the phone would use 127.0.0.1:{owner.Companion.Port}.";
        PairedDevicesLabel.Text = "Paired devices: not tracked in this PoC (no pairing).";
    }

    private static string? LocalIPv4()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var addr in nic.GetIPProperties().UnicastAddresses)
                if (addr.Address.AddressFamily == AddressFamily.InterNetwork) return addr.Address.ToString();
        }
        return null;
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
