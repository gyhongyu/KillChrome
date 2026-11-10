# -*- coding: utf-8 -*-
"""KillChrome - Event-driven, zero-false-positive Chrome lifecycle watcher for Windows.

Design goals:
1. Never kill while ANY Chrome or PWA window is open (including minimized or
   windows on other Win11 virtual desktops).
2. Zero hardcoded multi-minute timers or heavy polling: reacts immediately via
   Win32 SetWinEventHook + kernel WaitForSingleObject + CPU idle probe.
3. Strict zero-false-positive guardrails:
   - Same interactive Windows Session only (never runs in Session 0).
   - Automatic exclusion for headless / DevTools / Playwright / Puppeteer / Selenium.
   - Foreground window watchdog.
   - Active download (.crdownload) guard.
   - Exact FILETIME creation-tick verification to prevent PID recycling accidents.
"""

from __future__ import annotations

import argparse
import ctypes
from ctypes import wintypes
from dataclasses import dataclass
import logging
from logging.handlers import RotatingFileHandler
import os
from pathlib import Path
import re
import subprocess
import sys
import threading
import time
from typing import Dict, List, Optional, Sequence, Set, Tuple
import winreg

import win32_native as w32


# ============================================================================
# Configuration & Constants
# ============================================================================

APP_NAME = "KillChrome"
RUN_REG_PATH = r"Software\Microsoft\Windows\CurrentVersion\Run"

EXCLUDE_CMDLINE_RE = re.compile(
    r"--headless|--remote-debugging|--enable-automation|--test-type|"
    r"--remote-allow-origins|--load-extension|--disable-extensions-except|"
    r"playwright|puppeteer|selenium|chromedriver|webdriver|mcp-chrome",
    re.IGNORECASE,
)

# Timing constants (adaptive kernel waits, NOT a dumb 45s countdown timer)
GRACEFUL_WAIT_MS = 1500         # Wait on OS process handle for Chrome's own exit
CPU_SAMPLE_MS = 350             # CPU activity probe window
CPU_BUSY_THRESHOLD_PCT = 3.0    # Wait briefly if Chrome is still flushing disk
MAX_BUSY_EXTENSION_SEC = 5.0    # Hard cap for busy shutdown extension
CHILD_EXIT_WAIT_MS = 1200       # Wait for Chromium sandbox Job Object teardown
SILENT_MIN_AGE_SEC = 12.0       # Minimum age before catching silent --no-startup-window
EVENT_MIN_AGE_SEC = 2.0         # Minimum age when triggered by window close event
TIMER_FALLBACK_MS = 5000        # Lightweight safety check for windowless boot Chrome
DOWNLOAD_GUARD_SEC = 15.0       # Skip if a .crdownload file changed recently
DRYRUN_COOLDOWN_SEC = 25.0      # Prevent dry-run log flooding


@dataclass(frozen=True)
class ReaperConfig:
    dry_run: bool = False
    graceful_wait_ms: int = GRACEFUL_WAIT_MS
    max_busy_sec: float = MAX_BUSY_EXTENSION_SEC
    silent_min_age_sec: float = SILENT_MIN_AGE_SEC
    event_min_age_sec: float = EVENT_MIN_AGE_SEC
    download_guard_sec: float = DOWNLOAD_GUARD_SEC


def get_log_path() -> Path:
    local_app_data = os.environ.get("LOCALAPPDATA")
    base = Path(local_app_data) if local_app_data else Path.home() / "AppData" / "Local"
    log_dir = base / APP_NAME
    log_dir.mkdir(parents=True, exist_ok=True)
    return log_dir / "killchrome.log"


def setup_logger(verbose: bool = False) -> logging.Logger:
    logger = logging.getLogger(APP_NAME)
    if logger.handlers:
        return logger

    logger.setLevel(logging.DEBUG if verbose else logging.INFO)
    fmt = logging.Formatter("%(asctime)s  [%(levelname)s]  %(message)s", "%Y-%m-%d %H:%M:%S")

    file_handler = RotatingFileHandler(
        get_log_path(), maxBytes=2 * 1024 * 1024, backupCount=3, encoding="utf-8"
    )
    file_handler.setFormatter(fmt)
    logger.addHandler(file_handler)

    if sys.stdout is not None:
        if hasattr(sys.stdout, "reconfigure"):
            try:
                sys.stdout.reconfigure(encoding="utf-8", errors="replace")
            except Exception:
                pass
        stream_handler = logging.StreamHandler(sys.stdout)
        stream_handler.setFormatter(fmt)
        logger.addHandler(stream_handler)

    return logger


