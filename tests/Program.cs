using AntigravityZhUpdater;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

const string cleanJs = """
function createWindow(url) {
    const win = {};
    const hubContents = getHubWebContents(win);
    if (!hubContents) { throw new Error('missing'); }
    hubWindows.add(win);
    return win;
}
""";
var root = Path.Combine(Path.GetTempPath(), "agzh-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
int passed = 0;
void Assert(bool condition, string label) { if (!condition) throw new Exception(label); }
void ExpectThrow(Action action, string label) { try { action(); } catch { return; } throw new Exception(label); }
async Task Test(string name, Func<Task> body) { await body(); passed++; Console.WriteLine("PASS " + name); }

byte[] Fixture(string version = "2.36.0", string? js = null)
{
    var files = new Dictionary<string, byte[]> {
        ["package.json"] = JsonSerializer.SerializeToUtf8Bytes(new { name = "antigravity", version }),
        ["dist/utils.js"] = Encoding.UTF8.GetBytes(js ?? cleanJs),
        ["dist/preload.js"] = Encoding.UTF8.GetBytes("// original preload\nconst x = '不變';"),
        ["node_modules/sample/data.bin"] = Enumerable.Range(0, 250).Select(i => (byte)i).ToArray()
    };
    var tree = new JsonObject { ["files"] = new JsonObject() }; using var body = new MemoryStream();
    foreach (var (name, data) in files)
    {
        var current = tree;
        var parts = name.Split('/');
        foreach (var part in parts[..^1]) { var children = current["files"]!.AsObject(); children[part] ??= new JsonObject { ["files"] = new JsonObject() }; current = children[part]!.AsObject(); }
        var hashes = new JsonArray();
        for (int at = 0; at < data.Length; at += 4096) hashes.Add(Convert.ToHexString(SHA256.HashData(data.AsSpan(at, Math.Min(4096, data.Length-at)))).ToLowerInvariant());
        current["files"]![parts[^1]] = new JsonObject { ["size"] = data.Length, ["offset"] = body.Position.ToString(), ["integrity"] = new JsonObject { ["algorithm"] = "SHA256", ["hash"] = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), ["blockSize"] = 4096, ["blocks"] = hashes } };
        body.Write(data);
    }
    var json = Encoding.UTF8.GetBytes(tree.ToJsonString()); int pad = (4 - json.Length % 4) % 4;
    byte[] result = new byte[16 + json.Length + pad + body.Length];
    uint[] words = [4, (uint)(json.Length + pad + 8), (uint)(json.Length + pad + 4), (uint)json.Length];
    for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(i * 4), words[i]);
    json.CopyTo(result.AsSpan(16)); body.ToArray().CopyTo(result.AsSpan(16 + json.Length + pad)); return result;
}
(string Path, string Home) Install(string id, byte[]? bytes = null, bool signed = false)
{
    var install = Path.Combine(root, id, "app"); var resource = Path.Combine(install, "resources"); Directory.CreateDirectory(resource);
    var path = Path.Combine(resource, "app.asar"); File.WriteAllBytes(path, bytes ?? Fixture());
    var exe = new byte[1024]; exe[0] = (byte)'M'; exe[1] = (byte)'Z';
    var wire = Encoding.ASCII.GetBytes("dL7pKGdnNz796PbbjQWNKmHXBZaB9tsX"); wire.CopyTo(exe, 512);
    exe[512 + wire.Length] = 1; exe[513 + wire.Length] = 8;
    for (int i = 0; i < 8; i++) exe[514 + wire.Length + i] = (byte)'0';
    if (signed) exe[518 + wire.Length] = (byte)'1'; File.WriteAllBytes(Path.Combine(install, "Antigravity.exe"), exe);
    return (path, Path.Combine(root, id, "helper-data"));
}
try
{
    await Test("ASAR roundtrip preserves every unrelated file", () => {
        var old = new AsarArchive(Fixture()); var expected = old.Get("dist/preload.js");
        old.Replace("dist/utils.js", Encoding.UTF8.GetBytes("// 中文修改\n" + cleanJs));
        var rebuilt = new AsarArchive(old.Build()); Assert(rebuilt.AppVersion() == "2.36.0", "version");
        Assert(rebuilt.Get("dist/preload.js").SequenceEqual(expected), "preload was changed");
        Assert(rebuilt.Get("node_modules/sample/data.bin").Length == 250, "binary changed"); return Task.CompletedTask;
    });
    await Test("malformed archives rejected", () => {
        ExpectThrow(() => new AsarArchive(new byte[20]), "accepted invalid header");
        var bad = Fixture(); BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(4), uint.MaxValue);
        ExpectThrow(() => new AsarArchive(bad), "accepted oversized header"); return Task.CompletedTask;
    });
    await Test("apply is backed up, idempotent, and exactly reversible", async () => {
        var (path, home) = Install("apply"); var original = File.ReadAllBytes(path); var engine = new UpdateEngine(home, _ => false);
        var result = await engine.ApplyAsync(path, false); Assert(result.State == "applied", result.Message);
        var patched = File.ReadAllBytes(path); Assert(!patched.SequenceEqual(original), "did not patch");
        var source = new AsarArchive(patched).Text("dist/utils.js");
        var artifact = Environment.GetEnvironmentVariable("AGZH_TEST_ARTIFACTS");
        if (!string.IsNullOrEmpty(artifact)) {
            Directory.CreateDirectory(artifact); File.WriteAllBytes(Path.Combine(artifact, "original.asar"), original); File.Copy(Path.Combine(Directory.GetParent(path)!.Parent!.FullName, "Antigravity.exe"), Path.Combine(artifact, "fixture.exe"), true); File.WriteAllText(Path.Combine(artifact, "patched-utils.js"), source);
            File.Copy(engine.RuntimePath, Path.Combine(artifact, "renderer.js"), true); File.Copy(engine.Dictionaries.Path, Path.Combine(artifact, "dictionary.json"), true);
        }
        Assert(source.Contains(UpdateEngine.Begin) && !source.Contains("protocol.handle"), "unsafe startup replacement");
        Assert(new AsarArchive(patched).Get("dist/preload.js").SequenceEqual(new AsarArchive(original).Get("dist/preload.js")), "changed preload");
        var again = await engine.ApplyAsync(path, false); Assert(again.State == "managed" && File.ReadAllBytes(path).SequenceEqual(patched), "not idempotent");
        Assert(Directory.GetFiles(Path.Combine(home, "backups")).Length == 1, "extra backup");
        var restored = await engine.RestoreAsync(path); Assert(restored.State == "restored" && File.ReadAllBytes(path).SequenceEqual(original), "restore mismatch");
    });
    await Test("waits while app is active and until new archive is stable", async () => {
        var (path, home) = Install("quiet"); var original = File.ReadAllBytes(path); bool active = true;
        var now = DateTimeOffset.UtcNow; var engine = new UpdateEngine(home, _ => active) { Clock = () => now };
        Assert((await engine.ApplyAsync(path, true)).State == "waiting", "did not wait for app"); Assert(File.ReadAllBytes(path).SequenceEqual(original), "modified running app");
        active = false; Assert((await engine.ApplyAsync(path, true)).State == "waiting", "did not debounce");
        now = now.AddSeconds(9); Assert((await engine.ApplyAsync(path, true)).State == "applied", "did not apply stable update");
    });
    await Test("official upgrade gets new backup; cannot restore old version over it", async () => {
        var (path, home) = Install("upgrade"); var engine = new UpdateEngine(home, _ => false);
        Assert((await engine.ApplyAsync(path, false)).State == "applied", "first apply");
        var upgraded = Fixture("2.37.0"); File.WriteAllBytes(path, upgraded);
        Assert((await engine.RestoreAsync(path)).State == "blocked", "restored old version onto update");
        Assert(File.ReadAllBytes(path).SequenceEqual(upgraded), "update overwritten");
        Assert((await engine.ApplyAsync(path, false)).State == "applied", "new apply");
        Assert(Directory.GetFiles(Path.Combine(home, "backups")).Length == 2, "missing per-version backup");
        Assert((await engine.RestoreAsync(path)).State == "restored", "new restore"); Assert(File.ReadAllBytes(path).SequenceEqual(upgraded), "restored wrong version");
    });
    await Test("unknown structure and signed policy leave official files untouched", async () => {
        foreach (var signed in new[] { false, true })
        {
            var (path, home) = Install("unsupported-" + signed, Fixture(js: signed ? cleanJs : "function changedEverything(){}"), signed);
            var before = File.ReadAllBytes(path); var engine = new UpdateEngine(home, _ => false);
            Assert((await engine.ApplyAsync(path, false)).State == "blocked", "unsupported update applied"); Assert(File.ReadAllBytes(path).SequenceEqual(before), "modified unsupported version");
        }
    });
    await Test("concurrent update detected before commit", async () => {
        var (path, home) = Install("race"); int calls = 0; var newer = Fixture("2.38.0");
        var engine = new UpdateEngine(home, _ => { calls++; if (calls == 2) File.WriteAllBytes(path, newer); return false; });
        Assert((await engine.ApplyAsync(path, false)).State == "waiting", "did not stop on racing update"); Assert(File.ReadAllBytes(path).SequenceEqual(newer), "overwrote racing update");
    });
    await Test("concurrent apply requests serialize safely", async () => {
        var (path, home) = Install("concurrent"); var engine = new UpdateEngine(home, _ => false);
        var results = await Task.WhenAll(engine.ApplyAsync(path, false), engine.ApplyAsync(path, false));
        Assert(results.Count(r => r.State == "applied") == 1 && results.Count(r => r.State == "managed") == 1, "duplicate patch");
    });
    await Test("legacy patch dictionary recovered before migrating from clean backup", async () => {
        var data = Enumerable.Range(0, 220).ToDictionary(i => "word " + i, i => "翻譯 " + i);
        var script = "const dictionary = new Map(" + JsonSerializer.Serialize(data.Select(p => new[] { p.Key, p.Value })) + ");";
        var legacy = cleanJs + "\n// Chinese interface repair: DOM-only translation after the original page loads.\nhubContents.executeJavaScriptInIsolatedWorld(1002, [{code: " + JsonSerializer.Serialize(script) + "}]);";
        var (path, home) = Install("legacy", Fixture(js: legacy)); File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(path)!, "app.asar.original-2.36.0-zhTW-backup"), Fixture());
        var engine = new UpdateEngine(home, _ => false); Assert(engine.Inspect(path).State == "legacy", "legacy not detected");
        Assert(engine.Dictionaries.Load().Count == 220, "complete dictionary not recovered");
        Assert((await engine.ApplyAsync(path, false)).State == "applied", "legacy migration failed");
        Assert((await engine.RestoreAsync(path)).State == "restored" && File.ReadAllBytes(path).SequenceEqual(Fixture()), "did not restore official legacy original");
    });
    await Test("dictionary validation and ZIP import never extract arbitrary files", () => {
        var store = new DictionaryStore(Path.Combine(root, "dict", "dictionary.json"));
        ExpectThrow(() => DictionaryStore.Parse(Encoding.UTF8.GetBytes("{\"Hello {{0}}\":\"您好\"}")), "accepted missing placeholder");
        ExpectThrow(() => DictionaryStore.Parse("{}"u8.ToArray()), "accepted empty dictionary");
        var zipPath = Path.Combine(root, "dict.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("../../../dictionary.zh-TW.json").Open()); writer.Write("{\"New Conversation\":\"新增對話\"}");
        }
        Assert(store.Import(zipPath) == 1, "import failed"); Assert(!File.Exists(Path.Combine(root, "dictionary.zh-TW.json")), "ZIP traversal occurred"); return Task.CompletedTask;
    });
    await Test("prepared journal is recovered without repatching", async () => {
        var (path, home) = Install("journal"); var engine = new UpdateEngine(home, _ => false); Assert((await engine.ApplyAsync(path, false)).State == "applied", "apply");
        var stateFile = Directory.GetFiles(Path.Combine(home, "states")).Single(); var state = JsonSerializer.Deserialize<PatchRecord>(File.ReadAllBytes(stateFile))!;
        File.WriteAllBytes(stateFile, JsonSerializer.SerializeToUtf8Bytes(state with { Phase = "prepared" })); var patched = File.ReadAllBytes(path);
        Assert((await engine.ApplyAsync(path, false)).State == "managed", "journal recovery failed"); Assert(File.ReadAllBytes(path).SequenceEqual(patched), "repatched after journal recovery");
        Assert(JsonSerializer.Deserialize<PatchRecord>(File.ReadAllBytes(stateFile))!.Phase == "committed", "journal not finalized");
    });
    await Test("corrupted original payload is never patched", async () => {
        var broken = Fixture(); broken[^1] ^= 0x7f;
        var (path, home) = Install("bad-integrity", broken); var engine = new UpdateEngine(home, _ => false);
        Assert((await engine.ApplyAsync(path, false)).State == "error", "accepted corrupted archive"); Assert(File.ReadAllBytes(path).SequenceEqual(broken), "modified corrupted archive");
    });
    await Test("fuse marker across read boundary is recognized", () => {
        var (path, _) = Install("fuse-boundary"); var exe = Path.Combine(Directory.GetParent(path)!.Parent!.FullName, "Antigravity.exe");
        var old = File.ReadAllBytes(exe); var expanded = new byte[2*1024*1024]; expanded[0]=(byte)'M'; expanded[1]=(byte)'Z';
        old.AsSpan(512,42).CopyTo(expanded.AsSpan(1024*1024+500)); File.WriteAllBytes(exe, expanded);
        Assert(IntegrityGuard.Check(exe).Allowed, "missed split fuse marker"); return Task.CompletedTask;
    });
    await Test("ASCII version and unknown fuse states remain blocked", () => {
        var (path, _) = Install("fuse-invalid"); var exe = Path.Combine(Directory.GetParent(path)!.Parent!.FullName, "Antigravity.exe");
        var data = File.ReadAllBytes(exe); int start = 512 + 32;
        data[start] = (byte)'1'; File.WriteAllBytes(exe, data);
        Assert(!IntegrityGuard.Check(exe).Allowed, "accepted ASCII version");
        data[start] = 1; data[start + 6] = (byte)'?'; File.WriteAllBytes(exe, data);
        Assert(!IntegrityGuard.Check(exe).Allowed, "accepted unknown state");
        return Task.CompletedTask;
    });
    await Test("supplemental dictionaries merge without losing prior translations", () => {
        var store = new DictionaryStore(Path.Combine(root, "merge", "dictionary.json"));
        store.Save(new() { ["Old text"] = "舊翻譯", ["Updated text"] = "原翻譯" });
        var partial = Path.Combine(root, "partial.json"); File.WriteAllText(partial, "{\"New text\":\"新翻譯\",\"Updated text\":\"校正翻譯\"}");
        Assert(store.Import(partial) == 3, "merge lost entries");
        Assert(store.Load()["Old text"] == "舊翻譯" && store.Load()["Updated text"] == "校正翻譯", "merge values wrong");
        File.WriteAllText(store.Path, "invalid JSON"); Assert(store.Import(partial) == 2, "cannot recover corrupted dictionary");
        Assert(Directory.GetFiles(Path.GetDirectoryName(store.Path)!, "*.invalid-*.json").Length == 1, "invalid dictionary not preserved"); return Task.CompletedTask;
    });
    Console.WriteLine($"ALL {passed} TESTS PASSED");
}
finally { Directory.Delete(root, true); }
