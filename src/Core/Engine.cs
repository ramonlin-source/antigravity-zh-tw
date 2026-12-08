using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AntigravityZhUpdater;

public sealed record PatchRecord(string Version, string OriginalHash, string PatchedHash, string BackupPath, string Phase);
public sealed record CheckResult(string State, string Message, string? Version = null, bool Changed = false);

public sealed class UpdateEngine
{
    public const string Begin = "// <AGZH-UPDATER-V1>";
    public const string End = "// </AGZH-UPDATER-V1>";
    private const string Anchor = "    hubWindows.add(win);";
    public string DataDirectory { get; }
    public DictionaryStore Dictionaries { get; }
    public string RuntimePath => Path.Combine(DataDirectory, "runtime", "renderer-v1.js");
    private readonly Func<string, bool> processRunning;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, (string Hash, DateTimeOffset Since)> stable = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Key, CheckResult Result)> blocked = new(StringComparer.OrdinalIgnoreCase);
    public TimeSpan QuietPeriod { get; set; } = TimeSpan.FromSeconds(8);
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    public UpdateEngine(string directory, Func<string, bool> isRunning)
    {
        DataDirectory = Path.GetFullPath(directory); processRunning = isRunning;
        Directory.CreateDirectory(directory);
        Dictionaries = new DictionaryStore(Path.Combine(directory, "dictionary.json"));
        using var dict = typeof(UpdateEngine).Assembly.GetManifestResourceStream("Core.starter-dictionary.json")!;
        if (!File.Exists(Dictionaries.Path)) Dictionaries.Save(DictionaryStore.Parse(DictionaryStore.ReadBounded(dict, DictionaryStore.MaximumBytes)));
        using var runtime = typeof(UpdateEngine).Assembly.GetManifestResourceStream("Core.renderer.js")!;
        var runtimeBytes = DictionaryStore.ReadBounded(runtime, 1024 * 1024);
        if (!File.Exists(RuntimePath) || !File.ReadAllBytes(RuntimePath).AsSpan().SequenceEqual(runtimeBytes)) AtomicFiles.Write(RuntimePath, runtimeBytes);
    }
    private static byte[] ReadArchive(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > AsarArchive.MaximumArchiveBytes) throw new InvalidDataException("安裝檔不存在或超過 512 MB。");
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("不修改連結類型的 app.asar。");
        return File.ReadAllBytes(path);
    }
    private string StatePath(string path) => Path.Combine(DataDirectory, "states", AsarArchive.Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())) + ".json");
    private PatchRecord? ReadState(string path) => File.Exists(StatePath(path)) ? JsonSerializer.Deserialize<PatchRecord>(File.ReadAllBytes(StatePath(path))) : null;
    private void SaveState(string path, PatchRecord state) => AtomicFiles.Write(StatePath(path), JsonSerializer.SerializeToUtf8Bytes(state));
    private static bool Legacy(string source) => source.Contains("Chinese interface repair: DOM-only translation") || source.Contains("Experimental zh-TW v") || source.Contains("installZhTwUiResourceExport") || source.Contains("installHubLocalization(hubContents");
    private static bool LegacyArchive(AsarArchive archive, string source) => Legacy(source) ||
        (archive.PackedNames.Contains("dist/preload.js") && archive.Text("dist/preload.js").Contains("Experimental settings-only translation"));
    private static bool Managed(string source) => source.Contains(Begin, StringComparison.Ordinal);
    public static bool Compatible(string source)
    {
        if (source.Length > 24 * 1024 * 1024 || Managed(source) || Legacy(source)) return false;
        if (source.Split(Anchor).Length != 2) return false;
        int windowFunction = Regex.Match(source, @"function\s+createWindow\s*\(\s*url\b", RegexOptions.None, TimeSpan.FromSeconds(1)).Index;
        if (!Regex.IsMatch(source, @"function\s+createWindow\s*\(\s*url\b")) return false;
        int declaration = source.IndexOf("const hubContents = getHubWebContents(win);", windowFunction, StringComparison.Ordinal);
        int anchor = source.IndexOf(Anchor, StringComparison.Ordinal);
        return declaration >= windowFunction && declaration < anchor && source[declaration..anchor].Contains("if (!hubContents)");
    }
    private string Hook() => $$"""
        {{Begin}}
        try {
            hubContents.on('dom-ready', () => {
                try {
                    const __agzhUrl = new URL(hubContents.getURL());
                    if (__agzhUrl.protocol !== 'https:' || __agzhUrl.hostname !== '127.0.0.1') return;
                    const __agzhFs = require('fs');
                    const __agzhDictionary = JSON.parse(__agzhFs.readFileSync({{JsonSerializer.Serialize(Dictionaries.Path)}}, 'utf8'));
                    const __agzhCode = __agzhFs.readFileSync({{JsonSerializer.Serialize(RuntimePath)}}, 'utf8')
                        .replace('__AGZH_TRANSLATIONS__', () => JSON.stringify(Object.entries(__agzhDictionary)));
                    void hubContents.executeJavaScriptInIsolatedWorld(1002, [{code: __agzhCode}]).catch(() => undefined);
                } catch { console.warn('[AGZH] Translation unavailable; original app continues.'); }
            });
        } catch { console.warn('[AGZH] Translation registration skipped.'); }
        {{End}}
        """ + "\n";

    public CheckResult Inspect(string path)
    {
        try
        {
            var archive = new AsarArchive(ReadArchive(path)); var version = archive.AppVersion(); var source = archive.Text("dist/utils.js");
            Dictionaries.RecoverLegacy(source);
            if (Managed(source))
            {
                var state = ReadState(path); var hash = AsarArchive.Hash(ReadArchive(path));
                if (state is not null && hash == state.PatchedHash) return new("managed", "中文化已套用；翻譯字典獨立保存在本機。", version);
                return new("blocked", "找到中文化掛鉤，但狀態資料或檔案驗證不一致，暫不自動修改。", version);
            }
            return new(LegacyArchive(archive, source) ? "legacy" : Compatible(source) ? "compatible" : "blocked",
                LegacyArchive(archive, source) ? "找到先前中文化；套用時會尋找同版本的官方備份。" : Compatible(source) ? "載入結構相容，可以套用；此版本仍需實機確認。" : "新版載入結構尚不支援，保留官方程式。", version);
        }
        catch (Exception e) { return new("error", e.Message); }
    }

    public async Task<CheckResult> ApplyAsync(string path, bool automatic, CancellationToken cancellation = default)
    {
        await gate.WaitAsync(cancellation);
        try
        {
            path = Path.GetFullPath(path);
            if (processRunning(path)) return new("waiting", "請先完全關閉 Antigravity；自動模式會等候，不會強制結束程式。");
            var disk = ReadArchive(path); var currentHash = AsarArchive.Hash(disk);
            if (automatic)
            {
                if (!stable.TryGetValue(path, out var previous) || previous.Hash != currentHash)
                { stable[path] = (currentHash, Clock()); return new("waiting", "偵測到安裝檔變動，正在等待更新寫入完成。"); }
                if (Clock() - previous.Since < QuietPeriod) return new("waiting", "等待安裝檔穩定後再套用。");
            }
            var exePath = Path.Combine(Directory.GetParent(path)!.Parent!.FullName, "Antigravity.exe");
            var exeInfo = new FileInfo(exePath);
            var cacheKey = currentHash + ":" + (exeInfo.Exists ? exeInfo.Length + ":" + exeInfo.LastWriteTimeUtc.Ticks : "missing");
            if (automatic && blocked.TryGetValue(path, out var known) && known.Key == cacheKey) return known.Result;
            CheckResult Block(string message, string? v = null) {
                var result = new CheckResult("blocked", message, v); blocked[path] = (cacheKey, result); return result;
            }
            var archive = new AsarArchive(disk); var version = archive.AppVersion(); var source = archive.Text("dist/utils.js");
            archive.ValidateIntegrity();
            Dictionaries.RecoverLegacy(source);
            if (Managed(source))
            {
                var prior = ReadState(path);
                if (prior?.PatchedHash == currentHash)
                {
                    if (prior.Phase != "committed") SaveState(path, prior with { Phase = "committed" });
                    return new("managed", "中文化已套用，不重複修改安裝檔。", version);
                }
                return Block("已有掛鉤，但缺少可核對的狀態資料；請先還原或選擇官方原檔。", version);
            }
            var fuse = IntegrityGuard.Check(exePath);
            if (!fuse.Allowed) return Block(fuse.Message, version);
            if (LegacyArchive(archive, source))
            {
                var backup = Path.Combine(Path.GetDirectoryName(path)!, $"app.asar.original-{version}-zhTW-backup");
                if (!File.Exists(backup)) return Block("找到舊中文化，但沒有同版本的官方備份。請先用舊套件還原。", version);
                var backupBytes = ReadArchive(backup); var clean = new AsarArchive(backupBytes);
                clean.ValidateIntegrity();
                if (clean.AppVersion() != version || LegacyArchive(clean, clean.Text("dist/utils.js")) || !Compatible(clean.Text("dist/utils.js"))) return Block("舊備份版本或結構不符，沒有修改目前程式。", version);
                disk = backupBytes; archive = clean; source = archive.Text("dist/utils.js");
            }
            if (!Compatible(source)) return Block("新版載入結構尚不支援，已保留官方程式。", version);
            if (Dictionaries.Load().Count < 1) return Block("請先匯入字典。", version);
            var originalHash = AsarArchive.Hash(disk);
            string backupPath = Path.Combine(DataDirectory, "backups", version + "-" + originalHash + ".asar");
            if (File.Exists(backupPath))
            { if (AsarArchive.Hash(File.ReadAllBytes(backupPath)) != originalHash) throw new InvalidDataException("備份內容不一致，停止套用。"); }
            else AtomicFiles.Write(backupPath, disk);
            archive.Replace("dist/utils.js", Encoding.UTF8.GetBytes(source.Replace(Anchor, Hook() + Anchor, StringComparison.Ordinal)));
            var patched = archive.Build(); var patchedHash = AsarArchive.Hash(patched);
            if (processRunning(path) || AsarArchive.Hash(ReadArchive(path)) != currentHash) return new("waiting", "套用前偵測到程式啟動或檔案再度變動，已停止寫入。", version);
            var state = new PatchRecord(version, originalHash, patchedHash, backupPath, "prepared");
            SaveState(path, state); // Journal exists before the atomic replacement.
            var stage = Path.Combine(Path.GetDirectoryName(path)!, ".app.asar.agzh-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(stage, patched);
                if (AsarArchive.Hash(File.ReadAllBytes(stage)) != patchedHash) throw new IOException("暫存檔案驗證失敗。");
                // Recheck immediately before the filesystem commit.
                if (processRunning(path) || AsarArchive.Hash(ReadArchive(path)) != currentHash) return new("waiting", "檔案再次變動，沒有覆蓋新版。", version);
                File.Replace(stage, path, null);
                if (AsarArchive.Hash(ReadArchive(path)) != patchedHash) throw new IOException("寫入後驗證失敗，請使用還原功能。");
                SaveState(path, state with { Phase = "committed" });
            }
            finally { if (File.Exists(stage)) File.Delete(stage); }
            return new("applied", "已備份此版本並套用中文；請開啟 Antigravity 確認實際畫面。", version, true);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return new("error", e.Message); }
        finally { gate.Release(); }
    }

    public async Task<CheckResult> RestoreAsync(string path)
    {
        await gate.WaitAsync();
        try
        {
            if (processRunning(path)) return new("waiting", "請先完全關閉 Antigravity。");
            var state = ReadState(path) ?? throw new InvalidDataException("沒有這個安裝位置的還原紀錄。");
            var current = ReadArchive(path); var hash = AsarArchive.Hash(current);
            if (hash == state.OriginalHash) return new("original", "目前已是官方原檔。", state.Version);
            if (hash != state.PatchedHash) return new("blocked", "安裝檔已被更新或變更，不能把舊備份蓋回新版。");
            var backup = ReadArchive(state.BackupPath);
            if (AsarArchive.Hash(backup) != state.OriginalHash) throw new InvalidDataException("原檔備份驗證失敗。");
            var stage = path + ".restore-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(stage, backup);
                if (processRunning(path) || AsarArchive.Hash(ReadArchive(path)) != hash) return new("waiting", "還原前檔案再度變動，已停止。");
                File.Replace(stage, path, null);
            }
            finally { if (File.Exists(stage)) File.Delete(stage); }
            if (AsarArchive.Hash(ReadArchive(path)) != state.OriginalHash) throw new IOException("還原後內容驗證失敗。");
            SaveState(path, state with { Phase = "restored" }); stable.Remove(path);
            return new("restored", "已還原目前版本的官方原檔；自動套用應一併關閉。", state.Version, true);
        }
        catch (Exception e) { return new("error", e.Message); }
        finally { gate.Release(); }
    }
}