# ============================================================================
# Pure Inspection & Guardrail Helpers
# ============================================================================


def is_main_browser_process(proc: w32.ProcessSnapshot, current_session: int) -> bool:
    """Return True only if proc is a readable Chrome browser main process in our session."""
    if proc.session_id != current_session:
        return False
    if not proc.command_line or proc.creation_ticks is None:
        # Fail-safe: unreadable command line or creation time -> never kill
        return False
    return re.search(r"(?:^|\s)--type=", proc.command_line) is None


def is_excluded_browser(command_line: str) -> bool:
    """Return True if this Chrome instance is used for automation/debugging/headless."""
    return bool(EXCLUDE_CMDLINE_RE.search(command_line))


def process_age_seconds(creation_ticks: int, now_ticks: Optional[int] = None) -> float:
    if now_ticks is None:
        now_ticks = w32.get_system_time_ticks()
    return max(0.0, (now_ticks - creation_ticks) / 10_000_000.0)


def has_recent_crdownload(max_age_sec: float = DOWNLOAD_GUARD_SEC) -> bool:
    """Return True if user's Downloads folder has an active .crdownload file."""
    downloads_dir = Path.home() / "Downloads"
    if not downloads_dir.is_dir():
        return False
    now = time.time()
    try:
        for path in downloads_dir.glob("*.crdownload"):
            try:
                if now - path.stat().st_mtime <= max_age_sec:
                    return True
            except OSError:
                continue
    except OSError:
        return True  # Fail-safe
    return False


def collect_process_tree(
    root: w32.ProcessSnapshot, all_procs: Sequence[w32.ProcessSnapshot]
) -> List[w32.ProcessSnapshot]:
    """BFS over snapshot to find all descendant chrome.exe processes of root."""
    if root.creation_ticks is None:
        return []

    children: List[w32.ProcessSnapshot] = []
    seen: Set[int] = {root.pid}
    queue: List[int] = [root.pid]
    idx = 0

    while idx < len(queue):
        cur_pid = queue[idx]
        idx += 1
        for proc in all_procs:
            if proc.pid in seen or proc.ppid != cur_pid:
                continue
            if proc.creation_ticks is None or proc.creation_ticks < root.creation_ticks:
                continue
            seen.add(proc.pid)
            children.append(proc)
            queue.append(proc.pid)

    return children


def measure_tree_cpu_percent(pids: Sequence[int], sample_ms: int = CPU_SAMPLE_MS) -> float:
    """Measure normalized CPU usage % across a set of PIDs."""
    if not pids:
        return 0.0
    t0 = time.perf_counter()
    c0 = w32.sample_pids_cpu_ticks(list(pids))
    time.sleep(sample_ms / 1000.0)
    t1 = time.perf_counter()
    c1 = w32.sample_pids_cpu_ticks(list(pids))
    elapsed_ticks = max(1.0, (t1 - t0) * 10_000_000.0)
    cpu_cores = max(1, os.cpu_count() or 1)
    delta_ticks = max(0, c1 - c0)
    return (delta_ticks / (elapsed_ticks * cpu_cores)) * 100.0


def format_mb(num_bytes: int) -> str:
    return f"{num_bytes / (1024 * 1024):.1f} MB"


# ============================================================================
# Adaptive Reaper Engine
# ============================================================================


