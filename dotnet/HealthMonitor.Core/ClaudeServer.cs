using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HealthMonitor.Core;

/// <summary>
/// Lets Claude Desktop read daily totals and save commentary, as a Model Context Protocol server over standard input and
/// output. Claude sees the same daily totals the AI commentary uses: never GPS, watch files, device details or keys.
/// </summary>
public static class ClaudeServer
{
    /// <summary>Starts the app as this server instead of opening its window.</summary>
    public const string Argument = "--claude-server";
    /// <summary>Protocol versions this server speaks, newest first.</summary>
    private static readonly string[] Protocols = ["2025-06-18", "2025-03-26", "2024-11-05"];
    private const int MaxDays = 31;

    private const string Tools = """
    [
      {"name":"list_days","title":"List archived days","description":"List the days in the HealthMonitor archive, newest first. Call this first to see which days have data.",
       "inputSchema":{"type":"object","properties":{"from":DAY,"to":DAY},"additionalProperties":false},
       "annotations":{"readOnlyHint":true,"openWorldHint":false}},
      {"name":"get_days","title":"Read daily health aggregates","description":"Read daily aggregates (steps, heart rate, stress, intensity minutes, activity totals) for up to 31 days, oldest first. A missing metric means it was not recorded; it is not zero. Never infer sleep duration or a diagnosis from this data.",
       "inputSchema":{"type":"object","properties":{"from":DAY,"to":DAY},"required":["from","to"],"additionalProperties":false},
       "annotations":{"readOnlyHint":true,"openWorldHint":false}},
      {"name":"save_commentary","title":"Save commentary to a day","description":"Save AI commentary into one day's HealthMonitor summary, replacing any AI commentary already there. Use only when the user asks for it to be saved. Write cautious, non-medical prose of at most 1200 characters with NO digits (say \"higher\", \"fewer\", \"steady\"). List in `dates` the days it relies on: the day itself or the seven archived days before it.",
       "inputSchema":{"type":"object","properties":{"day":DAY,"commentary":{"type":"string","maxLength":1200},"dates":{"type":"array","items":DAY,"minItems":1}},"required":["day","commentary","dates"],"additionalProperties":false},
       "annotations":{"readOnlyHint":false,"destructiveHint":true,"idempotentHint":true,"openWorldHint":false}}
    ]
    """;

    private static JsonArray ToolList() => JsonNode.Parse(Tools.Replace("DAY", """{"type":"string","pattern":"^\\d{4}-\\d{2}-\\d{2}$","description":"Day as YYYY-MM-DD"}"""))!.AsArray();

    /// <summary>Answers one request per line until the input ends. The archive folder is looked up each time, so a change in Settings needs no reinstall.</summary>
    public static async Task RunAsync(TextReader input, TextWriter output, Func<ArchiveStore> archive, string version)
    {
        while (await input.ReadLineAsync() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (await AnswerAsync(line, archive, version) is not { } answer) continue;
            await output.WriteLineAsync(answer.ToJsonString());
            await output.FlushAsync();
        }
    }

