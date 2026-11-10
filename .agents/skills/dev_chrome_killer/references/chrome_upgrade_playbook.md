# 🔧 Chrome 升級後出現異常的排查手冊 (Chrome Upgrade Playbook)

當未來 Google Chrome 更新版本後，若發生「關閉視窗後進程又殘留」或「打開新視窗被誤殺」，請依以下步驟排查：

---

## 情境 A：關閉視窗後進程仍殘留（沒被清掉）

1. **執行 KeepAlive 探針**：
   ```powershell
   py .agents/skills/dev_chrome_killer/scripts/dev_chrome_killer.py probe
   ```
   檢查是否有新版常駐開關（類似 Chrome 157 新增的 `glic.launcher_enabled` / `kGlicView`）或新註冊的 `HKCU Run` 自啟項。
2. **查看即時 Chrome 視窗與進程狀態**（確認是否在桌面看到幽靈可見視窗）：
   ```powershell
   .\KillChrome.exe --status
   ```
   - 若顯示 `visible_windows >= 1` 但畫面上看不到視窗：代表新版 Chrome 新增了具備 `WS_VISIBLE`、無 Owner、且非 `WS_EX_TOOLWINDOW` 的隱藏輔助 `Chrome_WidgetWin_1` 視窗。
   - **處置**：在真實桌面開啟隱藏視窗的幾何資訊檢查（如 `GetWindowRect` 是否寬高為 0x0 幽靈窗或特定標題），確認無誤後才在 `src/Win32Native.cs` 謹慎新增過濾條件，並補充 `--self-test` 測試案例。
3. **檢查是否有誤觸自動化白名單**：
   查看 `%LOCALAPPDATA%\KillChrome\killchrome.log` 確認目標主進程命令列是否意外命中 `ExcludeRegex`。

---

## 情境 B：正常打開 Chrome / PWA 卻被誤殺

1. **先驗證啟動來源是否處於真實桌面**：
   確認 `KillChrome.exe` 是由 Windows 桌面 / `HKCU Run` 啟動，而非從 AI 代理隔離終端啟動（隔離終端看不見 `WinSta0\Default` 視窗）。
2. **檢查 Chrome 新版視窗類別名是否改變**：
   執行 `.\KillChrome.exe --status`，若您明確開著 Chrome 視窗但輸出卻顯示 `visible_windows=0`，極可能是 Chromium 改了頂層視窗類別名（不再是 `Chrome_WidgetWin_1`）。
   - **處置**：在真實桌面查明新類別名後，更新 `src/Win32Native.cs` 與 `src/TrayApp.cs` 的類別判斷（及 `ReaperEngine.cs` 複核條件），執行 `py scripts/build.py` 編譯並通過 `--self-test`。