class ChromeReaperEngine:
    """Event-driven watcher & adaptive reaper for orphaned Chrome processes."""

    def __init__(self, config: ReaperConfig, logger: logging.Logger) -> None:
        self.config = config
        self.logger = logger
        self.session_id = w32.get_current_session_id()
        self._lock = threading.Lock()
        self._show_seq = 0
        self._known_hwnds: Set[int] = set()
        self._pids_with_window: Dict[int, float] = {}
        self._dryrun_cooldown: Dict[Tuple[int, int], float] = {}

    def register_hwnd(self, hwnd: int, pid: int = 0, is_show: bool = False) -> None:
        with self._lock:
            self._known_hwnds.add(hwnd)
            if pid > 0:
                self._pids_with_window[pid] = time.monotonic()
            if is_show:
                self._show_seq += 1

    def is_known_hwnd(self, hwnd: int) -> bool:
        with self._lock:
            return hwnd in self._known_hwnds

    def pop_known_hwnd(self, hwnd: int) -> bool:
        with self._lock:
            if hwnd in self._known_hwnds:
                self._known_hwnds.discard(hwnd)
                return True
            return False

    def sync_visible_windows(
        self, windows_by_pid: Dict[int, List[w32.VisibleWindowInfo]], live_pids: Set[int]
    ) -> None:
        now = time.monotonic()
        with self._lock:
            for pid, wins in windows_by_pid.items():
                if wins:
                    self._pids_with_window[pid] = now
                    for w in wins:
                        self._known_hwnds.add(w.hwnd)
            for pid in list(self._pids_with_window):
                if pid not in live_pids:
                    del self._pids_with_window[pid]
            if len(self._known_hwnds) > 200:
                self._known_hwnds = {h for h in self._known_hwnds if w32.user32.IsWindow(h)}

    def has_pid_shown_window(self, pid: int) -> bool:
        with self._lock:
            return pid in self._pids_with_window

    def get_show_seq(self) -> int:
        with self._lock:
            return self._show_seq

    def _is_in_dryrun_cooldown(self, key: Tuple[int, int]) -> bool:
        last = self._dryrun_cooldown.get(key)
        return last is not None and (time.monotonic() - last) < DRYRUN_COOLDOWN_SEC

    def _can_touch_candidate(
        self,
        main: w32.ProcessSnapshot,
        windows_by_pid: Dict[int, List[w32.VisibleWindowInfo]],
        trigger_source: str,
        now_ticks: int,
    ) -> Tuple[bool, str]:
        assert main.creation_ticks is not None
        assert main.command_line is not None

        if is_excluded_browser(main.command_line):
            return False, "excluded_automation_or_headless"

        if windows_by_pid.get(main.pid):
            return False, "has_visible_windows"

        age = process_age_seconds(main.creation_ticks, now_ticks)
        # Only use fast event_min_age_sec if this Chrome PID actually had a visible window;
        # newly launching Chrome without any painted window yet always gets silent_min_age_sec.
        if trigger_source == "win_event" and self.has_pid_shown_window(main.pid):
            min_age = self.config.event_min_age_sec
        else:
            min_age = self.config.silent_min_age_sec

        if age < min_age:
            return False, f"too_young ({age:.1f}s < {min_age:.1f}s)"

        return True, "candidate"

    def _verify_still_idle_and_windowless(
        self, main: w32.ProcessSnapshot, tree: Sequence[w32.ProcessSnapshot]
    ) -> Tuple[bool, str]:
        windows_by_pid = w32.enumerate_visible_chrome_windows()
        if windows_by_pid.get(main.pid):
            return False, "window_reappeared"

        fg_pid = w32.get_foreground_pid()
        tree_pids = {main.pid} | {c.pid for c in tree}
        if fg_pid in tree_pids:
            return False, "foreground_owned_by_chrome"

        if has_recent_crdownload(self.config.download_guard_sec):
            return False, "active_crdownload"

        return True, "ok"

    def evaluate_once(self, trigger_source: str = "timer") -> int:
        """Inspect running Chrome instances and clean any confirmed windowless trees.

        Returns number of browser trees terminated (or would-terminate in dry-run).
        """
        if self.session_id is None or self.session_id == 0:
            self.logger.error("Refusing to run in Session 0 or unknown session.")
            return 0

        procs = w32.snapshot_processes("chrome.exe")
        if not procs:
            self._dryrun_cooldown.clear()
            return 0

        mains = [p for p in procs if is_main_browser_process(p, self.session_id)]
        if not mains:
            return 0

        windows_by_pid = w32.enumerate_visible_chrome_windows()
        engine_live_pids = {p.pid for p in mains}
        self.sync_visible_windows(windows_by_pid, engine_live_pids)
        now_ticks = w32.get_system_time_ticks()
        acted_count = 0

        for main in mains:
            assert main.creation_ticks is not None
            key = (main.pid, main.creation_ticks)

            eligible, reason = self._can_touch_candidate(
                main, windows_by_pid, trigger_source, now_ticks
            )
            if not eligible:
                continue

            if self.config.dry_run and self._is_in_dryrun_cooldown(key):
                continue

            tree = collect_process_tree(main, procs)
            ok, guard_reason = self._verify_still_idle_and_windowless(main, tree)
            if not ok:
                self.logger.debug("Skipped main=%d: %s", main.pid, guard_reason)
                continue

            show_seq_before = self.get_show_seq()

            # Adaptive Step 1: Kernel wait on Chrome's own graceful shutdown
            if trigger_source == "win_event":
                exited_naturally = w32.wait_process_exit(
                    main.pid, main.creation_ticks, self.config.graceful_wait_ms
                )
                if exited_naturally:
                    self.logger.info(
                        "Chrome main=%d exited gracefully on its own within %dms.",
                        main.pid,
                        self.config.graceful_wait_ms,
                    )
                    continue

            # Re-snapshot after graceful wait (aborts immediately if tab-detached or window reopened)
            if self.get_show_seq() != show_seq_before:
                self.logger.debug("Aborted main=%d: new Chrome window shown.", main.pid)
                continue

            procs_after = w32.snapshot_processes("chrome.exe")
            main_after = next(
                (
                    p
                    for p in procs_after
                    if p.pid == main.pid and p.creation_ticks == main.creation_ticks
                ),
                None,
            )
            if main_after is None:
                continue

            tree_after = collect_process_tree(main_after, procs_after)
            ok, guard_reason = self._verify_still_idle_and_windowless(main_after, tree_after)
            if not ok:
                self.logger.debug("Aborted main=%d after wait: %s", main.pid, guard_reason)
                continue

            # Adaptive Step 2: If Chrome is busy flushing disks, give brief beats up to cap
            busy_start = time.monotonic()
            while (time.monotonic() - busy_start) < self.config.max_busy_sec:
                pids_to_check = [main_after.pid] + [c.pid for c in tree_after]
                cpu_pct = measure_tree_cpu_percent(pids_to_check, CPU_SAMPLE_MS)
                if cpu_pct < CPU_BUSY_THRESHOLD_PCT:
                    break
                self.logger.debug(
                    "Chrome main=%d CPU=%.1f%% (flushing), waiting briefly...",
                    main_after.pid,
                    cpu_pct,
                )
                if w32.wait_process_exit(main_after.pid, main_after.creation_ticks, 450):
                    main_after = None
                    break
                if self.get_show_seq() != show_seq_before:
                    main_after = None
                    break
                procs_after = w32.snapshot_processes("chrome.exe")
                main_after = next(
                    (
                        p
                        for p in procs_after
                        if p.pid == main.pid and p.creation_ticks == main.creation_ticks
                    ),
                    None,
                )
                if main_after is None:
                    break
                tree_after = collect_process_tree(main_after, procs_after)
                ok, _ = self._verify_still_idle_and_windowless(main_after, tree_after)
                if not ok:
                    main_after = None
                    break

            if main_after is None:
                continue

            # Final microsecond safety check before taking action
            ok, guard_reason = self._verify_still_idle_and_windowless(main_after, tree_after)
            if not ok or self.get_show_seq() != show_seq_before:
                self.logger.debug("Aborted main=%d at final gate: %s", main.pid, guard_reason)
                continue

            total_ram = main_after.ram_bytes + sum(c.ram_bytes for c in tree_after)

            if self.config.dry_run:
                self.logger.info(
                    "DRYRUN would terminate main=%d children=%d ram=%s trigger=%s cmd=%s",
                    main_after.pid,
                    len(tree_after),
                    format_mb(total_ram),
                    trigger_source,
                    main_after.command_line,
                )
                self._dryrun_cooldown[key] = time.monotonic()
                acted_count += 1
                continue

            # Execute verified termination: main first -> wait on sandbox Job -> sweep leftovers
            self.logger.info(
                "CLEANUP terminating main=%d children=%d ram=%s trigger=%s cmd=%s",
                main_after.pid,
                len(tree_after),
                format_mb(total_ram),
                trigger_source,
                main_after.command_line,
            )
            killed_main = w32.terminate_pid_verified(main_after.pid, main_after.creation_ticks)
            if not killed_main:
                self.logger.warning("Failed or skipped terminating main=%d (already exited?).", main_after.pid)

            child_targets = [
                (c.pid, c.creation_ticks) for c in tree_after if c.creation_ticks is not None
            ]
            w32.wait_multiple_processes_exit(child_targets, CHILD_EXIT_WAIT_MS)

            swept = 0
            for c_pid, c_ticks in child_targets:
                if w32.terminate_pid_verified(c_pid, c_ticks):
                    swept += 1

            self.logger.info(
                "CLEANUP complete main=%d swept_leftovers=%d freed~=%s",
                main_after.pid,
                swept,
                format_mb(total_ram),
            )
            acted_count += 1

        return acted_count


