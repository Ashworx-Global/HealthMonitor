using System.Text;
using System.Text.Json;
using HealthMonitor.Core;

namespace HealthMonitor.Companion;

/// <summary>
/// PoC phone companion app. Posts a logged workout to the desktop app's local HTTP receiver
/// (HealthMonitor.Core.CompanionServer) over the LAN — the Android-side half of the sync loop
/// described in src/android/ + src/main/companion/ in the original TypeScript app, re-derived
/// here rather than ported line for line: no pairing/auth in this PoC, just the sync POST itself.
/// </summary>
[Android.App.Activity(Label = "@string/app_name", MainLauncher = true)]
public class MainActivity : Android.App.Activity
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(Resource.Layout.activity_main);

        var serverAddress = FindViewById<EditText>(Resource.Id.serverAddress)!;
        var workoutTitle = FindViewById<EditText>(Resource.Id.workoutTitle)!;
        var statusText = FindViewById<TextView>(Resource.Id.statusText)!;
        var button = FindViewById<Button>(Resource.Id.logWorkoutButton)!;

        button.Click += async (_, _) =>
        {
            var address = serverAddress.Text?.Trim();
            if (string.IsNullOrEmpty(address))
            {
                statusText.Text = "Enter the desktop app's address first.";
                return;
            }
            statusText.Text = "Syncing…";
            try
            {
                var entry = new CompanionSyncRequest
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Kind = "workout",
                    LoggedAt = DateTimeOffset.Now,
                    Title = string.IsNullOrWhiteSpace(workoutTitle.Text) ? "Workout" : workoutTitle.Text!,
                    Device = Android.OS.Build.Model ?? "Android phone",
                };
                var json = JsonSerializer.Serialize(new[] { entry }, CompanionJsonContext.Default.CompanionSyncRequestArray);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                var response = await Http.PostAsync($"http://{address}/v1/sync", content);
                var body = await response.Content.ReadAsStringAsync();
                statusText.Text = response.IsSuccessStatusCode
                    ? $"Synced: {body}"
                    : $"Desktop rejected it ({(int)response.StatusCode}): {body}";
            }
            catch (Exception ex)
            {
                statusText.Text = $"Could not reach the desktop app: {ex.Message}";
            }
        };
    }
}

// .NET for Android disables reflection-based JSON serialization by default (trimming/AOT);
// a source-generated context is required instead of JsonSerializer.Serialize(object).
[System.Text.Json.Serialization.JsonSerializable(typeof(CompanionSyncRequest[]))]
internal partial class CompanionJsonContext : System.Text.Json.Serialization.JsonSerializerContext
{
}
