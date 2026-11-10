# 🏗️ KillChrome 架構與零誤殺護欄詳解

## 一、 模組職責分層 (`src/*.cs`)

| 檔案 | 核心職責 | 關鍵 API / 機制 |
| :--- | :--- | :--- |
| `src/Win32Native.cs` | 底層系統快照與句柄查詢 | `CreateToolhelp32Snapshot`, `NtQueryInformationProcess(60)`, `EnumWindows`, `GetProcessTimes`, `TerminateProcess` |
| `src/ReaperEngine.cs` | 生命週期判定與自適應收尾 | `EvaluateOnce`, `CollectProcessTree`, `MeasureTreeCpuPercent`, `HasRecentCrDownload` |
| `src/TrayApp.cs` | WinForms 系統匣與事件泵 | `SetWinEventHook(CREATE..HIDE)`, `NotifyIcon`, `HKCU Run` 開關控制 |
| `src/Program.cs` | 入口、CLI 與單例接管 | `--self-test`, `--status`, `--dry-run`, `Local\KillChrome_Daemon_Mutex` |

---

## 二、 為什麼不用「寫死 45 秒計時器」？

1. **即時喚醒（0% 閒置 CPU）**：`TrayApplicationContext` 透過 WinForms STA 訊息迴圈掛載 `SetWinEventHook(EVENT_OBJECT_CREATE..EVENT_OBJECT_HIDE)`，只在 Chrome 視窗 (`Chrome_WidgetWin_1`) 關閉或隱藏時毫秒級喚醒工作執行緒（外加 5 秒低開銷巡檢抓開機 `--no-startup-window` 偷跑）。
2. **核心句柄自適應等待**：收到關窗事件後，先透過 `WaitProcessExit(..., 1500)` 等候 Chrome 主進程 OS 句柄：
   - 若 Chrome 自己在 1.5 秒內正常退出 ➔ 立刻放行，**零強殺**。
   - 若 1.5 秒後視窗仍為 0，再透過 `MeasureTreeCpuPercent` 偵測是否正在寫盤收尾（CPU ≥ 3% 時最多延展至 5 秒，降為閒置或滿 5 秒再複核執行）。
   - 終結主進程後，以 `WaitMultipleProcessesExit(..., 1200)` 同步等待 Chromium 沙箱 Job Object 帶走子進程，最後才針對匹配 `CreationTicks` 的殘餘輔助進程（如 `crashpad-handler`）掃尾。

---

## 三、 六大零誤殺護欄 (Zero-False-Positive Invariants)

1. **Session 嚴格隔離**：僅處理同一個互動登入 Session（堅決拒絕 Session 0）。
2. **寧可多算視窗絕不漏殺**：`EnumWindows` 刻意保留**最小化視窗**與**跨虛擬桌面 Cloaked 視窗**，並同步納入同進程帶標題之 `#32770` 對話框；只過濾 `GetWindow(GW_OWNER) != IntPtr.Zero` 氣泡與純 `WS_EX_TOOLWINDOW`。
3. **無視窗新啟動保護**：尚未顯示過任何 `Chrome_WidgetWin_1` 的主進程強制套用 `SilentMinAgeSec = 12.0s`，避免 Chrome 啟動畫出視窗前因他處關窗事件而遭誤殺。
4. **分頁拖出與前景雙重守護**：等待前後比對 `_showSeq` 序號，若出現新視窗或 `GetForegroundWindow()` 屬於 Chrome 進程樹，立刻中止。
5. **自動化瀏覽器白名單排除**：自動跳過帶 `--headless`、`--remote-debugging`、`--enable-automation`、`playwright`、`puppeteer`、`selenium`、`chromedriver`、`mcp-chrome` 等參數之實例。
6. **活躍下載與 PID 重用防護**：檢查 `Downloads\*.crdownload`（15 秒內異動則跳過），並以 64 位元 `GetProcessTimes` `CreationTicks` 精確驗證所有待終止進程，杜絕 Windows PID 回收誤殺。

