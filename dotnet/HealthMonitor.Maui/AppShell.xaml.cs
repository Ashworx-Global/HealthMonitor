namespace HealthMonitor.Maui;

public partial class AppShell : Shell
{
	public AppShell(DayListPage dayListPage)
	{
		InitializeComponent();
		// The root ShellContent's page comes from DI (so it gets ArchiveStore/CompanionServer);
		// detail pages are resolved the same way through route registration below.
		((ShellContent)Items[0].Items[0].Items[0]).Content = dayListPage;
		Routing.RegisterRoute(nameof(DayDetailPage), typeof(DayDetailPage));
	}
}
