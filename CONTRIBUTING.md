# 參與開發

歡迎透過 GitHub Issue 與 Pull Request 參與。不要提交個人安裝路徑、對話、帳號或備份。

## 開發環境

.NET SDK 10、Node.js 22+。正式安裝包為 Windows x64。修改 PowerShell 安裝流程後需在 Windows PowerShell 5.1 和真實 Windows 使用者目錄驗證；PowerShell 7 的單元測試不能取代它。

```powershell
dotnet run --project tests/Tests.csproj
$env:AGZH_TEST_ARTIFACTS = (Join-Path $PWD 'tests/artifacts')
dotnet run --project tests/Tests.csproj
dotnet build src/PluginHost/PluginHost.csproj
cd plugin-ui
npm ci
npm run build
npx playwright install chromium
cd ..
node tests/plugin-ui.cjs
pwsh -NoProfile -File tests/installer.ps1
```

Linux 開發環境另可執行 `python3 tests/plugin-host.py`。此測試啟動真實背景程序，但使用模擬官方檔案，不是 Antigravity 本體。可用 DOTNET_EXE 指定 dotnet，用 CHROMIUM_PATH 指定瀏覽器。

## 打包

在 Windows 開啟 PowerShell，執行 `./packaging/Make-PluginRelease.ps1`。
結果在 `artifacts/plugin-package/`；其中包含安裝與移除腳本、插件、背景執行檔、字典、教學、第三方授權及檔案雜湊清單。
安裝程式會驗證套件，再把 MCP command 寫成目前使用者的絕對路徑。不能將開發者的路徑寫進原始碼。

## 修改原則

- 維持先備份、再原子替換、可還原的流程。
- 不關閉 Antigravity，不停用完整性政策，不攔截登入或網路。
- 用真實 Electron 格式建立測試，不讓測試複製錯誤實作。
- 新增字典時保留 {{0}} 等插入值，避免翻譯對話、程式碼和使用者資料。
- 提交問題時填寫 Windows、Antigravity 和插件版本，遮蔽私人路徑與帳號。

## 發布前實機確認

- 一般使用者權限安裝；路徑含空格、中文及單引號。
- 新對話中技能載入、MCP 啟動、內嵌控制台。
- 背景排程、登入啟動、關閉宿主後套用。
- 字典匯入、官方更新後重套、拒絕不相容版本。
- 排程還原、暫停、卸載、重複安裝與舊助手切換。

請分別記錄通過／失敗與日期，不要將 CI 通過寫成宿主已通過。
