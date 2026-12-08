# 測試與實機紀錄

## 自動化已通過

- 15 項核心測試：ASAR 保留、損壞拒絕、備份與逐位元還原、版本升級、並行、更新競態、舊版遷移、字典驗證、日誌恢復及真正格式的 Electron fuse 讀取。
- Chromium 翻譯測試：原始腳本與 API 不變、對話／程式碼保留、動態文字、Shadow DOM、輸入值及字串插入安全。
- MCP stdio 測試：握手、工具與資源、錯誤參數拒絕、唯讀狀態及 app-only 操作。
- Chromium MCP App 測試：正式 SDK 握手、版本與筆數顯示、啟用／暫停、還原確認、JSON 匯入、安全文字呈現及窄螢幕。
- 真實背景程序測試：Linux 上以模擬官方檔案執行排隊套用、備份、匯入及逐位元還原；不代表 Windows 工作排程器已通過。
- 0.2.1 路徑修正：PowerShell 7 測試涵蓋空格、中文、單引號、JSON 讀寫、重複執行、缺失執行檔拒絕；解析所有 PowerShell 發布腳本。
- Windows x64 程式已交叉編譯，驗證 PE 格式與套件清單雜湊。

## 使用者實機回報

- 0.1.1 中文化核心：使用者回報 Antigravity 2.39 正常。
- 0.2.0 插件：技能可找到，但 MCP 啟動失敗，Windows 宿主沒有展開 command 的 PLUGIN_ROOT。0.2.1 已修正為安裝時寫入目前使用者的絕對路徑。

- 0.2.1 插件：使用者截圖確認控制台成功顯示、3,660 筆字典載入及自動模式已啟用。這不等同排程套用與還原已實測。

## 仍待實機驗證

- 0.2.2 顯示新增字典說明，以及不同 Windows 使用者路徑。
- Windows 排程註冊、登入啟動、宿主關閉後持續執行。
- Windows 上的套用、匯入、暫停、排程還原與卸載全流程。
- 官方下一版本升級時序與相容性。
- agy plugin validate --strict。

GitHub Actions 會在提交與 Pull Request 時執行；請以專案 Actions 頁面的實際結果為準。CI 通過不等同全部 Windows 宿主流程已實機驗證。

執行指令見 CONTRIBUTING.md。對外發布前請記錄 Windows、Antigravity、插件版本與結果。