# ============================================================================
# Win32 Event-Driven Daemon Loop
# ============================================================================


def run_daemon(config: ReaperConfig, logger: logging.Logger) -> int:
    mutex = w32.acquire_single_instance_mutex()
    if not mutex:
        logger.warning("Another KillChrome daemon instance is already running. Exiting.")
        return 0

    engine = ChromeReaperEngine(config, logger)
    stop_event = threading.Event()
    wakeup_event = threading.Event()
    trigger_lock = threading.Lock()
    pending_trigger = {"source": "timer"}

    def _signal_worker(source: str) -> None:
        with trigger_lock:
            # win_event takes precedence over timer fallback
            if source == "win_event" or pending_trigger["source"] != "win_event":
                pending_trigger["source"] = source
        wakeup_event.set()

    def _worker_loop() -> None:
        while not stop_event.is_set():
            wakeup_event.wait()
            if stop_event.is_set():
                break
            wakeup_event.clear()
            with trigger_lock:
                src = pending_trigger["source"]
                pending_trigger["source"] = "timer"
            try:
                engine.evaluate_once(trigger_source=src)
            except Exception as exc:
                logger.exception("Unhandled error during evaluate_once: %s", exc)

    worker = threading.Thread(target=_worker_loop, name="KillChromeWorker", daemon=True)
    worker.start()

    def _win_event_callback(
        _hook: int,
        event: int,
        hwnd: int,
        id_object: int,
        id_child: int,
        _thread_id: int,
        _event_time: int,
    ) -> None:
        if id_object != w32.OBJID_WINDOW or id_child != w32.CHILDID_SELF or not hwnd:
            return
        if event in (0x8000, w32.EVENT_OBJECT_SHOW):  # EVENT_OBJECT_CREATE or SHOW
            if w32.get_window_class(hwnd) == "Chrome_WidgetWin_1":
                pid = w32.get_window_pid(hwnd)
                engine.register_hwnd(hwnd, pid=pid, is_show=(event == w32.EVENT_OBJECT_SHOW))
            return
        if event == w32.EVENT_OBJECT_HIDE:
            if engine.is_known_hwnd(hwnd) or w32.get_window_class(hwnd) == "Chrome_WidgetWin_1":
                _signal_worker("win_event")
            return
        if event == w32.EVENT_OBJECT_DESTROY:
            if engine.pop_known_hwnd(hwnd):
                _signal_worker("win_event")

    cb = w32.WINEVENTPROC(_win_event_callback)
    hook = w32.user32.SetWinEventHook(
        0x8000,  # EVENT_OBJECT_CREATE
        w32.EVENT_OBJECT_HIDE,
        0,
        cb,
        0,
        0,
        w32.WINEVENT_OUTOFCONTEXT | w32.WINEVENT_SKIPOWNPROCESS,
    )
    if not hook:
        logger.error("Failed to install SetWinEventHook.")
        w32.close_handle(mutex)
        return 1

    timer_id = w32.user32.SetTimer(None, 0, TIMER_FALLBACK_MS, None)

    logger.info(
        "KillChrome daemon started (dry_run=%s, session=%s, graceful_wait=%dms, max_busy=%.1fs)",
        config.dry_run,
        engine.session_id,
        config.graceful_wait_ms,
        config.max_busy_sec,
    )

    # Initial startup sweep (catches --no-startup-window left over before daemon started)
    _signal_worker("timer")

    msg = wintypes.MSG()
    try:
        while True:
            ret = w32.user32.GetMessageW(ctypes.byref(msg), None, 0, 0)
            if ret <= 0:
                break
            if msg.message == w32.WM_TIMER:
                _signal_worker("timer")
            w32.user32.TranslateMessage(ctypes.byref(msg))
            w32.user32.DispatchMessageW(ctypes.byref(msg))
    except KeyboardInterrupt:
        logger.info("Received Ctrl+C, shutting down KillChrome daemon.")
    finally:
        stop_event.set()
        wakeup_event.set()
        if timer_id:
            w32.user32.KillTimer(None, timer_id)
        w32.user32.UnhookWinEvent(hook)
        w32.close_handle(mutex)

    return 0


