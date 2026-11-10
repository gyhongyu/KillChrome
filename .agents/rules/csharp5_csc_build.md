---
globs: "src/**/*.cs"
trigger: model_decision
description: "C# 5 csc.exe 編譯與 WinForms 系統匣防坑規範"
---

# 🛡️ Csharp5 Csc Build 規範

<RULE[csharp5_csc_build_invariant]>
1. ⛔【嚴禁行為 (Anti-Pattern)】：
   - 使用 C# 6+ 語法（如 `$""` 插值、`?.`、`out var`、`=>`）、未帶 /platform:x64 編譯，或讓 NotifyIcon.Text 超過 63 字元
2. ✅【標準做法 (Standard Practice)】：
   - 嚴守 .NET 4.x C# 5 語法、透過 py scripts/build.py 以 /target:winexe /platform:x64 編譯並跑 --self-test，且確保 NotifyIcon.Text <= 63 字元
</RULE[csharp5_csc_build_invariant]>
