# -*- coding: utf-8 -*-
"""Unit and behavioral tests for KillChrome engine and guardrails."""

from __future__ import annotations

import ctypes
from ctypes import wintypes
import logging
from pathlib import Path
import os
import sys
import tempfile
import unittest
from unittest import mock

ROOT = Path(__file__).resolve().parent.parent
if str(ROOT) not in sys.path:
    sys.path.insert(0, str(ROOT))

import killchrome as kc  # noqa: E402
import win32_native as w32  # noqa: E402


def make_proc(
    pid: int,
    ppid: int = 1000,
    session_id: int = 1,
    creation_ticks: int | None = 1_000_000_000,
    ram_bytes: int = 100 * 1024 * 1024,
    command_line: str | None = r'"C:\Program Files\Google\Chrome\Application\chrome.exe"',
) -> w32.ProcessSnapshot:
    return w32.ProcessSnapshot(
        pid=pid,
        ppid=ppid,
        exe_name="chrome.exe",
        session_id=session_id,
        creation_ticks=creation_ticks,
        cpu_ticks=0,
        ram_bytes=ram_bytes,
        command_line=command_line,
    )


class TestPureFilters(unittest.TestCase):
    def test_main_browser_detection_and_fail_safe(self) -> None:
        main = make_proc(100)
        pwa = make_proc(
            101,
            command_line=r'"C:\Program Files\Google\Chrome\Application\chrome.exe" --app=https://calendar.google.com',
        )
        renderer = make_proc(
            102,
            ppid=100,
            command_line=r'"C:\Program Files\Google\Chrome\Application\chrome.exe" --type=renderer',
        )
        other_session = make_proc(103, session_id=2)
        unreadable_cmd = make_proc(104, command_line=None)
        unreadable_time = make_proc(105, creation_ticks=None)

        self.assertTrue(kc.is_main_browser_process(main, 1))
        self.assertTrue(kc.is_main_browser_process(pwa, 1))
        self.assertFalse(kc.is_main_browser_process(renderer, 1))
        self.assertFalse(kc.is_main_browser_process(other_session, 1))
        self.assertFalse(kc.is_main_browser_process(unreadable_cmd, 1))
        self.assertFalse(kc.is_main_browser_process(unreadable_time, 1))

    def test_excluded_automation_browsers(self) -> None:
        self.assertTrue(kc.is_excluded_browser("chrome.exe --headless=new"))
        self.assertTrue(kc.is_excluded_browser("chrome.exe --remote-debugging-port=9222"))
        self.assertTrue(kc.is_excluded_browser("chrome.exe --enable-automation"))
        self.assertTrue(kc.is_excluded_browser("chrome.exe --user-data-dir=C:\\playwright\\p1"))
        self.assertTrue(kc.is_excluded_browser("chrome.exe --load-extension=C:\\ext"))
        self.assertFalse(
            kc.is_excluded_browser(
                '"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe" --profile-directory="Profile 2"'
            )
        )

    def test_collect_process_tree_ignores_older_recycled_pids(self) -> None:
        root = make_proc(100, creation_ticks=2000)
        child_ok = make_proc(200, ppid=100, creation_ticks=2100)
        grandchild_ok = make_proc(300, ppid=200, creation_ticks=2200)
        stale_recycled = make_proc(400, ppid=100, creation_ticks=1500)

        tree = kc.collect_process_tree(root, [root, child_ok, grandchild_ok, stale_recycled])
        self.assertEqual([p.pid for p in tree], [200, 300])


