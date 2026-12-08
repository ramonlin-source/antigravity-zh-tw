using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AntigravityZhUpdater;

public sealed class DictionaryStore
{
    public const int MaximumBytes = 10 * 1024 * 1024;
    public string Path { get; }
    public DictionaryStore(string path) => Path = path;
    public Dictionary<string, string> Load() {
        if (!File.Exists(Path)) return new();
        if (new FileInfo(Path).Length > MaximumBytes) throw new InvalidDataException("本機字典超過大小上限。");
        return Parse(File.ReadAllBytes(Path));
    }
    public static Dictionary<string, string> Parse(byte[] bytes)
    {
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("字典超過 10 MB。");
        // Handle UTF-8 BOM from Windows editors.
        ReadOnlySpan<byte> span = bytes;
        if (span.StartsWith(new byte[] { 239, 187, 191 })) span = span[3..];
        using var doc = JsonDocument.Parse(span.ToArray());
        var value = doc.RootElement;
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("translations", out var table) && table.ValueKind == JsonValueKind.Object) value = table;
        if (value.ValueKind != JsonValueKind.Object && value.ValueKind != JsonValueKind.Array) throw new InvalidDataException("字典必須是 JSON 物件或英中配對陣列。");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string key, string translated)
        {
            if (key.Length == 0 || key.Length > 8192 || translated.Length > 8192 || result.Count >= 50000) throw new InvalidDataException("字典項目超過大小限制。");
            var a = Regex.Matches(key, @"\{\{\d+\}\}").Select(m => m.Value).Order().ToArray();
            var b = Regex.Matches(translated, @"\{\{\d+\}\}").Select(m => m.Value).Order().ToArray();
            if (!a.SequenceEqual(b) || a.Length > 32) throw new InvalidDataException($"字典插入值不一致：{key[..Math.Min(key.Length, 60)]}");
            result[key] = translated;
        }
        if (value.ValueKind == JsonValueKind.Object)
            foreach (var p in value.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.String) throw new InvalidDataException("字典的值必須是文字。");
                Add(p.Name, p.Value.GetString()!);
            }
        else
            foreach (var pair in value.EnumerateArray())
            {
                if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2 || pair[0].ValueKind != JsonValueKind.String || pair[1].ValueKind != JsonValueKind.String)
                    throw new InvalidDataException("字典配對格式不正確。");
                Add(pair[0].GetString()!, pair[1].GetString()!);
            }
        if (result.Count == 0) throw new InvalidDataException("字典沒有任何項目。");
        return result;
    }
    public void Save(Dictionary<string, string> values)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(values, new JsonSerializerOptions { WriteIndented = true });
        _ = Parse(bytes); AtomicFiles.Write(Path, bytes);
    }
    public int Import(string path)
    {
        byte[] bytes;
        if (System.IO.Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            var candidates = zip.Entries.Where(e => System.IO.Path.GetFileName(e.FullName) is "dictionary.zh-TW.json" or "dictionary.json").ToArray();
            if (candidates.Length != 1 || candidates[0].Length > MaximumBytes) throw new InvalidDataException("ZIP 中必須有一份 dictionary.zh-TW.json 或 dictionary.json，且不超過 10 MB。");
            using var stream = candidates[0].Open(); bytes = ReadBounded(stream, MaximumBytes);
        }
        else
        {
            if (new FileInfo(path).Length > MaximumBytes) throw new InvalidDataException("字典檔案過大。");
            bytes = File.ReadAllBytes(path);
        }
        var imported = Parse(bytes);
        Dictionary<string, string> data;
        try { data = Load(); }
        catch (Exception e) when (e is JsonException or InvalidDataException) {
            if (File.Exists(Path)) File.Move(Path, Path + ".invalid-" + Guid.NewGuid().ToString("N") + ".json");
            data = new();
        }
        foreach (var pair in imported) data[pair.Key] = pair.Value;
        Save(data); return data.Count;
    }
    public int RecoverLegacy(string utils)
    {
        if (utils.Length > 24 * 1024 * 1024) return 0;
        var matches = Regex.Matches(utils, "executeJavaScriptInIsolatedWorld\\(\\s*1002\\s*,\\s*\\[\\s*\\{\\s*code\\s*:\\s*(\"(?:\\\\.|[^\"\\\\])*\")", RegexOptions.Singleline, TimeSpan.FromSeconds(2));
        foreach (Match match in matches)
        {
            try
            {
                var script = JsonSerializer.Deserialize<string>(match.Groups[1].Value)!;
                var marker = Regex.Match(script, @"const\s+dictionary\s*=\s*new\s+Map\(", RegexOptions.None, TimeSpan.FromSeconds(1));
                if (!marker.Success) continue;
                var tail = Encoding.UTF8.GetBytes(script[(marker.Index + marker.Length)..].TrimStart());
                var reader = new Utf8JsonReader(tail);
                using var doc = JsonDocument.ParseValue(ref reader);
                var data = Parse(Encoding.UTF8.GetBytes(doc.RootElement.GetRawText()));
                if (data.Count > Load().Count) { Save(data); return data.Count; }
            }
            catch (Exception e) when (e is JsonException or InvalidDataException or ArgumentException) { }
        }
        return 0;
    }
    public static byte[] ReadBounded(Stream input, int limit)
    {
        using var output = new MemoryStream(); var buffer = new byte[65536]; int n;
        while ((n = input.Read(buffer)) > 0) { if (output.Length + n > limit) throw new InvalidDataException("下載或檔案超過大小上限。"); output.Write(buffer, 0, n); }
        return output.ToArray();
    }
}

public static class AtomicFiles
{
    public static void Write(string path, byte[] bytes)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, bytes); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