# ============================================================================
# Status & HKCU Run Autostart Management
# ============================================================================


def _resolve_pythonw() -> str:
    exe = Path(sys.executable)
    candidate = exe.parent / "pythonw.exe"
    if candidate.exists():
        return str(candidate)
    return "pythonw.exe"


def get_autostart_command() -> Optional[str]:
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_REG_PATH, 0, winreg.KEY_READ) as key:
            val, _ = winreg.QueryValueEx(key, APP_NAME)
            return str(val)
    except OSError:
        return None


def find_running_daemons() -> List[w32.ProcessSnapshot]:
    my_pid = os.getpid()
    py_procs = w32.snapshot_processes("python.exe") + w32.snapshot_processes("pythonw.exe")
    return [
        p
        for p in py_procs
        if p.pid != my_pid
        and p.command_line
        and "killchrome.py" in p.command_line.lower()
        and "daemon" in p.command_line.lower()
    ]


def stop_running_daemons() -> int:
    stopped = 0
    for p in find_running_daemons():
        if p.creation_ticks is not None and w32.terminate_pid_verified(p.pid, p.creation_ticks):
            stopped += 1
    return stopped


def start_background_daemon(dry_run: bool = False) -> None:
    pythonw = _resolve_pythonw()
    script_path = Path(__file__).resolve()
    args = [pythonw, str(script_path), "daemon"]
    if dry_run:
        args.append("--dry-run")
    subprocess.Popen(args, creationflags=0x00000200)