class TestReaperGuardrails(unittest.TestCase):
    def setUp(self) -> None:
        self.logger = logging.getLogger("KillChromeTest")
        self.logger.handlers.clear()
        self.logger.addHandler(logging.NullHandler())
        self.config = kc.ReaperConfig(
            dry_run=False,
            graceful_wait_ms=10,
            max_busy_sec=0.2,
            silent_min_age_sec=12.0,
            event_min_age_sec=2.0,
        )

    def test_never_kills_when_visible_window_exists(self) -> None:
        now = 2_000_000_000
        main = make_proc(100, creation_ticks=now - 600_000_000)  # 60s old
        win = w32.VisibleWindowInfo(hwnd=0x1234, pid=100, class_name="Chrome_WidgetWin_1", title="Calendar")

        with mock.patch("win32_native.get_current_session_id", return_value=1), \
             mock.patch("win32_native.snapshot_processes", return_value=[main]), \
             mock.patch("win32_native.enumerate_visible_chrome_windows", return_value={100: [win]}), \
             mock.patch("win32_native.get_system_time_ticks", return_value=now), \
             mock.patch("win32_native.terminate_pid_verified") as m_term:
            engine = kc.ChromeReaperEngine(self.config, self.logger)
            acted = engine.evaluate_once(trigger_source="win_event")
            self.assertEqual(acted, 0)
            m_term.assert_not_called()

    def test_never_kills_newly_launching_chrome_when_unrelated_window_closes(self) -> None:
        now = 2_000_000_000
        # Chrome started 3s ago, has never painted a window yet
        main = make_proc(100, creation_ticks=now - 30_000_000)

        with mock.patch("win32_native.get_current_session_id", return_value=1), \
             mock.patch("win32_native.snapshot_processes", return_value=[main]), \
             mock.patch("win32_native.enumerate_visible_chrome_windows", return_value={}), \
             mock.patch("win32_native.get_system_time_ticks", return_value=now), \
             mock.patch("win32_native.terminate_pid_verified") as m_term:
            engine = kc.ChromeReaperEngine(self.config, self.logger)
            acted = engine.evaluate_once(trigger_source="win_event")
            self.assertEqual(acted, 0)
            m_term.assert_not_called()

    def test_skips_when_chrome_exits_gracefully_during_kernel_wait(self) -> None:
        now = 2_000_000_000
        main = make_proc(100, creation_ticks=now - 50_000_000)  # 5s old

        with mock.patch("win32_native.get_current_session_id", return_value=1), \
             mock.patch("win32_native.snapshot_processes", return_value=[main]), \
             mock.patch("win32_native.enumerate_visible_chrome_windows", return_value={}), \
             mock.patch("win32_native.get_foreground_pid", return_value=999), \
             mock.patch("win32_native.get_system_time_ticks", return_value=now), \
             mock.patch("killchrome.has_recent_crdownload", return_value=False), \
             mock.patch("win32_native.wait_process_exit", return_value=True), \
             mock.patch("win32_native.terminate_pid_verified") as m_term:
            engine = kc.ChromeReaperEngine(self.config, self.logger)
            engine.register_hwnd(0x111, pid=100, is_show=True)
            acted = engine.evaluate_once(trigger_source="win_event")
            self.assertEqual(acted, 0)
            m_term.assert_not_called()

    def test_aborts_when_tab_detach_creates_new_window_during_wait(self) -> None:
        now = 2_000_000_000
        main = make_proc(100, creation_ticks=now - 50_000_000)
        new_win = w32.VisibleWindowInfo(hwnd=0x9999, pid=100, class_name="Chrome_WidgetWin_1", title="New Tab")

        with mock.patch("win32_native.get_current_session_id", return_value=1), \
             mock.patch("win32_native.snapshot_processes", return_value=[main]), \
             mock.patch(
                 "win32_native.enumerate_visible_chrome_windows",
                 side_effect=[{}, {}, {100: [new_win]}],
             ), \
             mock.patch("win32_native.get_foreground_pid", return_value=999), \
             mock.patch("win32_native.get_system_time_ticks", return_value=now), \
             mock.patch("killchrome.has_recent_crdownload", return_value=False), \
             mock.patch("win32_native.wait_process_exit", return_value=False), \
             mock.patch("win32_native.terminate_pid_verified") as m_term:
            engine = kc.ChromeReaperEngine(self.config, self.logger)
            engine.register_hwnd(0x111, pid=100, is_show=True)
            acted = engine.evaluate_once(trigger_source="win_event")
            self.assertEqual(acted, 0)
            m_term.assert_not_called()

    def test_never_kills_when_foreground_owned_by_chrome(self) -> None:
        now = 2_000_000_000
        main = make_proc(100, creation_ticks=now - 300_000_000)
        child = make_proc(101, ppid=100, creation_ticks=now - 290_000_000, command_line="chrome.exe --type=gpu-process")

        with mock.patch("win32_native.get_current_session_id", return_value=1), \
             mock.patch("win32_native.snapshot_processes", return_value=[main, child]), \
             mock.patch("win32_native.enumerate_visible_chrome_windows", return_value={}), \
             mock.patch("win32_native.get_foreground_pid", return_value=101), \
             mock.patch("win32_native.get_system_time_ticks", return_value=now), \
             mock.patch("win32_native.terminate_pid_verified") as m_term:
            engine = kc.ChromeReaperEngine(self.config, self.logger)
            acted = engine.evaluate_once(trigger_source="timer")
            self.assertEqual(acted, 0)
            m_term.assert_not_called()

    def test_never_kills_during_recent_crdownload(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            dl_dir = Path(tmp) / "Downloads"
            dl_dir.mkdir()
            (dl_dir / "bigfile.zip.crdownload").write_bytes(b"123")
            with mock.patch("pathlib.Path.home", return_value=Path(tmp)):
                self.assertTrue(kc.has_recent_crdownload(15.0))

    def test_terminates_main_and_sweeps_children_when_idle_windowless(self) -> None:
        now = 2_000_000_000
        main = make_proc(100, creation_ticks=now - 100_000_000)
        child = make_proc(101, ppid=100, creation_ticks=now - 90_000_000, command_line="chrome.exe --type=crashpad-handler")

        with mock.patch("win32_native.get_current_session_id", return_value=1), \
             mock.patch("win32_native.snapshot_processes", return_value=[main, child]), \
             mock.patch("win32_native.enumerate_visible_chrome_windows", return_value={}), \
             mock.patch("win32_native.get_foreground_pid", return_value=999), \
             mock.patch("win32_native.get_system_time_ticks", return_value=now), \
             mock.patch("killchrome.has_recent_crdownload", return_value=False), \
             mock.patch("win32_native.wait_process_exit", return_value=False), \
             mock.patch("killchrome.measure_tree_cpu_percent", return_value=0.2), \
             mock.patch("win32_native.wait_multiple_processes_exit") as m_wait_children, \
             mock.patch("win32_native.terminate_pid_verified", side_effect=[True, True]) as m_term:
            engine = kc.ChromeReaperEngine(self.config, self.logger)
            engine.register_hwnd(0x111, pid=100, is_show=True)
            acted = engine.evaluate_once(trigger_source="win_event")
            self.assertEqual(acted, 1)
            m_wait_children.assert_called_once()
            self.assertEqual(
                m_term.call_args_list,
                [
                    mock.call(100, main.creation_ticks),
                    mock.call(101, child.creation_ticks),
                ],
            )

    def test_dry_run_never_terminates_and_applies_cooldown(self) -> None:
        now = 2_000_000_000
        main = make_proc(100, creation_ticks=now - 300_000_000)
        dry_cfg = kc.ReaperConfig(dry_run=True, graceful_wait_ms=10, max_busy_sec=0.1)

        with mock.patch("win32_native.get_current_session_id", return_value=1), \
             mock.patch("win32_native.snapshot_processes", return_value=[main]), \
             mock.patch("win32_native.enumerate_visible_chrome_windows", return_value={}), \
             mock.patch("win32_native.get_foreground_pid", return_value=999), \
             mock.patch("win32_native.get_system_time_ticks", return_value=now), \
             mock.patch("killchrome.has_recent_crdownload", return_value=False), \
             mock.patch("killchrome.measure_tree_cpu_percent", return_value=0.1), \
             mock.patch("win32_native.terminate_pid_verified") as m_term:
            engine = kc.ChromeReaperEngine(dry_cfg, self.logger)
            first = engine.evaluate_once(trigger_source="timer")
            second = engine.evaluate_once(trigger_source="timer")
            self.assertEqual(first, 1)
            self.assertEqual(second, 0)  # Cooldown active
            m_term.assert_not_called()


class TestRealWin32WindowEnumeration(unittest.TestCase):
    """Integration test calling real Win32 EnumWindows/GetWindow without mocks."""

    def test_unowned_visible_window_is_detected_and_owned_is_filtered(self) -> None:
        user32 = ctypes.WinDLL("user32", use_last_error=True)
        user32.CreateWindowExW.argtypes = [
            wintypes.DWORD, wintypes.LPCWSTR, wintypes.LPCWSTR, wintypes.DWORD,
            ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int,
            wintypes.HWND, wintypes.HMENU, wintypes.HINSTANCE, wintypes.LPVOID,
        ]
        user32.CreateWindowExW.restype = wintypes.HWND
        user32.DestroyWindow.argtypes = [wintypes.HWND]
        user32.DestroyWindow.restype = wintypes.BOOL

        WS_POPUP = 0x80000000
        WS_VISIBLE = 0x10000000
        WS_EX_NOACTIVATE = 0x08000000

        unowned_hwnd = user32.CreateWindowExW(
            WS_EX_NOACTIVATE,
            "Static",
            "KillChromeTestUnowned",
            WS_POPUP | WS_VISIBLE,
            -32000, -32000, 10, 10,
            None, None, None, None,
        )
        self.assertTrue(unowned_hwnd)
        owned_hwnd = user32.CreateWindowExW(
            WS_EX_NOACTIVATE,
            "Static",
            "KillChromeTestOwned",
            WS_POPUP | WS_VISIBLE,
            -32000, -32000, 10, 10,
            unowned_hwnd, None, None, None,
        )
        self.assertTrue(owned_hwnd)

        try:
            by_pid = w32.enumerate_visible_chrome_windows(target_class="Static")
            my_wins = by_pid.get(os.getpid(), [])
            hwnds = {w.hwnd for w in my_wins}
            self.assertIn(unowned_hwnd, hwnds)
            self.assertNotIn(owned_hwnd, hwnds)
        finally:
            user32.DestroyWindow(owned_hwnd)
            user32.DestroyWindow(unowned_hwnd)


if __name__ == "__main__":
    unittest.main(verbosity=2)

