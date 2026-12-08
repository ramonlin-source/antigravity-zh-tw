using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AntigravityZhUpdater;

public sealed class AsarArchive
{
    private readonly byte[] bytes;
    private readonly JsonObject header;
    private readonly int dataStart;
    private readonly Dictionary<string, JsonObject> entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> replacements = new(StringComparer.Ordinal);
    public const long MaximumArchiveBytes = 512L * 1024 * 1024;

    public AsarArchive(byte[] content)
    {
        bytes = content;
        if (content.Length < 16 || content.LongLength > MaximumArchiveBytes) throw new InvalidDataException("ASAR 檔案大小不合理。");
        uint sizeLength = Read(0), headerSize = Read(4), pickleSize = Read(8), jsonSize = Read(12);
        if (sizeLength != 4 || headerSize < 8 || headerSize > 16 * 1024 * 1024 || pickleSize != headerSize - 4 || jsonSize > headerSize - 8)
            throw new InvalidDataException("ASAR 標頭格式不支援。");
        dataStart = checked(8 + (int)headerSize);
        if (dataStart > bytes.Length || 16L + jsonSize > dataStart) throw new InvalidDataException("ASAR 標頭超出檔案範圍。");
        header = JsonNode.Parse(bytes.AsSpan(16, (int)jsonSize), documentOptions: new JsonDocumentOptions { MaxDepth = 256 }) as JsonObject
            ?? throw new InvalidDataException("ASAR 標頭不是 JSON 物件。");
        Walk(header, "");
        var ranges = entries.Values.Where(IsPacked).Select(e => (Offset(e), Size(e))).Where(p => p.Item2 > 0).OrderBy(p => p.Item1).ToArray();
        long end = 0;
        foreach (var (offset, size) in ranges)
        {
            if (offset < end) throw new InvalidDataException("ASAR 檔案區塊重疊。");
            end = checked(offset + size);
        }
    }

