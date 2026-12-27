namespace HealthMonitor.Desktop;

/// <summary>
/// UI choices the dashboard keeps across rebuilds (it re-reads the archive every time a day is selected), so picking a
/// day from a list does not close that list or reset the timeline's range.
/// </summary>
public sealed class DashboardState
{
    /// <summary>The totals card whose list is open: "days", "activities" or "distance".</summary>
    public string? Drill;
    /// <summary>Timeline range: "30", "90", "365" or "all".</summary>
    public string TimelineRange = "90";
    public string? TimelineFocus;
    public bool TimelineShowAll;
}
