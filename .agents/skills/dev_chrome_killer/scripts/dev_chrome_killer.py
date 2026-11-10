#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""dev_chrome_killer.py - KillChrome project engineering, build, and Chrome KeepAlive probe CLI."""

from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import winreg

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
if hasattr(sys.stderr, "reconfigure"):
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")


def _find_project_root() -> Path:
    here = Path(__file__).resolve()
    for parent in here.parents:
        if (parent / "scripts" / "build.py").exists() or (parent / "src").is_dir():
            return parent
    return here.parents[4]


PROJECT_ROOT = _find_project_root()
RUN_REG_PATH = r"Software\Microsoft\Windows\CurrentVersion\Run"
POLICY_REG_PATHS = [
    (winreg.HKEY_LOCAL_MACHINE, r"Software\Policies\Google\Chrome"),
    (winreg.HKEY_CURRENT_USER, r"Software\Policies\Google\Chrome"),
]


def _local_appdata() -> Path:
    val = os.environ.get("LOCALAPPDATA")
    return Path(val) if val else Path.home() / "AppData" / "Local"


def _run_py_script(script_path: Path, args: list[str]) -> int:
    res = subprocess.run([sys.executable, str(script_path), *args])
    return res.returncode


def cmd_build(args: argparse.Namespace) -> int:
    build_script = PROJECT_ROOT / "scripts" / "build.py"
    if not build_script.exists():
        print(f"[ERROR] Missing build script: {build_script}", file=sys.stderr)
        return 1
    extra = ["--no-test"] if args.no_test else []
    return _run_py_script(build_script, extra)


def _read_reg_run() -> dict[str, str]:
    found: dict[str, str] = {}
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_REG_PATH, 0, winreg.KEY_READ) as key:
            idx = 0
            while True:
                try:
                    name, val, _ = winreg.EnumValue(key, idx)
                    if "chrome" in name.lower() or "chrome" in str(val).lower():
                        found[name] = str(val)
                    idx += 1
                except OSError:
                    break
    except OSError:
        pass
    return found


def cmd_status(args: argparse.Namespace) -> int:
    exe = PROJECT_ROOT / "KillChrome.exe"
    print("=== KillChrome Project Status ===")
    print(f"Project Root : {PROJECT_ROOT}")
    print(f"Executable   : {exe} ({'EXISTS' if exe.exists() else 'MISSING'})")

    run_entries = _read_reg_run()
    print(f"HKCU Run Chrome/KillChrome Entries ({len(run_entries)}):")
    for k, v in run_entries.items():
        print(f"  - {k}: {v}")

    if exe.exists():
        print("\n[Live Probe via KillChrome.exe --status]")
        res = subprocess.run([str(exe), "--status"], capture_output=True, text=True, encoding="utf-8", errors="replace")
        if res.stdout.strip():
            print(res.stdout.strip())
        if res.stderr.strip():
            print(res.stderr.strip(), file=sys.stderr)

    log_path = _local_appdata() / "KillChrome" / "killchrome.log"
    print(f"\nLog Tail ({log_path}):")
    if log_path.exists():
        lines = log_path.read_text(encoding="utf-8", errors="replace").splitlines()
        for line in lines[-args.lines :]:
            print(f"  {line}")
    else:
        print("  (No log file yet)")
    return 0


def _read_policy_value(name: str) -> dict[str, object]:
    out: dict[str, object] = {}
    for hive, path in POLICY_REG_PATHS:
        hive_name = "HKLM" if hive == winreg.HKEY_LOCAL_MACHINE else "HKCU"
        try:
            with winreg.OpenKey(hive, path, 0, winreg.KEY_READ) as key:
                val, _ = winreg.QueryValueEx(key, name)
                out[hive_name] = val
        except OSError:
            pass
    return out


def cmd_probe(args: argparse.Namespace) -> int:
    """Read-only diagnostic probe for Chrome KeepAlive / Glic / BackgroundMode changes."""
    user_data = _local_appdata() / "Google" / "Chrome" / "User Data"
    local_state = user_data / "Local State"
    debug_log = user_data / "chrome_debug.log"

    print("=== Chrome Upgrade & KeepAlive Probe (Read-Only) ===")
    print(f"Chrome User Data : {user_data} ({'EXISTS' if user_data.is_dir() else 'MISSING'})")

    if local_state.exists():
        try:
            data = json.loads(local_state.read_text(encoding="utf-8", errors="replace"))
            bg_mode = data.get("background_mode", {})
            glic = data.get("glic", {})
            info_cache = data.get("profile", {}).get("info_cache", {})
            glic_profiles = [
                prof for prof, cfg in info_cache.items() if isinstance(cfg, dict) and cfg.get("is_glic_eligible")
            ]
            print(f"Local State background_mode : {bg_mode}")
            print(f"Local State glic            : {glic}")
            print(f"Glic-eligible profiles      : {glic_profiles}")
        except Exception as exc:
            print(f"[WARN] Failed parsing Local State: {exc}")

    bg_policy = _read_policy_value("BackgroundModeEnabled")
    print(f"Policy BackgroundModeEnabled: {bg_policy or 'Not Set'}")

    autolaunch = {k: v for k, v in _read_reg_run().items() if k.startswith("GoogleChromeAutoLaunch")}
    print(f"Chrome HKCU AutoLaunch keys : {autolaunch or 'None'}")

    if debug_log.exists():
        lines = debug_log.read_text(encoding="utf-8", errors="replace").splitlines()
        tail = lines[-args.log_scan :]
        keepalive_hits = [
            ln for ln in tail if re.search(r"KeepAlive|kGlicView|status_icon|BackgroundMode", ln, re.IGNORECASE)
        ]
        print(f"chrome_debug.log KeepAlive hits (last {len(tail)} lines): {len(keepalive_hits)}")
        for hit in keepalive_hits[-15:]:
            print(f"  {hit}")
    else:
        print("chrome_debug.log            : Not Found")

    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="dev_chrome_killer",
        description="KillChrome engineering workflow: compile KillChrome.exe, inspect status, and probe Chrome KeepAlives.",
    )
    sub = parser.add_subparsers(dest="command", help="Available subcommands")

    p_build = sub.add_parser("build", help="Compile src/*.cs into KillChrome.exe and run --self-test.")
    p_build.add_argument("--no-test", action="store_true", help="Skip running --self-test after compile.")

    p_status = sub.add_parser("status", help="Inspect KillChrome.exe, HKCU Run, live Chrome windows, and log tail.")
    p_status.add_argument("--lines", type=int, default=12, help="Number of trailing log lines to show (default: 12).")

    p_probe = sub.add_parser("probe", help="Read-only probe of Chrome Local State, Glic, Policies, and KeepAlive logs.")
    p_probe.add_argument("--log-scan", type=int, default=800, help="Lines from end of chrome_debug.log to scan (default: 800).")

    return parser


def main() -> int:
    parser = build_parser()
    args = parser.parse_args()
    if not args.command:
        parser.print_help()
        return 0
    if args.command == "build":
        return cmd_build(args)
    if args.command == "status":
        return cmd_status(args)
    if args.command == "probe":
        return cmd_probe(args)
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
