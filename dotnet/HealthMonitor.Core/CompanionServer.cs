using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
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

/// <summary>A pairing in progress: the one-time code shown on the computer and when it stops working.</summary>
public sealed record PairingInfo(string Code, DateTimeOffset ExpiresAt);

/// <summary>A phone that has paired with this computer. The token itself is never kept, only its hash.</summary>
public sealed record PairedDevice(string Id, string Name, DateTimeOffset PairedAt, DateTimeOffset? LastSeen);

/// <summary>An address of this computer on a real network, which a phone could use to reach it.</summary>
public sealed record LanInterface(string Name, IPAddress Address, IPAddress Mask);

/// <summary>
/// Local-network receiver for the Android companion app. Equivalent of src/main/companion/server.ts: a phone pairs
/// once with a six-digit code shown on this computer and is then given its own token. Every other request must carry
/// that token. Only a hash of each token is stored, and the state lives next to the archive, not in it, so a mirrored
/// archive folder never contains anything that could be used to impersonate a phone.
/// Routes that only paired phones may call are added with <see cref="MapPost"/> and <see cref="MapGet"/>; see <see cref="PhoneSync"/>.
/// </summary>
public sealed class CompanionServer : IDisposable
{
    public const int DefaultPort = 47321, DiscoveryPort = 47322;
    public const string DiscoveryMessage = "HEALTHMONITOR_DISCOVER_V1";
    private const int MaxAttempts = 5, MaxBody = 2 * 1024 * 1024;
    private static readonly TimeSpan PairingWindow = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private sealed class StoredDevice { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string TokenHash { get; set; } = ""; public DateTimeOffset PairedAt { get; set; } public DateTimeOffset? LastSeen { get; set; } }
    private sealed class State { public string ServerId { get; set; } = Guid.NewGuid().ToString(); public List<StoredDevice> Devices { get; set; } = []; }
    /// <summary>Thrown by a route handler to answer the phone with this status and message.</summary>
    public sealed class HttpError(int status, string message) : Exception(message) { public int Status { get; } = status; }
    private sealed class Pairing { public required string Code { get; init; } public required DateTimeOffset Expires { get; init; } public int Attempts; }

    private readonly ArchiveStore _archive;
    private readonly string _stateFile;
    private readonly int _discoveryPort;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly Dictionary<string, Func<PairedDevice, JsonElement, Task<object>>> _routes = [];
    private readonly Dictionary<string, Func<PairedDevice, Task<object>>> _getRoutes = [];
    private HttpListener? _listener;
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private State? _state;
    private Pairing? _pairing;

    /// <param name="stateFile">Where paired phones are remembered. By default beside the archive folder, not inside it.</param>
    /// <param name="discoveryPort">UDP port phones shout on to find this computer; 0 turns discovery off.</param>
    public CompanionServer(ArchiveStore archive, int port = DefaultPort, string? stateFile = null, int discoveryPort = DiscoveryPort, TimeProvider? time = null)
    {
        _archive = archive; Port = port; _discoveryPort = discoveryPort; _time = time ?? TimeProvider.System;
        _stateFile = stateFile ?? Path.Combine(Path.GetDirectoryName(archive.ArchiveRoot.TrimEnd(Path.DirectorySeparatorChar)) ?? archive.ArchiveRoot, "companion.json");
    }

    public int Port { get; }
    /// <summary>The phone app to offer paired phones, if this install bundles one. Looked up on each request, so a new version appears without a restart.</summary>
    public Func<BundledApk?>? ApkProvider { get; set; }
    public string ComputerName => Environment.MachineName;
    /// <summary>Raised (from a background thread) when a phone pairs or is removed, so a screen showing the list can refresh.</summary>
    public event Action? Changed;

    /// <summary>Adds a route that only paired phones can POST to. The handler gets the phone and the JSON body, and returns the reply.</summary>
    public void MapPost(string path, Func<PairedDevice, JsonElement, Task<object>> handler) => _routes[path] = handler;

    /// <summary>Adds a route that only paired phones can GET.</summary>
    public void MapGet(string path, Func<PairedDevice, Task<object>> handler) => _getRoutes[path] = handler;