def install_autostart(dry_run: bool = False, start_now: bool = True) -> None:
    pythonw = _resolve_pythonw()
    script_path = Path(__file__).resolve()
    flag = " --dry-run" if dry_run else ""
    cmd = f'"{pythonw}" "{script_path}" daemon{flag}'

    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_REG_PATH, 0, winreg.KEY_SET_VALUE) as key:
        winreg.SetValueEx(key, APP_NAME, 0, winreg.REG_SZ, cmd)
    print(f"[OK] Registered HKCU Run '{APP_NAME}': {cmd}")

    if start_now:
        stopped = stop_running_daemons()
        if stopped:
            print(f"[INFO] Replaced {stopped} previous daemon instance(s).")
        start_background_daemon(dry_run=dry_run)
        print("[OK] Launched KillChrome background daemon via pythonw.exe.")


def uninstall_autostart(stop_running: bool = True) -> None:
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_REG_PATH, 0, winreg.KEY_SET_VALUE) as key:
            winreg.DeleteValue(key, APP_NAME)
        print(f"[OK] Removed HKCU Run '{APP_NAME}'.")
    except FileNotFoundError:
        print(f"[INFO] HKCU Run '{APP_NAME}' was not registered.")

    if stop_running:
        stopped = stop_running_daemons()
        print(f"[OK] Stopped running KillChrome daemon instances: {stopped}")


def restart_daemon(dry_run: bool = False) -> None:
    stopped = stop_running_daemons()
    print(f"[INFO] Stopped {stopped} running daemon instance(s).")
    start_background_daemon(dry_run=dry_run)
    print("[OK] Started fresh KillChrome background daemon via pythonw.exe.")


