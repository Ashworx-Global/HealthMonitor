using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

public enum DayIcon { Cycling, Running, Swimming, Strength, Other, Journal }

/// <summary>
/// Small line icons for the calendar. The sports are the same 24×24 drawings and name rules as the main app's
/// <c>SportIcon.tsx</c>; the journal pencil exists only here, because only this app has a journal.
/// </summary>
public static class CalendarIcons
{
    private static readonly Dictionary<DayIcon, Geometry> Shapes = new()
    {
        [DayIcon.Cycling] = Geometry.Parse("M1.5 16a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0 -7 0M15.5 16a3.5 3.5 0 1 0 7 0a3.5 3.5 0 1 0 -7 0M5 16l4-8h6l4 8M9 8l3 8h-3M14 5h3"),
        [DayIcon.Running] = Geometry.Parse("M12 4.5a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M8 21l3-6 3 2v4M11 15l1-5 4 3 3-1M12 10l-4 1-2 3"),
        [DayIcon.Swimming] = Geometry.Parse("M15 6a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M3 17c2 1.5 4 1.5 6 0s4-1.5 6 0 4 1.5 6 0M5 13l5-4 3 2 3-2"),
        [DayIcon.Strength] = Geometry.Parse("M6 7v10M18 7v10M3 10v4M21 10v4M6 12h12"),
        [DayIcon.Other] = Geometry.Parse("M3 12h4l2-5 4 10 2-5h6"),
        [DayIcon.Journal] = Geometry.Parse("M3 21l1.5-5.5L16 4l4 4L8.5 19.5L3 21M13 7l4 4"),
    };

    /// <summary>An activity's icon. A gym visit logged in Hevy is strength training even when the watch called it something else.</summary>
    public static DayIcon For(Activity activity)
    {
        if (activity.Workout is not null) return DayIcon.Strength;
        bool Has(params string[] words) => words.Any(w => activity.Sport.Contains(w, StringComparison.OrdinalIgnoreCase));
        return Has("cycl", "bik", "ride") ? DayIcon.Cycling
            : Has("run", "walk", "hik", "trail") ? DayIcon.Running
            : Has("swim") ? DayIcon.Swimming
            : Has("train", "strength", "cardio", "fitness", "gym") ? DayIcon.Strength
            : DayIcon.Other;
    }

    public static Control Make(DayIcon icon, double size, IBrush? brush) => new Viewbox
    {
        Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
        Child = new Canvas
        {
            Width = 24, Height = 24,
            Children = { new Avalonia.Controls.Shapes.Path { Data = Shapes[icon], Stroke = brush, StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round } },
        },
    };
}
