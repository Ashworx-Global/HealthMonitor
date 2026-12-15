using System.Net;
using System.Text;
using System.Text.Json;

namespace HealthMonitor.Core;

/// <summary>Body the Android companion app posts to sync a logged workout or meal to the desktop archive.</summary>
public sealed class CompanionSyncRequest
{
    public required string Id { get; init; }
    public required string Kind { get; init; } // "workout" | "nutrition"
    public required DateTimeOffset LoggedAt { get; init; }
    public required string Title { get; init; }
    public string? Notes { get; init; }
    public string? Device { get; init; }
}

/// <summary>
/// Minimal local-network HTTP receiver for the Android companion helper app, PoC equivalent of
/// src/main/companion/server.ts. No pairing/auth here (unlike the original) — this is just enough
/// to prove the phone-to-desktop sync loop: POST /v1/sync with a JSON array of entries, merged
/// into the day each entry's LoggedAt falls on.
/// </summary>
public sealed class CompanionServer(ArchiveStore archive, int port = 47321)
{
    private readonly HttpListener _listener = new();
    private CancellationTokenSource? _cts;

    public int Port { get; } = port;

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _listener.Prefixes.Add($"http://+:{Port}/");
        _listener.Start();
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        if (_listener.IsListening) _listener.Stop();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch (Exception) when (ct.IsCancellationRequested) { return; }
            _ = Task.Run(() => HandleAsync(ctx), ct);
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            if (ctx.Request.HttpMethod == "GET" && ctx.Request.Url?.AbsolutePath == "/v1/hello")
            {
                await WriteJsonAsync(ctx.Response, 200, new { app = "HealthMonitor", ok = true });
                return;
            }
            if (ctx.Request.HttpMethod == "POST" && ctx.Request.Url?.AbsolutePath == "/v1/sync")
            {
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var body = await reader.ReadToEndAsync();
                var entries = JsonSerializer.Deserialize<List<CompanionSyncRequest>>(body, JsonOpts)
                    ?? throw new InvalidDataException("Expected a JSON array of sync entries");

                var results = new List<object>();
                foreach (var entry in entries)
                {
                    var day = DateOnly.FromDateTime(entry.LoggedAt.UtcDateTime);
                    await archive.AddCompanionEntryAsync(day, new CompanionEntry
                    {
                        Id = entry.Id,
                        Kind = entry.Kind,
                        LoggedAt = entry.LoggedAt,
                        Title = entry.Title,
                        Notes = entry.Notes,
                        Device = entry.Device,
                    });
                    results.Add(new { id = entry.Id, status = "ok" });
                }
                await WriteJsonAsync(ctx.Response, 200, new { results });
                return;
            }
            await WriteJsonAsync(ctx.Response, 404, new { error = "Not found" });
        }
        catch (Exception ex)
        {
            await WriteJsonAsync(ctx.Response, 500, new { error = ex.Message });
        }
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private static async Task WriteJsonAsync(HttpListenerResponse response, int status, object body)
    {
        response.StatusCode = status;
        response.ContentType = "application/json; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body));
        await response.OutputStream.WriteAsync(bytes);
        response.OutputStream.Close();
    }
}
