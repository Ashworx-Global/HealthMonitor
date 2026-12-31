using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace HealthMonitor.Desktop;

/// <summary>
/// The app's colours. Every screen shares these brushes, so changing theme only recolours them: nothing has to be looked up
/// again. Route maps keep their dark background in both themes and have their own colours.
/// </summary>
public static class Palette
{
    private static readonly Dictionary<string, (SolidColorBrush Brush, Color Dark, Color Light)> Brushes = new();

    private static SolidColorBrush Add(string name, string dark, string light)
    {
        var brush = new SolidColorBrush(Color.Parse(dark));
        Brushes[name] = (brush, Color.Parse(dark), Color.Parse(light));
        return brush;
    }

    public static readonly SolidColorBrush
        Ground = Add("HmGround", "#0B1416", "#F5F8F7"),
        Surface = Add("HmSurface", "#111E21", "#FFFFFF"),
        Raised = Add("HmRaised", "#172729", "#EEF3F2"),
        Sunken = Add("HmSunken", "#081012", "#E9EFEE"),
        Hover = Add("HmHover", "#1D3134", "#E3ECEA"),
        Line = Add("HmLine", "#24383A", "#D6E0DE"),
        LineStrong = Add("HmLineStrong", "#2C4447", "#C3D0CD"),
        Text = Add("HmText", "#E8F0EE", "#0E1C1E"),
        Text2 = Add("HmText2", "#C9D6D3", "#2A3B3D"),
        Muted = Add("HmMuted", "#9DB1AE", "#4A5F5C"),
        Subtle = Add("HmSubtle", "#7F9592", "#5C716E"),
        Placeholder = Add("HmPlaceholder", "#5F7471", "#8A9B98"),
        Vital = Add("HmVital", "#5ED3B5", "#0B7A62"),
        VitalHover = Add("HmVitalHover", "#8FE6CF", "#096651"),
        OnVital = Add("HmOnVital", "#06201A", "#FFFFFF"),
        VitalSoft = Add("HmVitalSoft", "#12322C", "#DDF1EA"),
        VitalText = Add("HmVitalText", "#A6E9D6", "#0B6B56"),
        Borderline = Add("HmBorderline", "#F2B861", "#9A5B00"),
        OutOfRange = Add("HmOutOfRange", "#FF8A73", "#A8321E"),
        OutOfRangeBg = Add("HmOutOfRangeBg", "#3D1F1A", "#FBE4DF"),
        InRange = Add("HmInRange", "#6FD28B", "#356C1A"),
        Insight = Add("HmInsight", "#B79CFF", "#6A45C9"),
        Steps = Add("HmSteps", "#7FC8FF", "#2F62C9"),
        Code = Add("HmCode", "#0F2A2E", "#E3ECEA"),
        Tip = Add("HmTip", "#F0111E21", "#F0FFFFFF");

    internal static IEnumerable<(string Name, IBrush Brush)> Named => Brushes.Select(b => (b.Key, (IBrush)b.Value.Brush));

    /// <summary>Raised after the colours changed, for charts that have already been drawn.</summary>
    public static event Action? Changed;

    /// <summary>With "system", the colours follow when the computer changes between light and dark.</summary>
    public static void Follow(Application app) => app.ActualThemeVariantChanged += (_, _) => Recolour(app.ActualThemeVariant);

    /// <param name="theme">"dark", "light" or "system".</param>
    public static void Use(Application app, string theme)
    {
        app.RequestedThemeVariant = theme switch { "light" => ThemeVariant.Light, "system" => ThemeVariant.Default, _ => ThemeVariant.Dark };
        Recolour(app.ActualThemeVariant);
    }

    private static void Recolour(ThemeVariant variant)
    {
        var light = variant == ThemeVariant.Light;
        if (Ground.Color == (light ? Brushes["HmGround"].Light : Brushes["HmGround"].Dark)) return;
        foreach (var (brush, dark, bright) in Brushes.Values) brush.Color = light ? bright : dark;
        Changed?.Invoke();
    }
}

/// <summary>The brushes by name, for the screens' XAML. App.axaml merges this in before any of it is loaded.</summary>
public sealed class PaletteResources : Avalonia.Controls.ResourceDictionary
{
    public PaletteResources() { foreach (var (name, brush) in Palette.Named) this[name] = brush; }
}
