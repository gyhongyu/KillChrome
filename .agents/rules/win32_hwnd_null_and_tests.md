---
globs: "src/**/*.cs,legacy_python/**/*.py"
trigger: model_decision
description: "Win32 HWND/HANDLE 空值判斷與非 Mock 真實視窗測試規範"
---

# 🛡️ Win32 Hwnd Null And Tests 規範

<RULE[win32_hwnd_null_and_tests_invariant]>
1. ⛔【嚴禁行為 (Anti-Pattern)】：
   - 對 ctypes HWND/HANDLE 使用 != 0 判空（NULL 會回傳 None），或只靠 Mock 測試跳過真實 Win32 EnumWindows 驗證
2. ✅【標準做法 (Standard Practice)】：
   - 統一以真值或 IntPtr.Zero 判空，每次修改視窗過濾邏輯必執行真實 CreateWindowExW 非 Mock 測試
</RULE[win32_hwnd_null_and_tests_invariant]>
