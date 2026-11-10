# 📖 dev_chrome_killer CLI 參數與手冊 (CLI Manual)

> **導航指引**：日常操作優先執行 `py .agents/skills/dev_chrome_killer/scripts/dev_chrome_killer.py <subcommand> --help` 獲取即時參數。

---

## 一、 專案技能 CLI (`dev_chrome_killer.py`)

### 1. `build`（編譯並驗收）
```powershell
py .agents/skills/dev_chrome_killer/scripts/dev_chrome_killer.py build [--no-test]
```
- 呼叫 `scripts/build.py`，以系統內建 `.NET Framework 4.x` `csc.exe`（`/target:winexe /platform:x64 /optimize+`）將 `src/*.cs` 編譯為根目錄 `KillChrome.exe`。
- 預設編譯完會自動執行 `KillChrome.exe --self-test` 驗證 Win32 `EnumWindows` 與防誤殺護欄。
- ⚠️ 若當前桌面正運行著 `KillChrome.exe`，Windows 會鎖定執行檔導致覆寫失敗；需先從系統匣退出後再編譯。

### 2. `probe`（Chrome 升級 KeepAlive 探針）
```powershell
py .agents/skills/dev_chrome_killer/scripts/dev_chrome_killer.py probe [--log-scan 800]
```
- 純唯讀探查：解析 Chrome `Local State`（`background_mode`、`glic.launcher_enabled`、`is_glic_eligible`）、檢查 `HKCU Run` 是否存在 `GoogleChromeAutoLaunch_*`、`BackgroundModeEnabled` 政策，並掃描 `chrome_debug.log` 尾端的 `KeepAlive` / `kGlicView` 紀錄。

### 3. `status`（運行態巡檢）
```powershell
py .agents/skills/dev_chrome_killer/scripts/dev_chrome_killer.py status [--lines 12]
```
- 檢查 `KillChrome.exe` 產物是否存在、`HKCU Run` 自啟註冊、調用 `KillChrome.exe --status` 查看 Chrome 進程與可見視窗數，並印出 `%LOCALAPPDATA%\KillChrome\killchrome.log` 尾端紀錄。

---

## 二、 產出二進位檔旗標 (`KillChrome.exe`)

- 無參數（雙擊執行）：啟動右下角系統匣守護程式（含 `SetWinEventHook` + 自適應清理 + 舊 Python 守護偵測接管）。
- `--dry-run`：只寫入日誌 `DRYRUN`，不執行任何 `TerminateProcess`。
- `--status`：輸出目前登入 Session、Chrome 主進程與可見視窗數量後退出。
- `--self-test`：執行內建非 Mock Win32 視窗測試（`CreateWindowExW` + `EnumWindows` + `GW_OWNER`）與規則護欄單元驗證。
