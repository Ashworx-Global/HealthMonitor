using HealthMonitor.Core;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace HealthMonitor.Maui;

public sealed class DayListItem
{
    public required DateOnly Day { get; init; }
    public required string Summary { get; init; }
}

public partial class DayListPage : ContentPage
{
    private readonly ArchiveStore _archive;
    private readonly CompanionServer _companion;

    public DayListPage(ArchiveStore archive, CompanionServer companion)
    {
        InitializeComponent();
        _archive = archive;
        _companion = companion;
        ArchiveRootLabel.Text = $"Root: {_archive.ArchiveRoot}";
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        StartCompanionServer();
        Reload();
    }

    private void StartCompanionServer()
    {
        try
        {
            _companion.Start();
            var address = LocalIPv4() ?? "this device";
            CompanionStatusLabel.Text = $"Phone companion sync: listening on {address}:{_companion.Port} (POST /v1/sync)";
        }
        catch (Exception ex)
        {
            CompanionStatusLabel.Text = $"Phone companion sync could not start: {ex.Message}";
        }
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

    private async void OnImportSampleClicked(object? sender, EventArgs e)
    {
        try
        {
            var fitPath = SampleFitGenerator.WriteToTempFile();
            var decoded = await FitImporter.DecodeAsync(fitPath);
            if (decoded.Activities.Count == 0)
            {
                await DisplayAlertAsync("Import", "The sample FIT file had no sessions to import.", "OK");
                return;
            }
            var day = DateOnly.FromDateTime(decoded.Activities[0].StartedAt.UtcDateTime);
            await _archive.MergeAsync(day, decoded.Activities, decoded.Health, decoded.Source);
            File.Delete(fitPath);
            Reload();
            await DisplayAlertAsync("Import complete", $"Imported {decoded.Activities.Count} activity(ies) and {decoded.Health.Count} health reading(s) for {day}.", "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Import failed", ex.Message, "OK");
        }
    }

    private void OnRefreshClicked(object? sender, EventArgs e) => Reload();

    private void Reload()
    {
        var items = _archive.ListDays()
            .Select(day => new DayListItem { Day = day, Summary = Summarize(day) })
            .ToList();
        DaysView.ItemsSource = items;
    }

    private string Summarize(DateOnly day)
    {
        var data = _archive.LoadOrCreateAsync(day).GetAwaiter().GetResult();
        return $"{data.Activities.Count} activity, {data.CompanionEntries.Count} companion entr(y/ies)";
    }

    private async void OnDaySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not DayListItem item) return;
        DaysView.SelectedItem = null;
        await Shell.Current.GoToAsync($"{nameof(DayDetailPage)}?day={item.Day:yyyy-MM-dd}");
    }
}
