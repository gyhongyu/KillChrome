# KillChrome

Event-driven Windows 11/10 Chrome & PWA lifecycle guard — automatically cleans up lingering headless `chrome.exe` background processes once all browser and `--app=` windows are closed.

[English](#english) | [繁體中文](#繁體中文)

---

<a id="english"></a>
## English

### Why KillChrome?
On Windows, modern Google Chrome (including standalone `--app=...` PWAs such as Calendar, Docs, or Sheets) can stay alive in the background with 10+ processes (`renderer`, `gpu-process`, `crashpad-handler`, `NetworkService`, extensions, etc.) consuming hundreds of MBs to 1+ GB of RAM even after every visible window is closed and *"Continue running background apps when Google Chrome is closed"* is turned off (for instance, due to internal `KeepAliveRegistry` entries like `kGlicView` or lingering extension/web-app KeepAlives).

KillChrome runs silently in your Windows notification area (system tray), listens for window close/hide events in real time, verifies that zero real user windows remain, gives Chrome a brief OS-level window to exit cleanly on its own, and terminates orphaned process trees without killing active browsing, downloads, or headless automation tools.

### Key Features
- **Single Native Binary (~35 KB)**: Compiles directly from `src/*.cs` using Windows' built-in `.NET Framework 4.x` (`csc.exe`) into a standalone 64-bit `KillChrome.exe` — zero Python or third-party runtime required.
- **Event-Driven + Adaptive Kernel Wait**:
  - Hooks `SetWinEventHook` (`EVENT_OBJECT_CREATE` through `EVENT_OBJECT_HIDE`) for instant wake-up at near-zero idle CPU, backed by a 5-second safety timer.
  - Waits on Chrome's OS process handle (`1500 ms` graceful window) first — if Chrome exits cleanly on its own, zero forced termination happens.
  - Samples process-tree CPU usage; if Chrome is busy flushing profile state (`>= 3%` CPU), extends up to `5.0 s` before re-checking and cleaning up.
  - Terminates only the main browser process first so Chromium's sandbox Job Object naturally tears down child processes, then sweeps any remaining descendants verified by `CreationTicks`.
- **Six Zero-False-Positive Guardrails**:
  1. **Session Isolation**: Strictly scoped to the active interactive logon session (never touches Session 0).
  2. **Conservative Window Counting**: Inspects `Chrome_WidgetWin_1` via `EnumWindows`, preserving minimized windows and cross-virtual-desktop (cloaked) windows plus titled `#32770` dialogs; only excludes owned popups (`GW_OWNER != IntPtr.Zero`) and pure `WS_EX_TOOLWINDOW` floating helpers.
  3. **Startup Grace Period**: Main processes that have not shown a window yet are protected by `12.0 s` minimum age (`2.0 s` after a close event).
  4. **Tab-Detach & Foreground Protection**: Aborts cleanup immediately if a new window appears during the grace wait or if `GetForegroundWindow()` belongs to that Chrome tree.
  5. **Automation & Debugging Exclusions**: Automatically skips `--headless`, `--remote-debugging`, `--enable-automation`, `--test-type`, Playwright, Puppeteer, Selenium, Chromedriver, WebDriver, and `mcp-chrome`.
  6. **Active Download & PID-Reuse Protection**: Skips cleanup if any `*.crdownload` file in `Downloads` was modified within `15.0 s`, and validates 64-bit process `CreationTicks` to prevent Windows PID recycling mistakes.

### Quick Start
1. Double-click **`KillChrome.exe`** in the repository root (must be started from your interactive Windows desktop session).
2. Right-click the green **`K`** tray icon in the bottom-right notification area to:
   - View live Chrome status (`查看即時 Chrome 狀態`)
   - Pause / resume automatic cleanup (`暫停自動清理`)
   - Toggle launch at Windows startup (`開機自動啟動`, `HKCU\...\Run`)
   - Open runtime log (`開啟運行日誌`, stored at `%LOCALAPPDATA%\KillChrome\killchrome.log`)
   - Exit (`退出 KillChrome`)

### CLI Options
```powershell
# Inspect active Windows session, main Chrome PIDs, visible window counts, and exclusion flags
.\KillChrome.exe --status

# Run tray daemon in observation mode (logs DRYRUN without terminating processes)
.\KillChrome.exe --dry-run

# Run built-in non-mock Win32 EnumWindows + guardrail self-tests
.\KillChrome.exe --self-test
```

### Build from Source
Requires Windows 10/11 (built-in `.NET Framework 4.x` `csc.exe`) and Python 3 to invoke the build script:
```powershell
# Compile src/*.cs -> KillChrome.exe and run --self-test
py scripts/build.py

# Compile only
py scripts/build.py --no-test
```

---

<a id="繁體中文"></a>
## 繁體中文

Windows 11/10 全自動 Chrome / PWA 生命週期守護程式（單檔原生 64 位元執行檔，免安裝 Python 或任何外部執行環境）。

### 為什麼需要 KillChrome？
在 Windows 上，即使已經關閉所有 Chrome 一般分頁與 `--app=...` 獨立視窗（如 Google Calendar / Docs / Sheets），且已在設定中停用「關閉 Google Chrome 時繼續執行背景應用程式」，Chrome 仍可能因內部 `KeepAliveRegistry`（例如 `kGlicView`、擴充功能或 WebApp 保活計數）而在背景殘留十多個 `chrome.exe` 進程，持續佔用數百 MB 到 1 GB 以上記憶體。

KillChrome 常駐於右下角系統匣，透過 Win32 視窗事件即時感知關窗動作，嚴格複核所有桌面與虛擬桌面已無使用者視窗後，先給予 Chrome OS 層級自行退出的緩衝時間，確認卡住後再安全回收孤兒進程樹。

### 核心特性與六大防誤殺護欄
- **單檔原生交付（約 35 KB）**：僅使用 Windows 內建 `.NET Framework 4.x` (`csc.exe`) 由 `src/*.cs` 編譯為單顆 `KillChrome.exe`，開箱即用。
- **事件驅動 + 自適應核心等待**：
  - 透過 `SetWinEventHook`（`EVENT_OBJECT_CREATE` ~ `EVENT_OBJECT_HIDE`）毫秒級喚醒，搭配 5 秒低開銷巡檢，閒置時近乎零 CPU 消耗。
  - 偵測全關窗後先等待 Chrome 主進程 OS 句柄 `1500 ms`；若 Chrome 自行正常退出則完全不介入。
  - 若進程樹仍在寫盤（CPU `>= 3%`），最長自動延展等待至 `5.0 秒` 後再次複核。
  - 先終結主進程讓 Chromium 沙箱 Job Object 自然關閉子進程，最後僅針對通過 `CreationTicks` 校驗的殘餘輔助進程掃尾。
- **六大零誤殺護欄**：
  1. **互動 Session 嚴格隔離**：僅處理當前登入桌面 Session，堅決不碰 Session 0。
  2. **寧可多算絕不漏殺**：透過 `EnumWindows` 統計 `Chrome_WidgetWin_1`，刻意保留**最小化視窗**、**其他虛擬桌面 Cloaked 視窗**與同進程有標題的 `#32770` 對話框；僅排除帶 `GW_OWNER` 氣泡與純 `WS_EX_TOOLWINDOW`。
  3. **新啟動空窗保護**：尚未建立任何可見視窗的主進程至少保護 `12.0 秒`（關窗事件後至少 `2.0 秒`）。
  4. **分頁拖出與前景雙重守護**：等待期間若出現新視窗或 `GetForegroundWindow()` 屬於該 Chrome 進程樹，立刻中止清理。
  5. **自動化瀏覽器自動排除**：自動跳過 `--headless`、`--remote-debugging`、`--enable-automation`、`--test-type`、Playwright、Puppeteer、Selenium、Chromedriver、WebDriver、`mcp-chrome` 等測試實例。
  6. **活躍下載與 PID 重用防護**：檢查下載目錄 `*.crdownload`（`15.0 秒` 內有寫入則跳過），並以 64 位元 `CreationTicks` 精確核對進程出生時間，杜絕 Windows PID 回收誤殺。

### 快速使用
1. 從專案根目錄雙擊執行 **`KillChrome.exe`**（必須從真實 Windows 桌面啟動）。
2. 右鍵點擊右下角系統匣綠色 **`K`** 圖示即可操作：
   - **查看即時 Chrome 狀態**
   - **暫停自動清理** / 恢復守護
   - **開機自動啟動**（開關 `HKCU\...\Run` 註冊項）
   - **開啟運行日誌**（`%LOCALAPPDATA%\KillChrome\killchrome.log`）
   - **退出 KillChrome**

### 命令列模式
```powershell
# 查看當前 Session、Chrome 主進程、可見視窗數與排除狀態
.\KillChrome.exe --status

# 乾跑觀察模式（僅寫入 DRYRUN 日誌，不終結任何進程）
.\KillChrome.exe --dry-run

# 執行內建非 Mock 真實 Win32 EnumWindows 與護欄自檢
.\KillChrome.exe --self-test
```

### 從原始碼編譯
```powershell
# 編譯 src/*.cs -> KillChrome.exe 並執行 --self-test
py scripts/build.py

# 僅編譯不跑自檢
py scripts/build.py --no-test
```

---

## Project Structure / 專案結構
```text
KillChrome/
├── KillChrome.exe          # Prebuilt standalone x64 binary / 單檔成品執行檔
├── src/                    # Modular C# source files / C# 模組化原始碼
│   ├── Program.cs          # CLI flags, self-test, single-instance mutex & legacy takeover
│   ├── Win32Native.cs      # Win32 P/Invoke structs, PEB command-line & EnumWindows queries
│   ├── ReaperEngine.cs     # Window-zero evaluation, adaptive wait & zero-false-positive guards
│   └── TrayApp.cs          # System tray icon, SetWinEventHook message pump & autostart menu
├── scripts/
│   └── build.py            # Zero-dependency csc.exe build & self-test runner
├── legacy_python/          # Early Python prototype, 12 unit tests & batch scripts
└── .agents/                # Project-local AI agent skill (dev_chrome_killer) & on-demand rules
```
