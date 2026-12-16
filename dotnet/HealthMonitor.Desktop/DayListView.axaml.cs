using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

public sealed class DayListItem
{
    public required DateOnly Day { get; init; }
    public required string Summary { get; init; }
}

public partial class DayListView : UserControl
{
    private readonly MainWindow _owner;

    public DayListView(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;
        ArchiveRootLabel.Text = $"Root: {_owner.Archive.ArchiveRoot}";
        ImportSampleButton.Click += OnImportSampleClicked;
        RefreshButton.Click += (_, _) => Reload();
        DaysList.DoubleTapped += OnDaySelected;

        StartCompanionServer();
        Reload();
    }

    private void StartCompanionServer()
    {
        try
        {
            _owner.Companion.Start();
            var address = LocalIPv4() ?? "this computer";
            CompanionStatusLabel.Text = $"Phone companion sync: listening on {address}:{_owner.Companion.Port} (POST /v1/sync)";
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

    private async void OnImportSampleClicked(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        try
        {
            var fitPath = SampleFitGenerator.WriteToTempFile();
            var decoded = await FitImporter.DecodeAsync(fitPath);
            if (decoded.Activities.Count == 0)
            {
                await ShowMessage(topLevel, "Import", "The sample FIT file had no sessions to import.");
                return;
            }
            var day = DateOnly.FromDateTime(decoded.Activities[0].StartedAt.UtcDateTime);
            await _owner.Archive.MergeAsync(day, decoded.Activities, decoded.Health, decoded.Source);
            File.Delete(fitPath);
            Reload();
            await ShowMessage(topLevel, "Import complete", $"Imported {decoded.Activities.Count} activity(ies) and {decoded.Health.Count} health reading(s) for {day}.");
        }
        catch (Exception ex)
        {
            await ShowMessage(topLevel, "Import failed", ex.Message);
        }
    }

    private static Task ShowMessage(TopLevel? topLevel, string title, string message)
    {
        // Avalonia has no built-in DisplayAlert; a real app would use a dialog library.
        // For this PoC, printing to the console is enough — the smoke test already proves
        // the import logic itself, so this dialog is purely a UI affordance.
        Console.WriteLine($"[{title}] {message}");
        return Task.CompletedTask;
    }

    private async void Reload()
    {
        // Blocking on LoadOrCreateAsync synchronously here (GetAwaiter().GetResult()) deadlocks
        // once there's at least one day to summarize: this runs on the UI thread, and on Linux's
        // async file I/O the read genuinely yields, so its continuation has to be posted back to
        // the same UI thread via Avalonia's dispatcher SynchronizationContext — which is the
        // thread currently blocked waiting for it. Must actually await instead.
        var items = new List<DayListItem>();
        foreach (var day in _owner.Archive.ListDays())
            items.Add(new DayListItem { Day = day, Summary = await SummarizeAsync(day) });
        DaysList.ItemsSource = items;
    }

    private async Task<string> SummarizeAsync(DateOnly day)
    {
        var data = await _owner.Archive.LoadOrCreateAsync(day);
        return $"{data.Activities.Count} activity, {data.CompanionEntries.Count} companion entr(y/ies)";
    }

    private void OnDaySelected(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (DaysList.SelectedItem is DayListItem item) _owner.ShowDayDetail(item.Day);
    }
}