    /// <summary>Raised when a paired phone has sent something that changed the archive, so open screens can refresh.</summary>
    public event Action? DataReceived;
    internal void NotifyDataReceived() => DataReceived?.Invoke();

    // ---- state ----

    private State Load()
    {
        lock (_gate)
        {
            if (_state is not null) return _state;
            try { _state = JsonSerializer.Deserialize<State>(File.ReadAllText(_stateFile), JsonOpts); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _state = null; }
            if (_state is null) { _state = new State(); Save(); }
            return _state;
        }
    }

    private void Save()
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
            var temp = $"{_stateFile}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_state));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp, _stateFile, overwrite: true);
        }
    }

    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    private static PairedDevice Public(StoredDevice d) => new(d.Id, d.Name, d.PairedAt, d.LastSeen);

    public string ServerId => Load().ServerId;
    public IReadOnlyList<PairedDevice> Devices { get { lock (_gate) return Load().Devices.Select(Public).ToList(); } }

    // ---- pairing ----

    /// <summary>The code currently on offer, or null when none is or it has run out.</summary>
    public PairingInfo? ActivePairing
    {
        get { lock (_gate) return _pairing is { } p && p.Expires > _time.GetUtcNow() ? new PairingInfo(p.Code, p.Expires) : null; }
    }

    /// <summary>Starts a pairing: a new random code that is good for five minutes and five wrong guesses.</summary>
    public PairingInfo StartPairing()
    {
        lock (_gate)
        {
            _pairing = new Pairing { Code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6"), Expires = _time.GetUtcNow() + PairingWindow };
            return new PairingInfo(_pairing.Code, _pairing.Expires);
        }
    }

    public void CancelPairing() { lock (_gate) _pairing = null; Changed?.Invoke(); }

    public bool RemoveDevice(string id)
    {
        bool removed;
        lock (_gate) { removed = Load().Devices.RemoveAll(d => d.Id == id) > 0; if (removed) Save(); }
        if (removed) Changed?.Invoke();
        return removed;
    }

    private object Pair(JsonElement body)
    {
        var code = body.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        var name = body.TryGetProperty("deviceName", out var n) && n.ValueKind == JsonValueKind.String && n.GetString()?.Trim() is { Length: > 0 } given ? (given.Length > 60 ? given[..60] : given) : "Android phone";
        string token; StoredDevice device; string serverId;
        lock (_gate)
        {
            var pairing = _pairing;
            if (pairing is null || pairing.Expires <= _time.GetUtcNow()) throw new HttpError(403, "No pairing in progress. Click \"Pair a phone\" in Health Monitor settings first.");
            var right = code is { Length: 6 } && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(pairing.Code));
            if (!right)
            {
                if (++pairing.Attempts >= MaxAttempts) { _pairing = null; throw new HttpError(403, "Too many wrong codes. Start pairing again on the computer."); }
                throw new HttpError(403, "That code is not right. Check the code shown on the computer.");
            }
            _pairing = null; // a code works once
            token = Base64Url(RandomNumberGenerator.GetBytes(32));
            device = new StoredDevice { Id = Guid.NewGuid().ToString(), Name = name, TokenHash = HashToken(token), PairedAt = _time.GetUtcNow() };
            var state = Load(); state.Devices.Add(device); Save(); serverId = state.ServerId;
        }
        Changed?.Invoke();
        return new { deviceId = device.Id, token, serverId, name = ComputerName };
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private PairedDevice Authenticate(HttpListenerRequest request)
    {
        var header = request.Headers["Authorization"] ?? "";
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal) || header.Length < 27 || header.Length > 107) throw new HttpError(401, "Not paired");
        var hash = Encoding.UTF8.GetBytes(HashToken(header[7..]));
        lock (_gate)
        {
            var device = Load().Devices.FirstOrDefault(d => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(d.TokenHash), hash))
                ?? throw new HttpError(401, "This phone is no longer paired. Pair it again from Health Monitor settings.");
            if (device.LastSeen is not { } seen || _time.GetUtcNow() - seen > TimeSpan.FromMinutes(1)) { device.LastSeen = _time.GetUtcNow(); Save(); }
            return Public(device);
        }
    }

    // ---- listening ----

    /// <summary>Starts answering phones. Throws if the port is taken, which the caller shows as "phone sync unavailable".</summary>
    public void Start()
    {
        Load();
        _cts = new CancellationTokenSource();
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://+:{Port}/");
        listener.Start();
        _listener = listener;
        _ = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
        StartDiscovery(_cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _udp?.Close(); } catch (SocketException) { }
        _udp = null;
        if (_listener is { IsListening: true }) _listener.Stop();
        lock (_gate) _pairing = null;
    }

    public void Dispose() => Stop();

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); }
            catch (Exception) when (ct.IsCancellationRequested || !listener.IsListening) { return; }
            _ = Task.Run(() => HandleAsync(ctx), ct);
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath ?? "/";
            var method = ctx.Request.HttpMethod;
            if (method == "GET" && path == "/v1/hello")
            {
                await WriteJsonAsync(ctx.Response, 200, new { app = "HealthMonitor", serverId = ServerId, name = ComputerName, pairing = ActivePairing is not null });
                return;
            }
            if (method == "POST" && path == "/v1/pair")
            {
                using var body = await ReadJsonAsync(ctx.Request);
                await WriteJsonAsync(ctx.Response, 200, Pair(body.RootElement));
                return;
            }
            var device = Authenticate(ctx.Request);
            if (method == "GET" && path == "/v1/status") { await WriteJsonAsync(ctx.Response, 200, new { ok = true, name = ComputerName, deviceName = device.Name, update = ApkProvider?.Invoke() is { } apk ? new { sha256 = apk.Sha256, size = apk.Size, pushedAt = apk.BuiltAt, versionCode = apk.VersionCode, versionName = apk.VersionName } : (object?)null }); return; }
            if (method == "GET" && path == "/v1/update/apk")
            {
                var apk = ApkProvider?.Invoke() ?? throw new HttpError(404, "No update has been pushed");
                await StreamFileAsync(ctx.Response, apk.Path, "application/vnd.android.package-archive");
                return;
            }
            if (method == "POST" && path == "/v1/sync")
            {
                using var body = await ReadJsonAsync(ctx.Request);
                var entries = body.RootElement.Deserialize<List<CompanionSyncRequest>>(JsonOpts) ?? throw new HttpError(400, "Expected a JSON array of sync entries");
                var results = new List<object>();
                foreach (var entry in entries)
                {
                    var day = DateOnly.FromDateTime(entry.LoggedAt.UtcDateTime);
                    await _archive.AddCompanionEntryAsync(day, new CompanionEntry { Id = entry.Id, Kind = entry.Kind, LoggedAt = entry.LoggedAt, Title = entry.Title, Notes = entry.Notes, Device = entry.Device ?? device.Name });
                    results.Add(new { id = entry.Id, status = "ok" });
                }
                await WriteJsonAsync(ctx.Response, 200, new { results });
                return;
            }
            if (method == "POST" && _routes.TryGetValue(path, out var handler))
            {
                using var body = await ReadJsonAsync(ctx.Request);
                await WriteJsonAsync(ctx.Response, 200, await handler(device, body.RootElement));
                return;
            }
            if (method == "GET" && _getRoutes.TryGetValue(path, out var getHandler)) { await WriteJsonAsync(ctx.Response, 200, await getHandler(device)); return; }
            throw new HttpError(404, "Not found");
        }
        catch (HttpError error) { await TryWriteAsync(ctx.Response, error.Status, new { error = error.Message }); }
        catch (JsonException) { await TryWriteAsync(ctx.Response, 400, new { error = "Malformed JSON" }); }
        catch (Exception) { await TryWriteAsync(ctx.Response, 500, new { error = "Health Monitor could not process the request" }); }
    }

    private static async Task StreamFileAsync(HttpListenerResponse response, string path, string contentType)
    {
        FileStream file;
        try { file = File.OpenRead(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new HttpError(404, "The phone app file is missing"); }
        using (file)
        {
            response.StatusCode = 200;
            response.ContentType = contentType;
            response.ContentLength64 = file.Length;
            response.Headers["Cache-Control"] = "no-store";
            await file.CopyToAsync(response.OutputStream);
            response.OutputStream.Close();
        }
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpListenerRequest request)
    {
        if (request.ContentType is not { } type || !type.StartsWith("application/json", StringComparison.OrdinalIgnoreCase)) throw new HttpError(415, "Send JSON");
        if (request.ContentLength64 > MaxBody) throw new HttpError(413, "Request too large");
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.InputStream.ReadAsync(chunk)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBody) throw new HttpError(413, "Request too large");
        }
        return JsonDocument.Parse(buffer.ToArray());
    }

    private static async Task TryWriteAsync(HttpListenerResponse response, int status, object body)
    {
        try { await WriteJsonAsync(response, status, body); } catch (Exception) { /* the phone went away */ }
    }

    private static async Task WriteJsonAsync(HttpListenerResponse response, int status, object body)
    {
        response.StatusCode = status;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers["Cache-Control"] = "no-store";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body);
        await response.OutputStream.WriteAsync(bytes);
        response.OutputStream.Close();
    }

    // ---- finding this computer from the phone ----

    private static readonly System.Text.RegularExpressions.Regex VirtualAdapter = new(@"veth|docker|br-|vmnet|vboxnet|virbr|(^|[^a-z])tun\d|(^|[^a-z])tap\d|utun|wireguard|^wg\d|tailscale|zerotier|(^|[^a-z])zt\d|hyper-v|vethernet", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static bool IsHomeRange(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    /// <summary>
    /// This computer's IPv4 addresses on real networks, best first: Wi-Fi or Ethernet before VPNs and container bridges,
    /// and ordinary home or office ranges before anything else, so the address shown to you is one a phone can reach.
    /// </summary>
    public static List<LanInterface> LanInterfaces()
    {
        var found = new List<LanInterface>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var a in nic.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && a.IPv4Mask is not null) found.Add(new LanInterface(nic.Name, a.Address, a.IPv4Mask));
            }
        }
        catch (NetworkInformationException) { }
        int Score(LanInterface i) => (IsHomeRange(i.Address) ? 2 : 0) + (VirtualAdapter.IsMatch(i.Name) ? 0 : 1);
        return found.OrderByDescending(Score).ToList();
    }

    public static IReadOnlyList<string> LanAddresses() => LanInterfaces().Select(i => i.Address.ToString()).ToList();

    /// <summary>Is <paramref name="ip"/> on the same subnet as this interface?</summary>
    public static bool SameSubnet(IPAddress ip, LanInterface candidate)
    {
        var (a, b, m) = (ip.GetAddressBytes(), candidate.Address.GetAddressBytes(), candidate.Mask.GetAddressBytes());
        if (a.Length != 4 || b.Length != 4 || m.Length != 4) return false;
        for (var i = 0; i < 4; i++) if ((a[i] & m[i]) != (b[i] & m[i])) return false;
        return true;
    }

    private void StartDiscovery(CancellationToken ct)
    {
        if (_discoveryPort <= 0) return;
        try
        {
            var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, _discoveryPort));
            _udp = udp;
            _ = Task.Run(() => DiscoveryLoopAsync(udp, ct));
        }
        catch (SocketException) { /* discovery is a convenience: a phone can still be given the address by hand */ }
    }

    private async Task DiscoveryLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult received;
            try { received = await udp.ReceiveAsync(ct); }
            catch (Exception) { return; }
            if (Encoding.UTF8.GetString(received.Buffer).Trim() != DiscoveryMessage) continue;
            var reply = JsonSerializer.SerializeToUtf8Bytes(new { app = "HealthMonitor", serverId = ServerId, name = ComputerName, port = Port });
            try
            {
                // Answer from the interface on the phone's own subnet; with a VPN or container network up, the default
                // route can pick an address the phone can never reach even though the computer is right there on the Wi-Fi.
                var match = LanInterfaces().FirstOrDefault(i => SameSubnet(received.RemoteEndPoint.Address, i));
                if (match is null) await udp.SendAsync(reply, received.RemoteEndPoint, ct);
                else { using var from = new UdpClient(new IPEndPoint(match.Address, 0)); await from.SendAsync(reply, received.RemoteEndPoint, ct); }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
        }
    }
}
