# Google Chrome 視窗溢出桌面與崩潰還原彈窗實戰排障指南

本指南詳細記錄 Windows 環境下 Google Chrome 出現「視窗啟動自動跑到桌面外（多螢幕殘留）」以及「連鎖引發 Restore pages? Chrome didn't shut down correctly 彈窗」的根本技術原理、排查思路、致命踩坑點與一鍵自癒方案。

---

## 一、問題現象總覽

### 狀況 A：視窗啟動自動跑到螢幕右側／外面
* **現象**：點擊 Chrome 捷徑開啟後，視窗部分或完全超出螢幕可視區域（特別是右側），即使最大化再關閉、重開後依然跑到外面。
* **觸發原因**：
  1. **多螢幕拔除殘留**：先前接過副螢幕（通常位於右側），斷開連線後 Windows 11 或 Chrome 的快取未重設，持續將視窗渲染到「幽靈螢幕」的座標。
  2. **視窗座標記憶固化**：Chrome 內部 `Local State` 與 Profile 下的 `Preferences` 記錄了關閉前的 `window_placement` 座標 (`left`, `top`, `right`, `bottom`)，若關閉時存在背景進程，會把錯誤座標死鎖在檔案中。

### 狀況 B：無限彈出「Restore pages? Chrome didn't shut down correctly」
* **現象**：啟動 Chrome 時右上角不斷跳出「還原分頁？Chrome 沒有正確關閉」的提示氣泡。
* **觸發原因**：
  1. Profile 目錄下的 `Preferences` JSON 檔案中，`exit_type` 被標記為 `"Crashed"` 且 `exited_cleanly` 為 `false`。
  2. **踩坑連鎖反應**：為了解決狀況 A 而貿然將 `Local State` 或 `Preferences` 設為「唯讀」，導致 Chrome 在每次正常退出時無法完成結案寫入，下次開啟時**百分之百被系統判定為異常崩潰**。

---

## 二、關鍵踩坑記錄（避坑指南）

> [!CAUTION]
> **切勿隨意將 Chrome 設定檔（如 `Local State` / `Preferences`）設為「唯讀 (Read-only)」！**
> 雖然將 `Local State` 設為唯讀能強行阻止 Chrome 更新跑偏的視窗坐標，但代價是破壞了 Chrome 的退出握手協議。Chrome 無法寫入乾淨退出標記，會導致**每次啟動都彈出 Crashed 崩潰還原視窗**，治標不治本且產生嚴重副作用。

> [!WARNING]
> **`--start-maximized` 啟動參數為何常失效？**
> 1. 當 Chrome 有擴充功能或背景應用程式在 Windows 系統匣常駐時，透過捷徑開啟只會喚醒已存在的背景主進程，命令列參數會被直接丟棄。
> 2. Chromium 內部若讀取到損毀的崩潰狀態 (`Crashed`)，在部分 Windows 11 版本會優先觸發恢復機制，忽略視窗尺寸參數。

---

## 三、標準排查與修復步驟

### 第一步：視窗跑偏時的快速拉回（免刪檔）

若當前視窗卡在螢幕外，不要強制結束工作，請使用 Windows 系統熱鍵拉回並正規關閉：

1. **Windows 貼齊大法（最推薦）**：
   * 點選工作列上的 Chrome 圖示，確保視窗取得焦點。
   * 連續按下鍵盤 **`Win` + `←`（向左方向鍵）** 1～2 次，強制將視窗貼齊到當前螢幕左半部。
2. **Win32 移動指令**：
   * 按 **`Alt` + `Space`**，再按字母 **`M`**（移動）。
   * 按一下鍵盤 **`←`** 鍵，接著移動滑鼠，視窗就會直接黏在滑鼠游標上，移到中央點擊左鍵放下。
3. **拉回後的關鍵動作**：
   * 拖曳視窗至畫面正中央，並按右上角 **`X`** 正常關閉一次，讓 Chrome 正確寫入有效坐標。

---

### 第二步：一勞永逸解決視窗跑偏（Windows 捷徑原生屬性）

不要依賴命令列參數，改用 Windows 核心層級的 `ShowWindow(SW_MAXIMIZE)`：

1. 在桌面 Chrome 捷徑上按 **右鍵 →「內容」**。
2. 切換到 **「捷徑」** 標籤頁。
3. 找到 **「執行 (Run)」** 下拉選單（預設為「標準視窗」）。
4. 改選為 **「最大化 (Maximized)」**。
5. 點擊「套用」並「確定」。
   *(以此方式啟動，Windows API 會在 Chrome 讀取坐標前強制展開，徹底覆蓋偏掉的歷史座標。)*

---

### 第三步：徹底根除「Restore pages 崩潰彈窗」（多 Profile 一鍵自癒腳本）

當擁有多個 Profile（Default、Profile 1、Profile 2...）時，手動查找修改幾乎不可能。可直接使用 PowerShell 遍歷所有 Profile 進行批量自我修復。

#### 執行步驟：
1. 關閉所有 Chrome 視窗（工作管理員確認無殘留 `chrome.exe`）。
2. 若先前曾將 `Local State` 設為唯讀，**請先取消勾選唯讀**：
   * 路徑：`%localappdata%\Google\Chrome\User Data\Local State`
3. 以系統管理員身分開啟 PowerShell，執行以下修復腳本：

```powershell
# 自動遍歷所有 Profile 的 Preferences 檔，將 Crashed 狀態全面清除
Get-ChildItem -Path "$env:LOCALAPPDATA\Google\Chrome\User Data" -Filter "Preferences" -Recurse | ForEach-Object {
    $content = Get-Content $_.FullName -Raw -Encoding UTF8
    if ($content -match '"exit_type":"Crashed"') {
        $content = $content -replace '"exit_type":"Crashed"', '"exit_type":"none"'
        $content = $content -replace '"exited_cleanly":false', '"exited_cleanly":true'
        [System.IO.File]::WriteAllText($_.FullName, $content, [System.Text.Encoding]::UTF8)
        Write-Host "已修復: $($_.FullName)" -ForegroundColor Green
    }
}
```

---

### 第四步：關閉 Chrome 背景常駐（防止幽靈進程再次寫入髒狀態）

為了防止每次關閉瀏覽器時背景進程卡死造成退出失敗：
1. 打開 Chrome，點擊右上角選單（三個點）→ **「設定」**。
2. 左側選擇 **「系統」**。
3. 將 **「Google Chrome 關閉時繼續執行背景應用程式」** 切換為 **關閉**。
4. 左側選擇 **「起始畫面」**，確保選擇 **「開啟新分頁」**，避免開啟時嘗試加載舊 Session 引發連鎖問題。

---

## 四、架構技術原理總結

| 層級 | 機制說明 | 建議解法 |
| :--- | :--- | :--- |
| **Windows 視窗管理器** | 拔除副螢幕後未刷新虛擬桌面矩陣，依舊分發右側像素坐標 | 捷徑屬性改設 `Maximized`；或透過 `Win + ←` 熱鍵拉回重寫 |
| **Chromium 全域狀態 (`Local State`)** | 保存全域硬體加速、顯示卡環境與多螢幕佈局快取 | **嚴禁設為唯讀**；若嚴重錯亂可直接刪除讓其重新生成 |
| **Profile 偏好 (`Preferences`)** | 保存分頁狀態、`exit_type` 及視窗擺放 (`window_placement`) | 使用自動化腳本批次將 `Crashed` 置換為 `none`，杜絕彈窗 |
