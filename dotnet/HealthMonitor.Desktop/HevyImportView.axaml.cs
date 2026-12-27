using Avalonia.Controls;
using HealthMonitor.Core;

namespace HealthMonitor.Desktop;

/// <summary>
/// Real Hevy API import dialog — pulls workouts from Hevy's public API (<see cref="HevyImporter"/>)
/// using a Pro-account API key the user pastes in, saved to the archive so it's only needed once.
/// Replaces the old "Import sample Hevy workout" synthetic-data button with the real thing.
/// </summary>
public partial class HevyImportView : UserControl
{
    private readonly MainWindow _owner;

    public HevyImportView(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;

        CancelButton.Click += (_, _) => _owner.CloseSettings();
        ImportButton.Click += OnImportClicked;

        _ = LoadSavedKeyAsync();
    }

    private async Task LoadSavedKeyAsync()
    {
        var saved = await _owner.Archive.LoadHevyApiKeyAsync();
        if (!string.IsNullOrEmpty(saved)) ApiKeyBox.Text = saved;
    }

    private async void OnImportClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var apiKey = ApiKeyBox.Text?.Trim();
        if (string.IsNullOrEmpty(apiKey))
        {
            ShowError("Paste your Hevy API key first.");
            return;
        }

        ErrorBanner.IsVisible = false;
        ImportButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        StatusText.IsVisible = true;
        StatusText.Text = "Fetching workouts from Hevy…";

        try
        {
            await _owner.Archive.SaveHevyApiKeyAsync(apiKey);
            var result = await HevyImporter.ImportAsync(_owner.Archive, apiKey);

            if (result.WorkoutsImported == 0)
            {
                StatusText.Text = "No workouts found on this Hevy account.";
                ImportButton.IsEnabled = true;
                CancelButton.IsEnabled = true;
                return;
            }

            StatusText.Text = $"Imported {result.WorkoutsImported} workout(s) " +
                               $"({result.EarliestDay:yyyy-MM-dd} to {result.LatestDay:yyyy-MM-dd}).";
            _owner.RefreshAll();
            if (result.LatestDay is { } day) _owner.SelectDay(day);
            await Task.Delay(900);
            _owner.CloseSettings();
        }
        catch (HevyApiException ex)
        {
            ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            ShowError($"Import failed: {ex.Message}");
        }
        finally
        {
            ImportButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        StatusText.IsVisible = false;
        ErrorBanner.IsVisible = true;
        ErrorText.Text = message;
    }
}
