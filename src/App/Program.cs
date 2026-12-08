using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using AntigravityZhUpdater;

namespace AntigravityZhUpdaterApp;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var single = new Mutex(true, "Local\\AntigravityZhUpdater-" + Environment.UserName, out bool created);
        if (!created) { MessageBox.Show("中文化更新助手已在系統匣執行，請雙擊它的圖示。", "中文化更新助手"); return; }
        try { Application.Run(new MainForm(args.Contains("--tray"))); }
        catch (Exception e) { MessageBox.Show("更新助手無法啟動：" + e.Message, "中文化更新助手"); }
    }
}

internal sealed class Settings
{
    public string ArchivePath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "antigravity", "resources", "app.asar");
    public bool Automatic { get; set; }
}

internal sealed class MainForm : Form
{
    private readonly string dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AntigravityZhUpdater");
    private readonly Settings settings;
    private readonly UpdateEngine engine;
    private readonly TextBox pathBox = new() { ReadOnly = true, Dock = DockStyle.Fill };
    private readonly Label stateLabel = new() { AutoSize = true, MaximumSize = new Size(710, 0) };
    private readonly Label dictionaryLabel = new() { AutoSize = true, MaximumSize = new Size(710, 0) };
    private readonly CheckBox autoBox = new() { Text = "偵測升級後自動恢復中文（只在 Antigravity 關閉時套用）", AutoSize = true };
    private readonly CheckBox startupBox = new() { Text = "登入 Windows 時啟動助手", AutoSize = true };
    private readonly TextBox logBox = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private readonly NotifyIcon tray;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 12000 };
    private readonly List<Control> actions = new();
    private bool busy, initializing = true, exiting;
    private string lastState = "";

    public MainForm(bool minimized)
    {
        Directory.CreateDirectory(dataDirectory);
        var settingsPath = Path.Combine(dataDirectory, "settings.json");
        try { settings = File.Exists(settingsPath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(settingsPath)) ?? new() : new(); }
        catch { settings = new(); }
        engine = new UpdateEngine(dataDirectory, IsRunning);
        Text = "Antigravity 中文化更新助手 · 0.1 測試版";
        Font = new Font("Microsoft JhengHei UI", 10);
        ClientSize = new Size(790, 610); MinimumSize = new Size(760, 620); StartPosition = FormStartPosition.CenterScreen;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 10 };
        for (int i = 0; i < 9; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label { Text = "官方升級後，重新套用你已保存的繁體中文翻譯", Font = new Font(Font.FontFamily, 14, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 10) });
        layout.Controls.Add(new Label { Text = "結構不相容就停止，不強制關閉程式、不攔截啟動連線。", AutoSize = true, Margin = new Padding(0, 0, 0, 12) });
        var pathPanel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 12) };
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathPanel.Controls.Add(pathBox); pathPanel.Controls.Add(Button("選擇 Antigravity.exe", Browse)); layout.Controls.Add(pathPanel);
        layout.Controls.Add(stateLabel); layout.Controls.Add(dictionaryLabel);
        var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, WrapContents = true, Margin = new Padding(0, 10, 0, 8) };
        row.Controls.Add(Button("套用中文／啟用自動偵測", Apply)); row.Controls.Add(Button("匯入字典／舊套件 ZIP", Import)); row.Controls.Add(Button("還原官方原檔", Restore));
        layout.Controls.Add(row);
        var second = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        second.Controls.Add(Button("重新檢查", Inspect)); second.Controls.Add(Button("開啟備份資料夾", () => OpenFolder(Path.Combine(dataDirectory, "backups"))));
        second.Controls.Add(Button("開啟 Antigravity", LaunchApp)); second.Controls.Add(Button("離開助手", Exit)); layout.Controls.Add(second);
        layout.Controls.Add(autoBox); layout.Controls.Add(startupBox); layout.Controls.Add(logBox);
        Controls.Add(layout); pathBox.Text = settings.ArchivePath; autoBox.Checked = settings.Automatic;
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) startupBox.Checked = key?.GetValue("AntigravityZhUpdater") is string;
        tray = new NotifyIcon { Icon = SystemIcons.Information, Text = "Antigravity 中文化更新助手", Visible = true };
        var menu = new ContextMenuStrip(); menu.Items.Add("開啟助手", null, (_, _) => ShowWindow()); menu.Items.Add("離開", null, (_, _) => Exit()); tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => ShowWindow();
        autoBox.CheckedChanged += (_, _) => { if (!initializing) { settings.Automatic = autoBox.Checked;
                try {
                    SaveSettings();
                    var statusPath = Path.Combine(dataDirectory, "status.json");
                    if (File.Exists(statusPath)) {
                        var status = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(statusPath))!.AsObject();
                        status["automatic"] = settings.Automatic;
                        AtomicFiles.Write(statusPath, JsonSerializer.SerializeToUtf8Bytes(status));
                    }
                    Log(settings.Automatic ? "已啟用自動偵測。" : "已暫停自動套用。");
                } catch (Exception error) { Log("設定儲存失敗：" + error.Message); } } };
        startupBox.CheckedChanged += (_, _) =>
        {
            if (initializing) return;
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                if (startupBox.Checked) key.SetValue("AntigravityZhUpdater", "\"" + Application.ExecutablePath + "\" --tray"); else key.DeleteValue("AntigravityZhUpdater", false);
            }
            catch (Exception e) { Log("無法變更開機啟動：" + e.Message); }
        };
        FormClosing += (_, e) =>
        {
            if (!exiting && settings.Automatic && e.CloseReason == CloseReason.UserClosing)
            { e.Cancel = true; Hide(); tray.ShowBalloonTip(3000, "中文化更新助手仍在執行", "從系統匣開啟，或選擇「離開」停止。", ToolTipIcon.Info); }
        };
        timer.Tick += async (_, _) => { if (!busy && settings.Automatic && File.Exists(settings.ArchivePath)) await Work(() => engine.ApplyAsync(settings.ArchivePath, true), false); };
        Shown += (_, _) => { Inspect(); timer.Start(); if (minimized) Hide(); };
        FormClosed += (_, _) => { timer.Stop(); tray.Dispose(); };
        initializing = false;
    }

    private Button Button(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(5, 3, 5, 3), Margin = new Padding(0, 0, 8, 6) };
        button.Click += (_, _) => action(); actions.Add(button); return button;
    }
    private void SaveSettings() => AtomicFiles.Write(Path.Combine(dataDirectory, "settings.json"), JsonSerializer.SerializeToUtf8Bytes(settings));
    private void Log(string text) { logBox.AppendText($"{DateTime.Now:HH:mm:ss}  {text}{Environment.NewLine}"); }
    private void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    private void Exit() { exiting = true; Close(); }
    private void OpenFolder(string path) { Directory.CreateDirectory(path); Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
    private void LaunchApp()
    {
        var exe = Path.Combine(Directory.GetParent(settings.ArchivePath)!.Parent!.FullName, "Antigravity.exe");
        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); else Log("請先選擇正確的安裝位置。");
    }
    private static bool IsRunning(string archive)
    {
        if (Process.GetProcessesByName("Antigravity").Any()) return true;
        var directory = Directory.GetParent(archive)?.Parent?.FullName;
        if (directory is null) return true;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (!p.ProcessName.Contains("update", StringComparison.OrdinalIgnoreCase) && !p.ProcessName.Contains("setup", StringComparison.OrdinalIgnoreCase)) continue;
                var exe = p.MainModule?.FileName;
                if (exe is not null && exe.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            finally { p.Dispose(); }
        }
        return false;
    }
    private void Browse()
    {
        using var dialog = new OpenFileDialog { Title = "選擇官方 Antigravity.exe", Filter = "Antigravity|Antigravity.exe" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        settings.ArchivePath = Path.Combine(Path.GetDirectoryName(dialog.FileName)!, "resources", "app.asar"); pathBox.Text = settings.ArchivePath; SaveSettings(); Inspect();
    }
    private void Inspect() => _ = Work(() => Task.Run(() => engine.Inspect(settings.ArchivePath)));
    private async void Apply()
    {
        await Work(() => engine.ApplyAsync(settings.ArchivePath, false));
        if (lastState is "applied" or "managed" or "waiting") autoBox.Checked = true;
    }
    private async void Restore() { autoBox.Checked = false; await Work(() => engine.RestoreAsync(settings.ArchivePath)); }
    private void Import()
    {
        using var dialog = new OpenFileDialog { Title = "選擇完整字典或舊中文化套件", Filter = "翻譯字典／中文化 ZIP|*.json;*.zip" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _ = Work(() => Task.Run(() => { var count = engine.Dictionaries.Import(dialog.FileName); return new CheckResult("dictionary", $"已匯入 {count:N0} 筆翻譯。重新開啟 Antigravity 的視窗後生效。"); }));
    }
    private async Task Work(Func<Task<CheckResult>> operation, bool alwaysLog = true)
    {
        if (busy) return; busy = true; foreach (var c in actions) c.Enabled = false;
        try
        {
            var result = await Task.Run(operation);
            stateLabel.Text = (result.Version is null ? "" : "Antigravity " + result.Version + "｜") + result.Message;
            int count;
            try { count = engine.Dictionaries.Load().Count; } catch { count = 0; }
            dictionaryLabel.Text = $"本機字典：{count:N0} 筆。" + (count < 1000 ? "目前是入門字典；請匯入之前的完整中文化 ZIP。" : "已保存翻譯，可跨相容版本沿用。");
            if (alwaysLog || result.State != lastState || result.Changed) Log(result.Message);
            lastState = result.State;
            AtomicFiles.Write(Path.Combine(dataDirectory, "status.json"), JsonSerializer.SerializeToUtf8Bytes(new { state = result.State, message = result.Message, version = result.Version, dictionaryCount = count, automatic = settings.Automatic, checkedAt = DateTimeOffset.Now }));
        }
        catch (Exception e) { stateLabel.Text = "檢查未完成：" + e.Message; Log(e.Message); }
        finally { busy = false; foreach (var c in actions) c.Enabled = true; }
    }
}