    private uint Read(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
    private static bool IsPacked(JsonObject entry) => entry["offset"] is not null && entry["unpacked"]?.GetValue<bool>() != true && entry["link"] is null;
    private static long Offset(JsonObject entry) => long.Parse(entry["offset"]!.ToString(), CultureInfo.InvariantCulture);
    private static int Size(JsonObject entry) => entry["size"]!.GetValue<int>();
    private void Walk(JsonObject tree, string prefix)
    {
        var files = tree["files"] as JsonObject ?? throw new InvalidDataException("ASAR 缺少 files。");
        foreach (var pair in files)
        {
            if (pair.Key.Contains('/') || pair.Key.Contains('\\') || pair.Key is "." or "..") throw new InvalidDataException("ASAR 檔名不合法。");
            var value = pair.Value as JsonObject ?? throw new InvalidDataException("ASAR 項目格式不合法。");
            string name = prefix + pair.Key;
            if (value["files"] is not null) Walk(value, name + "/");
            else
            {
                entries.Add(name, value);
                if (IsPacked(value))
                {
                    long offset = Offset(value); int size = Size(value);
                    if (offset < 0 || size < 0 || offset > bytes.LongLength - dataStart - size) throw new InvalidDataException("ASAR 內容超出檔案範圍。");
                }
            }
        }
    }

    public byte[] Get(string name)
    {
        if (replacements.TryGetValue(name, out var modified)) return modified.ToArray();
        if (!entries.TryGetValue(name, out var entry) || !IsPacked(entry)) throw new InvalidDataException($"找不到可讀取的封裝檔案：{name}");
        return bytes.AsSpan(checked(dataStart + (int)Offset(entry)), Size(entry)).ToArray();
    }
    public string Text(string name) => new UTF8Encoding(false, true).GetString(Get(name));
    public IReadOnlyList<string> PackedNames => entries.Where(p => IsPacked(p.Value)).Select(p => p.Key).ToArray();
    public void Replace(string name, byte[] content)
    {
        if (!entries.TryGetValue(name, out var entry) || !IsPacked(entry)) throw new InvalidDataException("不能替換未封裝或不存在的項目。");
        replacements[name] = content.ToArray();
    }

    public string AppVersion()
    {
        var package = JsonNode.Parse(Get("package.json")) as JsonObject ?? throw new InvalidDataException("缺少 package.json。");
        if (package["name"]?.GetValue<string>() != "antigravity") throw new InvalidDataException("這不是標準 Antigravity 桌面版。");
        var version = package["version"]?.GetValue<string>() ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d+\.\d+\.\d+(?:[-+][A-Za-z0-9.-]+)?$")) throw new InvalidDataException("無法識別應用程式版本。");
        return version;
    }

    public void ValidateIntegrity()
    {
        foreach (var pair in entries.Where(e => IsPacked(e.Value)))
        {
            if (pair.Value["integrity"] is not JsonObject integrity) continue;
            if (integrity["algorithm"]?.GetValue<string>() != "SHA256") throw new InvalidDataException("原檔使用尚不支援的完整性演算法。");
            var data = Get(pair.Key);
            if (integrity["hash"]?.GetValue<string>() != Hash(data)) throw new InvalidDataException($"原檔內容驗證失敗，可能仍在更新：{pair.Key}");
            int blockSize = integrity["blockSize"]?.GetValue<int>() ?? 0;
            if (blockSize < 1024 || blockSize > 64 * 1024 * 1024 || integrity["blocks"] is not JsonArray blocks) throw new InvalidDataException("原檔完整性格式不支援。");
            if (blocks.Count != (data.LongLength + blockSize - 1) / blockSize) throw new InvalidDataException("原檔完整性區塊數量不符。");
            for (int i = 0, block = 0; i < data.Length; i += blockSize, block++)
                if (blocks[block]?.GetValue<string>() != Hash(data.AsSpan(i, Math.Min(blockSize, data.Length - i)))) throw new InvalidDataException($"原檔區塊驗證失敗：{pair.Key}");
        }
    }

    public byte[] Build()
    {
        var newHeader = header.DeepClone().AsObject();
        using var body = new MemoryStream();
        foreach (var pair in entries.Where(e => IsPacked(e.Value)).OrderBy(e => Offset(e.Value)))
        {
            var node = newHeader;
            foreach (var part in pair.Key.Split('/')) node = node["files"]![part]!.AsObject();
            var data = Get(pair.Key);
            node["offset"] = body.Position.ToString(CultureInfo.InvariantCulture);
            node["size"] = data.Length;
            if (replacements.ContainsKey(pair.Key))
            {
                var old = node["integrity"] as JsonObject;
                if (old?["algorithm"] is not null && old["algorithm"]!.GetValue<string>() != "SHA256") throw new InvalidDataException("新版完整性演算法尚不支援。");
                int blockSize = old?["blockSize"]?.GetValue<int>() ?? 4 * 1024 * 1024;
                if (blockSize < 1024 || blockSize > 64 * 1024 * 1024) throw new InvalidDataException("完整性區塊大小不支援。");
                var blocks = new JsonArray();
                for (int i = 0; i < data.Length; i += blockSize) blocks.Add(Hash(data.AsSpan(i, Math.Min(blockSize, data.Length - i))));
                node["integrity"] = new JsonObject { ["algorithm"] = "SHA256", ["hash"] = Hash(data), ["blockSize"] = blockSize, ["blocks"] = blocks };
            }
            body.Write(data);
        }
        var json = Encoding.UTF8.GetBytes(newHeader.ToJsonString());
        int padding = (4 - json.Length % 4) % 4;
        using var result = new MemoryStream();
        void UInt(uint n) { Span<byte> buffer = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(buffer, n); result.Write(buffer); }
        UInt(4); UInt(checked((uint)(json.Length + padding + 8))); UInt(checked((uint)(json.Length + padding + 4))); UInt((uint)json.Length);
        result.Write(json); result.Write(new byte[padding]); body.Position = 0; body.CopyTo(result);
        if (result.Length > MaximumArchiveBytes) throw new InvalidDataException("重新封裝後超過大小上限。");
        var output = result.ToArray(); var verify = new AsarArchive(output);
        verify.ValidateIntegrity();
        if (!PackedNames.Order().SequenceEqual(verify.PackedNames.Order())) throw new InvalidDataException("重新封裝的檔案清單不一致。");
        foreach (var name in PackedNames)
            if (!Get(name).AsSpan().SequenceEqual(verify.Get(name))) throw new InvalidDataException($"內容驗證失敗：{name}");
        return output;
    }

    public static string Hash(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
