---
name: dev_chrome_killer
description: KillChrome 專案開發、C#編譯驗收與新版 Chrome KeepAlive 探針診斷大師。當開發、編譯、排查 Chrome 進程殘留或調整護欄時觸發。嚴禁用於未經授權終止非 Chrome 應用進程或強殺自動化無頭測試瀏覽器。
---

# Dev Chrome Killer (KillChrome 專案工程總管)

> [!IMPORTANT]
> **【核心職責與一票否決硬鎖】**
> - **職責定位**：接管 `KillChrome` 的模組化 C# 編譯驗收、Chrome 升級新版 KeepAlive 探針排查、以及零誤殺護欄維護。
> - 🔴 **一票否決 1**：嚴禁從 AI 隔離終端直接啟動常駐守護進程接管用戶桌面（隔離終端看不見 `WinSta0\Default` 會導致盲殺）。
> - 🔴 **一票否決 2**：嚴禁刪除自動化瀏覽器排除、`CreationTicks` 防 PID 重用、`.crdownload` 下載防護與 `--self-test` 真實 Win32 視窗檢查。
> - 🔴 **一票否決 3**：`src/*.cs` 必須嚴守 .NET 4.x C# 5 語法與 `/platform:x64`。

---

## 🚀 高頻場景與指令導航 (CLI --help 探索)

| 常用場景 | 推薦指令 (具備固定簽名) |
| :--- | :--- |
| **一鍵編譯 EXE ＋ 自檢** | `py .agents/skills/dev_chrome_killer/scripts/dev_chrome_killer.py build` |
| **Chrome 升級新版 KeepAlive 探針** | `py .agents/skills/dev_chrome_killer/scripts/dev_chrome_killer.py probe` |
| **檢視即時進程、自啟與日誌** | `py .agents/skills/dev_chrome_killer/scripts/dev_chrome_killer.py status` |

> 💡 **參數探索**：真實參數一律下達 `--help` 獲取即時物理真值，正文不重複參數流水帳。

---

## 🧭 深入指南索引 (按需 read_file 載入)

| 任務情境 | 查閱檔案 |
| :--- | :--- |
| 需查閱全量子命令、參數字典與 `KillChrome.exe` CLI 旗標 | [references/cli_manual.md](./references/cli_manual.md) |
| 需查閱 4 模組 C# 架構、事件驅動管線與 6 大零誤殺護欄 | [references/architecture.md](./references/architecture.md) |
| 遇 Chrome 升級後又殘留進程，需排查新 KeepAlive 或視窗變動 | [references/chrome_upgrade_playbook.md](./references/chrome_upgrade_playbook.md) |
