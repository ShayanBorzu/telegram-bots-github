using System.Text.Encodings.Web;
using System.Text.Json;
using PostMap = System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, System.DateTime>>;

/// <summary>Remembers which posts were already sent, in a small JSON file.</summary>
public class JsonPostStore
{
    private const int MaxPerSource = 500; // keeps the file small

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping // keeps Persian URLs readable
    };

    private readonly string _path;
    private readonly object _lock = new();
    private readonly PostMap _data;

    public JsonPostStore(string path)
    {
        _path = path;
        _data = Load();
    }

    public bool HasSource(string source)
    {
        lock (_lock) return _data.TryGetValue(source, out var d) && d.Count > 0;
    }

    public bool Seen(string source, string url)
    {
        lock (_lock) return _data.TryGetValue(source, out var d) && d.ContainsKey(Key(url));
    }

    public void Mark(string source, string url) => MarkMany(source, new[] { url });

    public void MarkMany(string source, IEnumerable<string> urls)
    {
        lock (_lock)
        {
            if (!_data.TryGetValue(source, out var d))
                _data[source] = d = new Dictionary<string, DateTime>();

            var now = DateTime.UtcNow;
            foreach (var u in urls) d.TryAdd(Key(u), now);

            if (d.Count > MaxPerSource)
            {
                var oldest = d.OrderBy(kv => kv.Value).Take(d.Count - MaxPerSource).Select(kv => kv.Key).ToList();
                foreach (var k in oldest) d.Remove(k);
            }
            Save();
        }
    }

    // /Home/NewsPost/5 and /home/newspost/5/ are the same post
    private static string Key(string url) => url.Trim().TrimEnd('/').ToLowerInvariant();

    private PostMap Load()
    {
        if (!File.Exists(_path)) return new();
        try
        {
            return JsonSerializer.Deserialize<PostMap>(File.ReadAllText(_path), Json) ?? new();
        }
        catch (JsonException)
        {
            File.Move(_path, _path + ".corrupt", overwrite: true); // keep it for inspection
            return new();
        }
    }

    // Write to a temp file, then swap, so a crash mid-write can't corrupt the data
    private void Save()
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_data, Json));
        File.Move(tmp, _path, overwrite: true);
    }
}
