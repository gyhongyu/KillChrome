---
trigger: model_decision
description: "當啟動 KillChrome 常駐測試、修改 Chrome 過濾邏輯或排查新版 Chrome KeepAlive 機制時"
---

# 🛡️ Chrome Guards And Desktop Context 規範

<RULE[chrome_guards_and_desktop_context_invariant]>
1. ⛔【嚴禁行為 (Anti-Pattern)】：
   - 從 AI 隔離終端直接啟動常駐進程接管桌面、移除自動化正則/CreationTicks/.crdownload 防護，或漏算跨虛擬桌面與最小化視窗
2. ✅【標準做法 (Standard Practice)】：
   - 請使用者從真實桌面啟動常駐測試；遇 Chrome 新版改版先以 probe 檢查 Local State 與 chrome_debug.log KeepAlive，嚴守不漏算視窗原則
</RULE[chrome_guards_and_desktop_context_invariant]>
