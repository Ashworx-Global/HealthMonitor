using System.Net.Http;
using Avalonia.Media.Imaging;

namespace HealthMonitor.Desktop;

/// <summary>
/// OpenStreetMap background tiles, following its tile usage policy: an identifying User-Agent, at most
/// two downloads at a time, only tiles being viewed, and a disk cache. UI thread only, except downloads.
/// </summary>
public sealed class MapTiles
{
    public readonly record struct Key(int Zoom, int X, int Y);

    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim Downloads = new(2);
    private static readonly TimeSpan CacheFor = TimeSpan.FromDays(30), RetryAfter = TimeSpan.FromSeconds(30);
    private static readonly string CacheRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HealthMonitor.Desktop", "tiles");
    private const int MaxInMemory = 300;

    private readonly Dictionary<Key, Bitmap> _ready = [];
    private readonly Queue<Key> _order = new();
    private readonly HashSet<Key> _loading = [];
    private readonly Dictionary<Key, DateTime> _failed = [];

    /// <summary>Raised on the UI thread when a tile arrives or fails.</summary>
    public event Action? Changed;
    public bool Unavailable => _ready.Count == 0 && _failed.Count > 0;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ActivityRouteMap/1.0");
        return client;
    }

    public Bitmap? Peek(Key key) => _ready.GetValueOrDefault(key);

    /// <summary>The tile if it is loaded; otherwise starts loading it. <paramref name="wanted"/> lets a queued tile that scrolled away be skipped.</summary>
    public Bitmap? Get(Key key, Func<Key, bool> wanted)
    {
        if (_ready.TryGetValue(key, out var bitmap)) return bitmap;
        if (_failed.TryGetValue(key, out var at) && DateTime.UtcNow - at < RetryAfter) return null;
        if (_loading.Add(key)) _ = LoadAsync(key, wanted);
        return null;
    }

    private async Task LoadAsync(Key key, Func<Key, bool> wanted)
    {
        try
        {
            await Downloads.WaitAsync();
            Bitmap? bitmap;
            try
            {
                if (!wanted(key)) return;
                bitmap = await Task.Run(() => FetchAsync(key));
            }
            finally { Downloads.Release(); }
            _failed.Remove(key);
            _ready[key] = bitmap;
            _order.Enqueue(key);
            if (_order.Count > MaxInMemory) _ready.Remove(_order.Dequeue());
        }
        catch (Exception) { _failed[key] = DateTime.UtcNow; } // offline or refused: the route is still drawn without it
        finally { _loading.Remove(key); Changed?.Invoke(); }
    }

    private static async Task<Bitmap> FetchAsync(Key key)
    {
        var path = Path.Combine(CacheRoot, $"{key.Zoom}", $"{key.X}", $"{key.Y}.png");
        var cached = File.Exists(path);
        if (cached && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < CacheFor)
        {
            try { return new Bitmap(path); } catch (Exception) { cached = false; } // damaged file: download it again
        }
        try
        {
            var bytes = await Http.GetByteArrayAsync($"https://tile.openstreetmap.org/{key.Zoom}/{key.X}/{key.Y}.png");
            var bitmap = new Bitmap(new MemoryStream(bytes));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, bytes);
            }
            catch (IOException) { } // a full or read-only disk only costs the cache
            return bitmap;
        }
        catch (Exception) when (cached) { return new Bitmap(path); } // an old map beats none
    }
}
