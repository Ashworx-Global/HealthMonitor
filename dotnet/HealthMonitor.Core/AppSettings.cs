using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace HealthMonitor.Core;

/// <summary>
/// The desktop app's settings, saved as settings.json beside the archive (not in it, so they are never backed up with it).
/// API keys are not settings: the file only names the environment variable that holds one.
/// </summary>
public sealed partial class AppSettings
{
    /// <summary>IANA or Windows time zone name. Null means this computer's.</summary>
    public string? TimeZone { get; set; }
    /// <summary>Where the archive is kept. Null means the default folder in <see cref="DefaultFolder"/>.</summary>
    public string? ArchiveFolder { get; set; }
    /// <summary>A folder to treat as the watch, for a watch that is mounted somewhere unusual. Null means look for it.</summary>
    public string? WatchFolder { get; set; }
    /// <summary>The archive of the retired Electron app, for "Import my archive". Null means look in Google Drive.</summary>
    public string? OldArchiveFolder { get; set; }
    public AiSettings? Ai { get; set; }
    public bool BackupEnabled { get; set; }
    /// <summary>The Google Drive (or any other) folder backups go to; a "HealthMonitor Backup" folder is made in it.</summary>
    public string? BackupFolder { get; set; }
    /// <summary>Name of the environment variable holding the Hevy API key, for people who do not want the key saved on disk.</summary>
    public string? HevyKeyRef { get; set; }
    /// <summary>A folder watched for Hevy CSV exports.</summary>
    public string? HevyCsvFolder { get; set; }
    /// <summary>"dark", "light" or "system".</summary>
    public string Theme { get; set; } = "dark";
    /// <summary>Show energy in kilojoules on the Food tab, as South African labels do. It is always stored in kcal.</summary>
    public bool Kilojoules { get; set; }
    /// <summary>Closing the window keeps the app running in the menu bar or tray.</summary>
    public bool KeepRunning { get; set; }

    [JsonIgnore] public TimeZoneInfo Zone => TimeZone is { } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var found) ? found : TimeZoneInfo.Local;

    /// <summary>The archive folder in use: the chosen one, else the default.</summary>
    [JsonIgnore] public string ArchiveRoot => ArchiveFolder is { Length: > 0 } chosen ? chosen : Path.Combine(DefaultFolder, "archive");

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HealthMonitor.Desktop");
    private const string FileName = "settings.json";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>
    /// Reads the settings. Until some are saved, the time zone, AI service, Hevy and archive choices made in the retired
    /// Electron app are used. A damaged file is an error, not a reason to fall back to defaults and overwrite it.
    /// </summary>
    public static AppSettings Load(string? folder = null, string? oldAppFolder = null)
    {
        var file = Path.Combine(folder ?? DefaultFolder, FileName);
        if (File.Exists(file))
        {
            try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Options) ?? new AppSettings(); }
            catch (JsonException ex) { throw new InvalidDataException($"The settings file {file} is damaged ({ex.Message}). Correct it, or delete it to start again.", ex); }
        }
        return FromOldApp(oldAppFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "garmin-data"));
    }

    private static AppSettings FromOldApp(string folder)
    {
        var settings = new AppSettings();
        try
        {
            var file = Path.Combine(folder, FileName);
            if (!File.Exists(file)) return settings;
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            string? Text(JsonElement from, string name) => from.ValueKind == JsonValueKind.Object && from.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
            var root = json.RootElement;
            settings.TimeZone = Text(root, "timeZone") is { } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out _) ? id : null;
            settings.OldArchiveFolder = Text(root, "archiveRoot");
            settings.WatchFolder = Text(root, "sourceFolder");
            if (root.TryGetProperty("ai", out var ai) && Text(ai, "endpoint") is { } endpoint && Text(ai, "model") is { } model && Text(ai, "keyRef") is { } key) settings.Ai = new AiSettings(endpoint, model, key);
            if (root.TryGetProperty("hevy", out var hevy)) { settings.HevyKeyRef = Text(hevy, "keyRef"); settings.HevyCsvFolder = Text(hevy, "csvFolder"); }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { /* the old app's file is only a convenience */ }
        return settings;
    }

    public void Save(string? folder = null)
    {
        folder ??= DefaultFolder;
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, FileName);
        var temp = $"{file}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
        File.Move(temp, file, overwrite: true);
    }

    // ---- checks on what is typed in Settings. Each returns what is wrong in plain words, or null. ----

    /// <summary>Checks and tidies the AI settings. All three empty means AI is off.</summary>
    public static (AiSettings? Ai, string? Problem) CheckAi(string? endpoint, string? model, string? keyRef)
    {
        endpoint = endpoint?.Trim() ?? ""; model = model?.Trim() ?? ""; keyRef = keyRef?.Trim() ?? "";
        if (endpoint.Length + model.Length + keyRef.Length == 0) return (null, null);
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps) return (null, "The AI address must start with https://, for example https://openrouter.ai/api/v1/chat/completions");
        if (url.UserInfo.Length > 0 || url.Query.Length > 0) return (null, "The AI address must not contain a user name, password or query");
        endpoint = endpoint.TrimEnd('/');
        if (endpoint.EndsWith("/v1", StringComparison.Ordinal)) endpoint += "/chat/completions";
        if (model.Length == 0) return (null, "Choose a model");
        if (model.Any(char.IsWhiteSpace)) return (null, "The model must be its ID, without spaces, for example openai/gpt-4o-mini");
        if (url.Host == "openrouter.ai" && !model.Contains('/')) return (null, "OpenRouter model IDs look like provider/model, for example openai/gpt-4o-mini");
        return CheckKeyName(keyRef) is { } problem ? (null, problem) : (new AiSettings(endpoint, model, keyRef), null);
    }

    /// <summary>A key pasted where the variable's name belongs must never be saved.</summary>
    public static string? CheckKeyName(string name)
    {
        if (name.StartsWith("sk-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("sk_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("AIza", StringComparison.Ordinal) || name.Length > 40 || Guid.TryParse(name, out _))
            return "That looks like the key itself. Enter the NAME of the environment variable that holds it, for example OPENROUTER_API_KEY. The key was not saved.";
        return VariableName().IsMatch(name) ? null : "The key variable must be a name in capitals, digits and underscores, for example OPENROUTER_API_KEY";
    }

    /// <summary>Empty is fine (it means the default); otherwise it must be a full path to a folder that exists.</summary>
    public static string? CheckFolder(string? folder, string what) =>
        string.IsNullOrWhiteSpace(folder) ? null
        : !Path.IsPathFullyQualified(folder.Trim()) ? $"{what} must be a full path"
        : !Directory.Exists(folder.Trim()) ? $"{what} was not found: {folder.Trim()}" : null;

    [GeneratedRegex("^[A-Z_][A-Z_0-9]*$")]
    internal static partial Regex VariableName();
}
