using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace HealthMonitor.Core;

/// <summary>The AI service chosen in Settings. KeyRef names an environment variable; the key itself is never stored.</summary>
public sealed record AiSettings(string Endpoint, string Model, string KeyRef);

public sealed record AiModel(string Id, string Name, bool Free);

/// <summary>Talks to an OpenAI-compatible service. Callers decide what is sent and check what comes back.</summary>
public static class AiClient
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(120) };
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Sends one system and one user message. Returns the reply's text, or what went wrong.</summary>
    public static async Task<(string? Content, string? Problem)> AskAsync(string system, string user, AiSettings ai, HttpClient? http = null)
    {
        if (await ReadVariableAsync(ai.KeyRef) is not { } key) return (null, $"Environment variable {ai.KeyRef} is not set");
        object[] messages = [new { role = "system", content = system }, new { role = "user", content = user }];
        async Task<HttpResponseMessage> SendAsync(bool jsonMode)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, ai.Endpoint);
            request.Headers.Authorization = new("Bearer", key);
            var body = new Dictionary<string, object> { ["model"] = ai.Model, ["temperature"] = 0.2, ["messages"] = messages };
            if (jsonMode) body["response_format"] = new { type = "json_object" };
            // A string body has a known length; some servers refuse a chunked one.
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");
            return await (http ?? SharedHttp).SendAsync(request);
        }
        try
        {
            var response = await SendAsync(true);
            // Some models reject JSON mode; the prompt alone asks for JSON, so retry without it.
            if ((int)response.StatusCode == 400) { response.Dispose(); response = await SendAsync(false); }
            using (response)
            {
                if (!response.IsSuccessStatusCode) return (null, $"The AI service returned HTTP {(int)response.StatusCode}{Hint((int)response.StatusCode)}");
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var content = body.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
                return (content, null);
            }
        }
        catch (TaskCanceledException) { return (null, "The AI service took too long to answer"); }
        catch (HttpRequestException ex) { return (null, $"Could not reach the AI service: {ex.Message}"); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException) { return (null, "The AI service's reply was not in the expected form"); }
    }

    private static string Hint(int status) => status switch
    {
        401 or 403 => ". Check the API key.",
        404 => ". Check the address and the model.",
        429 => ". It is limiting requests, or the account is out of credit.",
        _ => "",
    };

    /// <summary>The JSON object in a reply that may be wrapped in a code fence or prose, or null.</summary>
    internal static JsonDocument? JsonIn(string content)
    {
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try { return JsonDocument.Parse(content[start..(end + 1)]); } catch (JsonException) { return null; }
    }

    /// <summary>The models the service offers, free ones first. The key goes only to the address it belongs to.</summary>
    public static async Task<(List<AiModel> Models, string? Problem)> ListModelsAsync(string endpoint, string? keyRef, HttpClient? http = null)
    {
        if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps) return ([], "Enter the AI address first, starting with https://");
        var path = url.AbsolutePath.TrimEnd('/');
        if (path.EndsWith("/chat/completions", StringComparison.Ordinal)) path = path[..^"/chat/completions".Length];
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new UriBuilder(url) { Path = path + "/models", Query = "" }.Uri);
            if (keyRef is { Length: > 0 } && await ReadVariableAsync(keyRef) is { } key) request.Headers.Authorization = new("Bearer", key);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await (http ?? SharedHttp).SendAsync(request, limit.Token);
            if (!response.IsSuccessStatusCode) return ([], $"The model list could not be read: HTTP {(int)response.StatusCode}{Hint((int)response.StatusCode)}");
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token));
            var models = new List<AiModel>();
            foreach (var item in body.RootElement.GetProperty("data").EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var i) || i.GetString() is not { Length: > 0 } id) continue;
                var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() is { Length: > 0 } text ? text : id;
                static bool Zero(JsonElement pricing, string part) => pricing.TryGetProperty(part, out var v) && double.TryParse(v.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var cost) && cost == 0;
                var free = id.EndsWith(":free", StringComparison.Ordinal) || item.TryGetProperty("pricing", out var p) && p.ValueKind == JsonValueKind.Object && Zero(p, "prompt") && Zero(p, "completion");
                models.Add(new AiModel(id, name, free));
            }
            return models.Count == 0 ? ([], "The service returned an empty model list") : (models.OrderByDescending(m => m.Free).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList(), null);
        }
        catch (OperationCanceledException) { return ([], "The service did not list its models within 20 seconds"); }
        catch (HttpRequestException ex) { return ([], $"Could not reach {url.Host}: {ex.Message}"); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return ([], "That address did not return a model list. Check it, or type the model's ID yourself."); }
    }

    /// <summary>Apps started from a launcher or IDE often miss variables set in ~/.profile, so ask the login shell too.</summary>
    public static async Task<string?> ReadVariableAsync(string name)
    {
        if (!AppSettings.VariableName().IsMatch(name)) return null;
        if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value) return value;
        if (OperatingSystem.IsWindows()) return null;
        var shell = Environment.GetEnvironmentVariable("SHELL") is { } s && s.StartsWith('/') ? s : "/bin/sh";
        try
        {
            // The name is checked above, so it cannot inject shell syntax.
            using var process = Process.Start(new ProcessStartInfo(shell, ["-l", "-c", $"printf '%s' \"${{{name}}}\""]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { return (await process.StandardOutput.ReadToEndAsync(limit.Token)).Trim() is { Length: > 0 } found ? found : null; }
            catch (OperationCanceledException) { process.Kill(); return null; }
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }
}
