#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""Build KillChrome_v2.exe from v2/src/*.cs with embedded .ico using .NET Framework 4.x csc.exe."""

from __future__ import annotations

import argparse
import os
from pathlib import Path
import shutil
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


def _cleanup_old_backups(stage_dir: Path) -> None:
    if not stage_dir.is_dir():
        return
    for stale in stage_dir.glob("*.old.*.exe"):
        try:
            stale.unlink()
        except OSError:
            pass


def _deploy_staged_binary(staged_exe: Path, out_exe: Path, stage_dir: Path) -> bool:
    """Replace out_exe atomically, moving any currently-running image aside on the same NTFS volume."""
    if out_exe.exists():
        try:
            out_exe.unlink()
        except PermissionError:
            backup = stage_dir / f"{out_exe.stem}.old.{os.getpid()}.exe"
            try:
                out_exe.rename(backup)
                print(f"[INFO] Moved in-use {out_exe.name} aside -> {backup}")
            except OSError as exc:
                print(f"[WARN] {out_exe.name} is locked by a running instance ({exc}).", file=sys.stderr)
                return False
    shutil.move(str(staged_exe), str(out_exe))
    return True


def build_v2_exe(v2_root: Path, project_root: Path, run_tests: bool = True, regen_icon: bool = False) -> int:
    src_dir = v2_root / "src"
    cs_files = sorted(src_dir.glob("*.cs"))
    if not cs_files:
        print(f"[ERROR] No .cs files found in {src_dir}", file=sys.stderr)
        return 1

    ico_path = v2_root / "assets" / "KillChrome_v2.ico"
    if regen_icon or not ico_path.exists():
        gen_script = v2_root / "scripts" / "gen_icon.py"
        if not gen_script.exists():
            print(f"[ERROR] Missing icon generator: {gen_script}", file=sys.stderr)
            return 1
        print("[ICON] Generating KillChrome_v2.ico ...")
        g_res = subprocess.run([sys.executable, str(gen_script)])
        if g_res.returncode != 0 or not ico_path.exists():
            print("[FAIL] Failed to generate KillChrome_v2.ico", file=sys.stderr)
            return 1

    stage_dir = v2_root / ".staging"
    stage_dir.mkdir(parents=True, exist_ok=True)
    _cleanup_old_backups(stage_dir)

    csc = find_csc()
    staged_exe = stage_dir / "KillChrome_v2.exe"
    out_exe = project_root / "KillChrome_v2.exe"

    cmd = [
        str(csc),
        "/nologo",
        "/target:winexe",
        "/platform:x64",
        "/optimize+",
        "/utf8output",
        f"/win32icon:{ico_path}",
        f"/out:{staged_exe}",
        "/reference:System.Windows.Forms.dll",
        "/reference:System.Drawing.dll",
        "/reference:System.Core.dll",
        *[str(p) for p in cs_files],
    ]

    print(f"[BUILD] Compiling {len(cs_files)} module(s) with icon -> {staged_exe.name}")
    res = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if res.stdout.strip():
        print(res.stdout.strip())
    if res.stderr.strip():
        print(res.stderr.strip(), file=sys.stderr)
    if res.returncode != 0:
        print(f"[FAIL] csc.exe exited with code {res.returncode}", file=sys.stderr)
        return res.returncode

    if run_tests:
        print("[TEST] Running --self-test on staged binary ...")
        t_res = subprocess.run([str(staged_exe), "--self-test"], capture_output=True, text=True, encoding="utf-8", errors="replace")
        if t_res.stdout.strip():
            print(t_res.stdout.strip())
        if t_res.stderr.strip():
            print(t_res.stderr.strip(), file=sys.stderr)
        if t_res.returncode != 0:
            print(f"[FAIL] --self-test exited with code {t_res.returncode}", file=sys.stderr)
            return t_res.returncode

    if not _deploy_staged_binary(staged_exe, out_exe, stage_dir):
        print(f"[STAGED] New verified build kept at: {staged_exe}")
        return 2

    print(f"[OK] Deployed {out_exe} ({out_exe.stat().st_size:,} bytes)")
    if run_tests:
        v_res = subprocess.run([str(out_exe), "--self-test"], capture_output=True, text=True, encoding="utf-8", errors="replace")
        if v_res.returncode != 0:
            print(v_res.stdout.strip())
            print(v_res.stderr.strip(), file=sys.stderr)
            return v_res.returncode
        print("[PASS] Verified deployed KillChrome_v2.exe --self-test.")

    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="Build KillChrome_v2.exe from v2/src/*.cs")
    parser.add_argument("--no-test", action="store_true", help="Skip --self-test after compiling.")
    parser.add_argument("--regen-icon", action="store_true", help="Regenerate KillChrome_v2.ico before compiling.")
    args = parser.parse_args()

    v2_root = Path(__file__).resolve().parent.parent
    project_root = v2_root.parent
    return build_v2_exe(v2_root, project_root, run_tests=not args.no_test, regen_icon=args.regen_icon)


if __name__ == "__main__":
    raise SystemExit(main())
