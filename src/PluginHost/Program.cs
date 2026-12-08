using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AntigravityZhUpdater;

internal static class Program
{
    static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AntigravityZhUpdater");
    static readonly string TaskName = "AntigravityZhPluginWorker";
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static string FileAt(string name) => Path.Combine(Home, name);
    static async Task Main(string[] args)
    {
        if (args.Contains("--worker"))
        {
            using var mutex = new Mutex(true, "Local\\AntigravityZhUpdater-" + Environment.UserName, out bool created);
            if (!created) { Directory.CreateDirectory(Home); SaveStatus(new("blocked", "舊助手仍在執行。請在舊助手點離開助手，再按控制台的啟用中文化。"),false,0); return; }
            try { Worker().GetAwaiter().GetResult(); } catch (Exception e) { SaveStatus(new("error", e.Message), false, 0); }
            return;
        }
        string? line;
        while ((line = await Console.In.ReadLineAsync()) is not null)
        {
            JsonNode? id = null;
            try
            {
                var req = JsonNode.Parse(line)!; id = req["id"]?.DeepClone();
                if (id is null) continue;
                object result = req["method"]?.GetValue<string>() switch
                {
                    "initialize" => new { protocolVersion = "2025-06-18", capabilities = new { tools = new { }, resources = new { } }, serverInfo = new { name = "antigravity-zh-console", version = "0.2.2" } },
                    "ping" => new { },
                    "tools/list" => new { tools = Tools() },
                    "resources/list" => new { resources = new[] { new { uri = "ui://agzh/control.html", name = "繁體中文控制台", mimeType = "text/html;profile=mcp-app" } } },
                    "resources/read" => ReadResource(req["params"]?["uri"]?.GetValue<string>()),
                    "tools/call" => Call(req["params"]!),
                    _ => throw new InvalidOperationException("不支援的方法")
                };
                Console.WriteLine(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }));
            }
            catch (Exception e)
            {
                if (id is not null) Console.WriteLine(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code = -32602, message = e.Message } }));
            }
        }
    }
    static object[] Tools() => new object[] {
        new { name="zh_console", description="開啟 Antigravity 繁體中文控制台，查詢本機中文化狀態。", inputSchema=new { type="object",properties=new {},additionalProperties=false }, annotations=new { readOnlyHint=true }, _meta=new Dictionary<string,object> { ["ui"]=new {resourceUri="ui://agzh/control.html"}, ["com.google.antigravity/ui"]=new {entrypoints=new[]{new{type="global",title="繁體中文控制台"},new{type="aux_pane",title="繁體中文控制台"}}} } },
        new { name="zh_status", description="讀取中文化背景狀態；時間為最後檢查時間。", inputSchema=new {type="object",properties=new{},additionalProperties=false}, annotations=new {readOnlyHint=true}, _meta=new {ui=new {visibility=new[]{"app","model"}}} },
        new { name="zh_action", description="設定本機中文化：apply 啟用、pause 暫停、restore 排程還原、import 匯入字典。只在使用者要求時呼叫。", inputSchema=new {type="object",properties=new { action=new {type="string",@enum=new[]{"apply","pause","restore","import"}}, dictionary=new{type="string",maxLength=10485760}}, required=new[]{"action"},additionalProperties=false}, annotations=new {readOnlyHint=false,destructiveHint=false,idempotentHint=false,openWorldHint=false}, _meta=new {ui=new {visibility=new[]{"app"}}} }
    };
    static object ReadResource(string? uri)
    {
        if (uri != "ui://agzh/control.html") throw new InvalidOperationException("找不到資源");
        return new { contents = new[] { new { uri, mimeType="text/html;profile=mcp-app", text=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"control.html")), _meta=new {ui=new {prefersBorder=true}} } } };
    }
    static object Status()
    {
        JsonNode? s = null;
        try { if (File.Exists(FileAt("plugin-status.json"))) s=JsonNode.Parse(File.ReadAllText(FileAt("plugin-status.json"))); } catch { }
        return s ?? JsonSerializer.SerializeToNode(new { state="notStarted",message="背景服務尚未回報。按啟用中文化即可啟動。",dictionaryCount=0,automatic=false })!;
    }
    static object Call(JsonNode p)
    {
        var name=p["name"]?.GetValue<string>();
        if (name is "zh_console" or "zh_status") return Result(Status());
        if (name != "zh_action") throw new InvalidOperationException("未知工具");
        var a=p["arguments"]!; string action=a["action"]?.GetValue<string>() ?? "";
        if (action is not ("apply" or "pause" or "restore" or "import")) throw new InvalidOperationException("未知操作");
        string? dictionary=null;
        if(action=="import") { dictionary=a["dictionary"]?.GetValue<string>() ?? throw new InvalidOperationException("缺少字典"); DictionaryStore.Parse(System.Text.Encoding.UTF8.GetBytes(dictionary)); }
        Directory.CreateDirectory(FileAt("requests"));
        string path=Path.Combine(FileAt("requests"),$"{DateTime.UtcNow.Ticks:D19}-{Guid.NewGuid():N}.json");
        AtomicFiles.Write(path,JsonSerializer.SerializeToUtf8Bytes(new {action,dictionary},Json));
        using var process=Process.Start(new ProcessStartInfo("schtasks.exe") { ArgumentList={"/Run","/TN",TaskName},CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true })!;
        process.WaitForExit(10000);
        if (!process.HasExited || process.ExitCode!=0) { File.Delete(path); throw new InvalidOperationException("無法啟動背景服務，請重新執行插件安裝檔；若舊助手仍開啟，請先點離開助手。"); }
        return Result(new {state="queued",message=action=="restore"?"已排程還原。請正常關閉 Antigravity，背景服務完成後再開啟。":"已送出操作，請按重新整理查看結果。套用需要正常關閉 Antigravity。"});
    }
    static object Result(object value)=>new {content=new[]{new{type="text",text=JsonSerializer.Serialize(value,Json)}},structuredContent=value};
    sealed class Settings { public string ArchivePath {get;set;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","antigravity","resources","app.asar"); public bool Automatic{get;set;} }
    static bool Running(string archive)
    {
        foreach(var p in Process.GetProcesses()) using(p)
        {
            try {
                if(p.ProcessName.Equals("Antigravity",StringComparison.OrdinalIgnoreCase)) return true;
                if(p.ProcessName.Contains("update",StringComparison.OrdinalIgnoreCase)||p.ProcessName.Contains("setup",StringComparison.OrdinalIgnoreCase)) {
                    var dir=Directory.GetParent(archive)?.Parent?.FullName;
                    if(dir is not null && p.MainModule?.FileName?.StartsWith(dir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)==true)return true;
                }
            } catch { /* Process inaccessible: no modifications unless archive checks pass. */ }
        }
        return false;
    }
    static void SaveStatus(CheckResult r,bool auto,int count) => AtomicFiles.Write(FileAt("plugin-status.json"),JsonSerializer.SerializeToUtf8Bytes(new {r.State,r.Message,r.Version,dictionaryCount=count,automatic=auto,checkedAt=DateTimeOffset.Now},Json));
    static async Task Worker()
    {
        Directory.CreateDirectory(Home);
        var settings=File.Exists(FileAt("settings.json"))?JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(FileAt("settings.json")))??new():new Settings();
        var engine=new UpdateEngine(Home,Running);
        var bundled=Path.Combine(AppContext.BaseDirectory,"dictionary.zh-TW.json");
        if(engine.Dictionaries.Load().Count<1000 && File.Exists(bundled))engine.Dictionaries.Import(bundled);
        bool restore=File.Exists(FileAt("plugin-restore.pending"));
        Directory.CreateDirectory(FileAt("requests"));
        while(true)
        {
            try {
                foreach(var file in Directory.GetFiles(FileAt("requests"),"*.json").Order()) {
                    var command=JsonNode.Parse(File.ReadAllText(file))!;
                    string action=command["action"]!.GetValue<string>();
                    if(action=="import") {
                        var tmp=FileAt("plugin-import.json"); AtomicFiles.Write(tmp,System.Text.Encoding.UTF8.GetBytes(command["dictionary"]!.GetValue<string>()));
                        try { engine.Dictionaries.Import(tmp); } finally {File.Delete(tmp);}
                    } else {
                        settings.Automatic=action=="apply"; restore=action=="restore";
                        if(restore) AtomicFiles.Write(FileAt("plugin-restore.pending"),new byte[]{1});
                        else if(File.Exists(FileAt("plugin-restore.pending")))File.Delete(FileAt("plugin-restore.pending"));
                        AtomicFiles.Write(FileAt("settings.json"),JsonSerializer.SerializeToUtf8Bytes(settings));
                    }
                    File.Delete(file);
                }
                CheckResult result;
                if(restore) {
                    result=await engine.RestoreAsync(settings.ArchivePath);
                    if(result.State!="waiting") {restore=false;File.Delete(FileAt("plugin-restore.pending"));}
                } else result=settings.Automatic?await engine.ApplyAsync(settings.ArchivePath,true):engine.Inspect(settings.ArchivePath);
                SaveStatus(result,settings.Automatic,engine.Dictionaries.Load().Count);
            } catch(Exception e) { SaveStatus(new("error",e.Message),settings.Automatic,0); }
            await Task.Delay(12000);
        }
    }
}
