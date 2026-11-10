#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""Build KillChrome.exe from src/*.cs using built-in .NET Framework 4.x csc.exe."""

from __future__ import annotations

import argparse
import os
from pathlib import Path
import subprocess
import sys

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
if hasattr(sys.stderr, "reconfigure"):
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")


def find_csc() -> Path:
    sys_root = Path(os.environ.get("SystemRoot", r"C:\Windows"))
    candidates = [
        sys_root / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe",
        sys_root / "Microsoft.NET" / "Framework" / "v4.0.30319" / "csc.exe",
    ]
    for path in candidates:
        if path.exists():
            return path
    raise FileNotFoundError("Could not locate .NET Framework 4.x csc.exe.")


def build_exe(project_root: Path, run_tests: bool = True) -> int:
    src_dir = project_root / "src"
    cs_files = sorted(src_dir.glob("*.cs"))
    if not cs_files:
        print(f"[ERROR] No .cs files found in {src_dir}", file=sys.stderr)
        return 1

    csc = find_csc()
    out_exe = project_root / "KillChrome.exe"

    cmd = [
        str(csc),
        "/nologo",
        "/target:winexe",
        "/platform:x64",
        "/optimize+",
        "/utf8output",
        f"/out:{out_exe}",
        "/reference:System.Windows.Forms.dll",
        "/reference:System.Drawing.dll",
        "/reference:System.Core.dll",
        *[str(p) for p in cs_files],
    ]

    print(f"[BUILD] Compiling {len(cs_files)} module(s) -> {out_exe.name}")
    res = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if res.stdout.strip():
        print(res.stdout.strip())
    if res.stderr.strip():
        print(res.stderr.strip(), file=sys.stderr)
    if res.returncode != 0:
        print(f"[FAIL] csc.exe exited with code {res.returncode}", file=sys.stderr)
        return res.returncode

    print(f"[OK] Built {out_exe} ({out_exe.stat().st_size:,} bytes)")

    if run_tests:
        print("[TEST] Running KillChrome.exe --self-test ...")
        t_res = subprocess.run([str(out_exe), "--self-test"], capture_output=True, text=True, encoding="utf-8", errors="replace")
        if t_res.stdout.strip():
            print(t_res.stdout.strip())
        if t_res.stderr.strip():
            print(t_res.stderr.strip(), file=sys.stderr)
        if t_res.returncode != 0:
            print(f"[FAIL] --self-test exited with code {t_res.returncode}", file=sys.stderr)
            return t_res.returncode

    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="Build KillChrome.exe from src/*.cs")
    parser.add_argument("--no-test", action="store_true", help="Skip --self-test after compiling.")
    args = parser.parse_args()

    project_root = Path(__file__).resolve().parent.parent
    return build_exe(project_root, run_tests=not args.no_test)


if __name__ == "__main__":
    raise SystemExit(main())