def print_status() -> int:
    session_id = w32.get_current_session_id()
    procs = w32.snapshot_processes("chrome.exe")
    windows_by_pid = w32.enumerate_visible_chrome_windows()
    now_ticks = w32.get_system_time_ticks()
    autostart = get_autostart_command()
    daemon_procs = find_running_daemons()

    print(f"=== {APP_NAME} Status ===")
    print(f"Interactive Session : {session_id}")
    print(f"HKCU Run AutoStart  : {autostart or 'Not Installed'}")
    print(f"Running Daemons     : {len(daemon_procs)}")
    for dp in daemon_procs:
        print(f"  - Daemon PID {dp.pid} ({format_mb(dp.ram_bytes)}) cmd={dp.command_line}")
    print(f"Log File            : {get_log_path()}")
    print(f"Downloads Guard     : {'ACTIVE (.crdownload)' if has_recent_crdownload() else 'Idle'}")
    print(f"Chrome Processes    : {len(procs)} (Total RAM: {format_mb(sum(p.ram_bytes for p in procs))})")

    mains = [p for p in procs if session_id is not None and is_main_browser_process(p, session_id)]
    if not mains and procs:
        print("  (No readable main browser processes in current session.)")

    for m in mains:
        assert m.creation_ticks is not None and m.command_line is not None
        tree = collect_process_tree(m, procs)
        wins = windows_by_pid.get(m.pid, [])
        excluded = is_excluded_browser(m.command_line)
        age = process_age_seconds(m.creation_ticks, now_ticks)
        tree_ram = m.ram_bytes + sum(c.ram_bytes for c in tree)
        print(
            f"  [Main PID {m.pid}] age={age:.1f}s children={len(tree)} "
            f"visible_windows={len(wins)} excluded={excluded} ram={format_mb(tree_ram)}"
        )
        for w in wins:
            print(f"      HWND 0x{w.hwnd:X}: {w.title or '(untitled)'}")
        print(f"      CMD: {m.command_line}")

    return 0


# ============================================================================
# CLI Entrypoint
# ============================================================================


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="killchrome",
        description="Event-driven, zero-false-positive Chrome lifecycle watcher for Windows.",
    )
    sub = parser.add_subparsers(dest="command", required=True)

    sub.add_parser("status", help="Show current Chrome processes, windows, and daemon status.")

    p_sweep = sub.add_parser("sweep", help="Run a single inspection/cleanup pass and exit.")
    p_sweep.add_argument("--dry-run", action="store_true", help="Log actions without killing.")
    p_sweep.add_argument("-v", "--verbose", action="store_true", help="Verbose debug logs.")

    p_daemon = sub.add_parser("daemon", help="Run the event-driven Win32 watcher daemon.")
    p_daemon.add_argument("--dry-run", action="store_true", help="Observe and log only; never kill.")
    p_daemon.add_argument("-v", "--verbose", action="store_true", help="Verbose debug logs.")

    p_install = sub.add_parser("install", help="Register HKCU Run autostart and launch daemon.")
    p_install.add_argument("--dry-run", action="store_true", help="Register in dry-run mode.")
    p_install.add_argument("--no-start", action="store_true", help="Do not launch immediately.")

    p_uninstall = sub.add_parser("uninstall", help="Remove HKCU Run autostart and stop daemon.")
    p_uninstall.add_argument("--keep-running", action="store_true", help="Only remove registry entry.")

    p_restart = sub.add_parser("restart", help="Restart the background daemon cleanly.")
    p_restart.add_argument("--dry-run", action="store_true", help="Restart in dry-run mode.")

    p_start = sub.add_parser("start", help="Start background daemon via pythonw.exe without editing Run.")
    p_start.add_argument("--dry-run", action="store_true", help="Start in dry-run mode.")

    sub.add_parser("stop", help="Stop any running background daemon without removing Run.")

    return parser


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)

    if args.command == "status":
        return print_status()
    if args.command == "install":
        install_autostart(dry_run=args.dry_run, start_now=not args.no_start)
        return 0
    if args.command == "uninstall":
        uninstall_autostart(stop_running=not args.keep_running)
        return 0
    if args.command == "restart":
        restart_daemon(dry_run=args.dry_run)
        return 0
    if args.command == "start":
        if find_running_daemons():
            print("[INFO] KillChrome daemon is already running.")
        else:
            start_background_daemon(dry_run=args.dry_run)
            print("[OK] Started KillChrome background daemon via pythonw.exe.")
        return 0
    if args.command == "stop":
        stopped = stop_running_daemons()
        print(f"[OK] Stopped running KillChrome daemon instances: {stopped}")
        return 0

    logger = setup_logger(verbose=getattr(args, "verbose", False))
    config = ReaperConfig(dry_run=getattr(args, "dry_run", False))

    if args.command == "sweep":
        engine = ChromeReaperEngine(config, logger)
        engine.evaluate_once(trigger_source="timer")
        return 0

    if args.command == "daemon":
        return run_daemon(config, logger)

    return 1


if __name__ == "__main__":
    raise SystemExit(main())