    /// <summary>The reply to one JSON-RPC message, or null when none is wanted (a notification).</summary>
    public static async Task<JsonObject?> AnswerAsync(string line, Func<ArchiveStore> archive, string version)
    {
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(line); } catch (JsonException) { return Error(null, -32700, "Parse error"); }
        if (parsed is not JsonObject request) return Error(null, -32600, "Invalid request");
        if (request["id"]?.DeepClone() is not { } id) return null;
        if (Text(request["method"]) is not { } method) return Error(id, -32600, "Invalid request");
        var parameters = request["params"] as JsonObject ?? [];
        switch (method)
        {
            case "initialize":
                var asked = Text(parameters["protocolVersion"]);
                return Reply(id, new JsonObject
                {
                    ["protocolVersion"] = asked is not null && Protocols.Contains(asked) ? asked : Protocols[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "healthmonitor", ["title"] = "Health Monitor", ["version"] = version },
                });
            case "ping": return Reply(id, new JsonObject());
            case "tools/list": return Reply(id, new JsonObject { ["tools"] = ToolList() });
            case "tools/call":
                var name = Text(parameters["name"]);
                if (!ToolList().Any(t => Text(t!["name"]) == name)) return Error(id, -32602, $"Unknown tool: {name}");
                static JsonObject Content(string text) => new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) };
                // A tool's failure goes back as a result, so Claude can read the reason and correct itself.
                try { return Reply(id, Content(JsonSerializer.Serialize(await CallAsync(name!, parameters["arguments"] as JsonObject ?? [], archive()), AiClient.JsonOptions))); }
                catch (Exception ex) { var failed = Content(ex.Message); failed["isError"] = true; return Reply(id, failed); }
            default: return Error(id, -32601, $"Method not found: {method}");
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static JsonObject Reply(JsonNode id, JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
    private static JsonObject Error(JsonNode? id, int code, string message) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    private static DateOnly? Day(JsonObject arguments, string name) =>
        arguments[name] is not { } value ? null
        : DateOnly.TryParseExact(Text(value), "yyyy-MM-dd", out var day) ? day : throw new ArgumentException($"{name} must be a day as YYYY-MM-DD");

    private static async Task<object> CallAsync(string tool, JsonObject arguments, ArchiveStore archive)
    {
        if (!Directory.Exists(archive.ArchiveRoot)) throw new DirectoryNotFoundException("The HealthMonitor archive folder is not available. Open HealthMonitor once, or check the folder in its Settings.");
        DateOnly? from = Day(arguments, "from"), to = Day(arguments, "to");
        var days = archive.ListDays().Where(d => (from is null || d >= from) && (to is null || d <= to)).ToList();
        if (tool == "list_days") return new { count = days.Count, days = days.Select(d => d.ToString("yyyy-MM-dd")) };
        if (tool == "get_days")
        {
            if (from is null || to is null) throw new ArgumentException("from and to are required");
            if (days.Count > MaxDays) throw new ArgumentException($"That range has {days.Count} days; ask for at most {MaxDays} at a time");
            var found = new List<object>();
            foreach (var d in days.Order()) found.Add(DayInsights.SafeDay(await archive.LoadOrCreateAsync(d)));
            return new { days = found };
        }
        if (Day(arguments, "day") is not { } day || !days.Contains(day)) throw new ArgumentException("There is no archived data for that day");
        var known = days.Where(d => d <= day).Take(8).Select(d => d.ToString("yyyy-MM-dd")).ToHashSet();
        var cited = (arguments["dates"] as JsonArray)?.Select(d => Text(d) ?? "").ToList() ?? [];
        var check = DayInsights.CheckCommentary(Text(arguments["commentary"]) ?? "", cited, known);
        if (check.Text is null) throw new ArgumentException(check.Problem);
        await archive.RefreshSummaryAsync(day, check.Text);
        return new { saved = day.ToString("yyyy-MM-dd") };
    }

    /// <summary>
    /// Writes the extension that Claude Desktop installs. It holds a few lines for the Node runtime Claude Desktop brings
    /// along, which start the installed app at <paramref name="program"/>; so it keeps working when the app updates itself.
    /// </summary>
    public static string BuildExtension(string folder, string program, string version)
    {
        var manifest = new JsonObject
        {
            ["manifest_version"] = "0.3", ["name"] = "healthmonitor", ["display_name"] = "Health Monitor", ["version"] = version.Split('+')[0],
            ["description"] = "Lets Claude read your Health Monitor daily totals and save commentary you ask for.",
            ["long_description"] = "Claude sees daily totals and averages only: steps, heart rate, stress, intensity minutes and activity totals. Watch files, GPS routes, device details and API keys are never shared.",
            ["author"] = new JsonObject { ["name"] = "Health Monitor" },
            ["server"] = new JsonObject
            {
                ["type"] = "node", ["entry_point"] = "server/index.js",
                ["mcp_config"] = new JsonObject { ["command"] = "node", ["args"] = new JsonArray("${__dirname}/server/index.js"), ["env"] = new JsonObject() },
            },
            ["tools"] = new JsonArray([.. ToolList().Select(t => new JsonObject { ["name"] = Text(t!["name"]), ["description"] = Text(t["description"]) })]),
            ["compatibility"] = new JsonObject { ["platforms"] = new JsonArray("darwin", "win32", "linux") },
        };
        var launcher = $$"""
            const { spawn } = require('node:child_process')
            const program = {{JsonSerializer.Serialize(program)}}
            // Standard input and output carry the protocol, so the app gets them directly.
            const app = spawn(program, ['{{Argument}}'], { stdio: 'inherit', windowsHide: true })
            app.on('error', error => { console.error(`Health Monitor could not be started at ${program}: ${error.message}. Add it to Claude Desktop again from its Settings.`); process.exit(1) })
            app.on('exit', code => process.exit(code ?? 1))
            for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => app.kill(signal))
            """;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "HealthMonitor.mcpb");
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            foreach (var (name, text) in new[] { ("manifest.json", manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true })), ("server/index.js", launcher) })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        File.Move(temp, path, overwrite: true);
        return path;
    }
}
