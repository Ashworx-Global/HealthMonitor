using HealthMonitor.Core;
using Microsoft.Extensions.Logging;

namespace HealthMonitor.Maui;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

		var archiveRoot = Path.Combine(FileSystem.AppDataDirectory, "archive");
		builder.Services.AddSingleton(new ArchiveStore(archiveRoot));
		builder.Services.AddSingleton(sp => new CompanionServer(sp.GetRequiredService<ArchiveStore>()));
		builder.Services.AddTransient<DayListPage>();
		builder.Services.AddTransient<DayDetailPage>();
		builder.Services.AddSingleton<AppShell>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
