# -*- coding: utf-8 -*-
"""Low-level Win32 bindings for process, window, and event monitoring.

Uses only the Python standard library (ctypes) with zero third-party packages.
"""

from __future__ import annotations

import ctypes
from ctypes import wintypes
from dataclasses import dataclass
from typing import Dict, List, Optional, Tuple


# ============================================================================
# Win32 Constants
# ============================================================================

TH32CS_SNAPPROCESS = 0x00000002

PROCESS_TERMINATE = 0x0001
PROCESS_QUERY_INFORMATION = 0x0400
PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
SYNCHRONIZE = 0x00100000

WAIT_OBJECT_0 = 0x00000000
WAIT_TIMEOUT = 0x00000102
INFINITE = 0xFFFFFFFF

GW_OWNER = 4
GWL_EXSTYLE = -20
WS_EX_TOOLWINDOW = 0x00000080
WS_EX_APPWINDOW = 0x00040000

EVENT_OBJECT_DESTROY = 0x8001
EVENT_OBJECT_SHOW = 0x8002
EVENT_OBJECT_HIDE = 0x8003
WINEVENT_OUTOFCONTEXT = 0x0000
WINEVENT_SKIPOWNPROCESS = 0x0002

OBJID_WINDOW = 0
CHILDID_SELF = 0

WM_TIMER = 0x0113
WM_QUIT = 0x0012

PROCESS_COMMAND_LINE_INFORMATION = 60

ERROR_ALREADY_EXISTS = 183

ULONG_PTR = ctypes.c_size_t
SIZE_T = ctypes.c_size_t


# ============================================================================
# Win32 Structures
# ============================================================================


class PROCESSENTRY32W(ctypes.Structure):
    _fields_ = [
        ("dwSize", wintypes.DWORD),
        ("cntUsage", wintypes.DWORD),
        ("th32ProcessID", wintypes.DWORD),
        ("th32DefaultHeapID", ULONG_PTR),
        ("th32ModuleID", wintypes.DWORD),
        ("cntThreads", wintypes.DWORD),
        ("th32ParentProcessID", wintypes.DWORD),
        ("pcPriClassBase", wintypes.LONG),
        ("dwFlags", wintypes.DWORD),
        ("szExeFile", wintypes.WCHAR * 260),
    ]


class UNICODE_STRING(ctypes.Structure):
    _fields_ = [
        ("Length", wintypes.USHORT),
        ("MaximumLength", wintypes.USHORT),
        ("Buffer", ctypes.c_void_p),
    ]


class PROCESS_MEMORY_COUNTERS(ctypes.Structure):
    _fields_ = [
        ("cb", wintypes.DWORD),
        ("PageFaultCount", wintypes.DWORD),
        ("PeakWorkingSetSize", SIZE_T),
        ("WorkingSetSize", SIZE_T),
        ("QuotaPeakPagedPoolUsage", SIZE_T),
        ("QuotaPagedPoolUsage", SIZE_T),
        ("QuotaPeakNonPagedPoolUsage", SIZE_T),
        ("QuotaNonPagedPoolUsage", SIZE_T),
        ("PagefileUsage", SIZE_T),
        ("PeakPagefileUsage", SIZE_T),
    ]


# ============================================================================
# DLL Function Prototypes
# ============================================================================

kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
user32 = ctypes.WinDLL("user32", use_last_error=True)
ntdll = ctypes.WinDLL("ntdll", use_last_error=True)
psapi = ctypes.WinDLL("psapi", use_last_error=True)

kernel32.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
kernel32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE

kernel32.Process32FirstW.argtypes = [wintypes.HANDLE, ctypes.POINTER(PROCESSENTRY32W)]
kernel32.Process32FirstW.restype = wintypes.BOOL

kernel32.Process32NextW.argtypes = [wintypes.HANDLE, ctypes.POINTER(PROCESSENTRY32W)]
kernel32.Process32NextW.restype = wintypes.BOOL

kernel32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
kernel32.OpenProcess.restype = wintypes.HANDLE

kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
kernel32.CloseHandle.restype = wintypes.BOOL

kernel32.TerminateProcess.argtypes = [wintypes.HANDLE, wintypes.UINT]
kernel32.TerminateProcess.restype = wintypes.BOOL

kernel32.WaitForSingleObject.argtypes = [wintypes.HANDLE, wintypes.DWORD]
kernel32.WaitForSingleObject.restype = wintypes.DWORD

kernel32.WaitForMultipleObjects.argtypes = [
    wintypes.DWORD,
    ctypes.POINTER(wintypes.HANDLE),
    wintypes.BOOL,
    wintypes.DWORD,
]
kernel32.WaitForMultipleObjects.restype = wintypes.DWORD

kernel32.GetProcessTimes.argtypes = [
    wintypes.HANDLE,
    ctypes.POINTER(wintypes.FILETIME),
    ctypes.POINTER(wintypes.FILETIME),
    ctypes.POINTER(wintypes.FILETIME),
    ctypes.POINTER(wintypes.FILETIME),
]
kernel32.GetProcessTimes.restype = wintypes.BOOL

kernel32.GetSystemTimeAsFileTime.argtypes = [ctypes.POINTER(wintypes.FILETIME)]
kernel32.GetSystemTimeAsFileTime.restype = None

kernel32.ProcessIdToSessionId.argtypes = [wintypes.DWORD, ctypes.POINTER(wintypes.DWORD)]
kernel32.ProcessIdToSessionId.restype = wintypes.BOOL

kernel32.GetCurrentProcessId.argtypes = []
kernel32.GetCurrentProcessId.restype = wintypes.DWORD

kernel32.CreateMutexW.argtypes = [ctypes.c_void_p, wintypes.BOOL, wintypes.LPCWSTR]
kernel32.CreateMutexW.restype = wintypes.HANDLE

psapi.GetProcessMemoryInfo.argtypes = [
    wintypes.HANDLE,
    ctypes.POINTER(PROCESS_MEMORY_COUNTERS),
    wintypes.DWORD,
]
psapi.GetProcessMemoryInfo.restype = wintypes.BOOL

ntdll.NtQueryInformationProcess.argtypes = [
    wintypes.HANDLE,
    wintypes.DWORD,
    ctypes.c_void_p,
    wintypes.ULONG,
    ctypes.POINTER(wintypes.ULONG),
]
ntdll.NtQueryInformationProcess.restype = wintypes.LONG

WNDENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
WINEVENTPROC = ctypes.WINFUNCTYPE(
    None,
    wintypes.HANDLE,
    wintypes.DWORD,
    wintypes.HWND,
    ctypes.c_long,
    ctypes.c_long,
    wintypes.DWORD,
    wintypes.DWORD,
)

user32.EnumWindows.argtypes = [WNDENUMPROC, wintypes.LPARAM]
user32.EnumWindows.restype = wintypes.BOOL

user32.IsWindowVisible.argtypes = [wintypes.HWND]
user32.IsWindowVisible.restype = wintypes.BOOL

user32.IsWindow.argtypes = [wintypes.HWND]
user32.IsWindow.restype = wintypes.BOOL

user32.GetWindow.argtypes = [wintypes.HWND, wintypes.UINT]
user32.GetWindow.restype = wintypes.HWND

user32.GetWindowLongW.argtypes = [wintypes.HWND, ctypes.c_int]
user32.GetWindowLongW.restype = ctypes.c_long

user32.GetClassNameW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
user32.GetClassNameW.restype = ctypes.c_int

user32.GetWindowTextW.argtypes = [wintypes.HWND, wintypes.LPWSTR, ctypes.c_int]
user32.GetWindowTextW.restype = ctypes.c_int

user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
user32.GetWindowThreadProcessId.restype = wintypes.DWORD

user32.GetForegroundWindow.argtypes = []
user32.GetForegroundWindow.restype = wintypes.HWND

user32.SetWinEventHook.argtypes = [
    wintypes.DWORD,
    wintypes.DWORD,
    wintypes.HMODULE,
    WINEVENTPROC,
    wintypes.DWORD,
    wintypes.DWORD,
    wintypes.DWORD,
]
user32.SetWinEventHook.restype = wintypes.HANDLE

user32.UnhookWinEvent.argtypes = [wintypes.HANDLE]
user32.UnhookWinEvent.restype = wintypes.BOOL

user32.SetTimer.argtypes = [wintypes.HWND, ULONG_PTR, wintypes.UINT, ctypes.c_void_p]
user32.SetTimer.restype = ULONG_PTR

user32.KillTimer.argtypes = [wintypes.HWND, ULONG_PTR]
user32.KillTimer.restype = wintypes.BOOL

user32.GetMessageW.argtypes = [
    ctypes.POINTER(wintypes.MSG),
    wintypes.HWND,
    wintypes.UINT,
    wintypes.UINT,
]
user32.GetMessageW.restype = wintypes.BOOL

user32.TranslateMessage.argtypes = [ctypes.POINTER(wintypes.MSG)]
user32.TranslateMessage.restype = wintypes.BOOL

user32.DispatchMessageW.argtypes = [ctypes.POINTER(wintypes.MSG)]
user32.DispatchMessageW.restype = ctypes.c_ssize_t

user32.PostThreadMessageW.argtypes = [
    wintypes.DWORD,
    wintypes.UINT,
    wintypes.WPARAM,
    wintypes.LPARAM,
]
user32.PostThreadMessageW.restype = wintypes.BOOL

kernel32.GetCurrentThreadId.argtypes = []
kernel32.GetCurrentThreadId.restype = wintypes.DWORD


# ============================================================================
# Helper Functions & Data Models
# ============================================================================


@dataclass
class ProcessSnapshot:
    pid: int
    ppid: int
    exe_name: str
    session_id: Optional[int]
    creation_ticks: Optional[int]
    cpu_ticks: int
    ram_bytes: int
    command_line: Optional[str]


@dataclass
class VisibleWindowInfo:
    hwnd: int
    pid: int
    class_name: str
    title: str


def _filetime_to_int(ft: wintypes.FILETIME) -> int:
    return (ft.dwHighDateTime << 32) | ft.dwLowDateTime


def get_system_time_ticks() -> int:
    """Return current UTC time as Windows FILETIME 100ns ticks."""
    ft = wintypes.FILETIME()
    kernel32.GetSystemTimeAsFileTime(ctypes.byref(ft))
    return _filetime_to_int(ft)


def get_current_session_id() -> Optional[int]:
    """Return the Windows Terminal Services session ID for the current process."""
    sid = wintypes.DWORD(0)
    ok = kernel32.ProcessIdToSessionId(kernel32.GetCurrentProcessId(), ctypes.byref(sid))
    return int(sid.value) if ok else None


def get_process_session_id(pid: int) -> Optional[int]:
    sid = wintypes.DWORD(0)
    ok = kernel32.ProcessIdToSessionId(pid, ctypes.byref(sid))
    return int(sid.value) if ok else None


def get_process_times(handle: int) -> Optional[Tuple[int, int]]:
    """Return (creation_ticks_100ns, total_cpu_ticks_100ns) for an open handle."""
    creation = wintypes.FILETIME()
    exit_t = wintypes.FILETIME()
    kernel_t = wintypes.FILETIME()
    user_t = wintypes.FILETIME()
    if not kernel32.GetProcessTimes(
        handle,
        ctypes.byref(creation),
        ctypes.byref(exit_t),
        ctypes.byref(kernel_t),
        ctypes.byref(user_t),
    ):
        return None
    cpu_total = _filetime_to_int(kernel_t) + _filetime_to_int(user_t)
    return _filetime_to_int(creation), cpu_total


def get_process_ram_bytes(handle: int) -> int:
    pmc = PROCESS_MEMORY_COUNTERS()
    pmc.cb = ctypes.sizeof(PROCESS_MEMORY_COUNTERS)
    if psapi.GetProcessMemoryInfo(handle, ctypes.byref(pmc), pmc.cb):
        return int(pmc.WorkingSetSize)
    return 0


def get_process_command_line(handle: int) -> Optional[str]:
    """Read another process's command line via NtQueryInformationProcess."""
    ret_len = wintypes.ULONG(0)
    ntdll.NtQueryInformationProcess(
        handle, PROCESS_COMMAND_LINE_INFORMATION, None, 0, ctypes.byref(ret_len)
    )
    if ret_len.value == 0:
        return None

    buf_size = ret_len.value + 64
    buf = (ctypes.c_ubyte * buf_size)()
    status = ntdll.NtQueryInformationProcess(
        handle,
        PROCESS_COMMAND_LINE_INFORMATION,
        ctypes.byref(buf),
        buf_size,
        ctypes.byref(ret_len),
    )
    if status != 0:
        return None

    ustr = UNICODE_STRING.from_buffer(buf)
    if not ustr.Buffer or ustr.Length == 0:
        return ""
    return ctypes.wstring_at(ustr.Buffer, ustr.Length // 2)


def snapshot_processes(target_exe: str = "chrome.exe") -> List[ProcessSnapshot]:
    """Fast kernel32 snapshot of all running processes matching target_exe."""
    snap = kernel32.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)
    if snap == wintypes.HANDLE(-1).value or not snap:
        return []

    target_lower = target_exe.lower()
    results: List[ProcessSnapshot] = []
    try:
        entry = PROCESSENTRY32W()
        entry.dwSize = ctypes.sizeof(PROCESSENTRY32W)
        if not kernel32.Process32FirstW(snap, ctypes.byref(entry)):
            return results

        while True:
            exe_name = entry.szExeFile
            if exe_name.lower() == target_lower:
                pid = int(entry.th32ProcessID)
                ppid = int(entry.th32ParentProcessID)
                session_id = get_process_session_id(pid)
                creation_ticks = None
                cpu_ticks = 0
                ram_bytes = 0
                cmdline = None

                h_proc = kernel32.OpenProcess(
                    PROCESS_QUERY_LIMITED_INFORMATION, False, pid
                )
                if h_proc:
                    try:
                        times = get_process_times(h_proc)
                        if times:
                            creation_ticks, cpu_ticks = times
                        ram_bytes = get_process_ram_bytes(h_proc)
                        cmdline = get_process_command_line(h_proc)
                    finally:
                        kernel32.CloseHandle(h_proc)

                results.append(
                    ProcessSnapshot(
                        pid=pid,
                        ppid=ppid,
                        exe_name=exe_name,
                        session_id=session_id,
                        creation_ticks=creation_ticks,
                        cpu_ticks=cpu_ticks,
                        ram_bytes=ram_bytes,
                        command_line=cmdline,
                    )
                )

            if not kernel32.Process32NextW(snap, ctypes.byref(entry)):
                break
    finally:
        kernel32.CloseHandle(snap)

    return results


def get_window_class(hwnd: int) -> str:
    buf = ctypes.create_unicode_buffer(256)
    length = user32.GetClassNameW(hwnd, buf, 256)
    return buf.value[:length] if length > 0 else ""


def get_window_title(hwnd: int) -> str:
    buf = ctypes.create_unicode_buffer(256)
    length = user32.GetWindowTextW(hwnd, buf, 256)
    return buf.value[:length] if length > 0 else ""


def get_window_pid(hwnd: int) -> int:
    pid = wintypes.DWORD(0)
    user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    return int(pid.value)


def enumerate_visible_chrome_windows(
    target_class: Optional[str] = "Chrome_WidgetWin_1",
) -> Dict[int, List[VisibleWindowInfo]]:
    """Return {pid: [VisibleWindowInfo, ...]} for visible user top-level Chrome windows.

    Intentionally includes minimized windows and cloaked windows (other Win11 virtual
    desktops) so active user windows are never misclassified as closed.
    """
    windows_by_pid: Dict[int, List[VisibleWindowInfo]] = {}

    def _callback(hwnd: int, _lparam: int) -> bool:
        if not user32.IsWindowVisible(hwnd):
            return True
        if user32.GetWindow(hwnd, GW_OWNER):
            return True
        ex_style = user32.GetWindowLongW(hwnd, GWL_EXSTYLE)
        if (ex_style & WS_EX_TOOLWINDOW) != 0 and (ex_style & WS_EX_APPWINDOW) == 0:
            return True

        cls_name = get_window_class(hwnd)
        title = get_window_title(hwnd)
        if target_class is not None:
            is_chrome_win = cls_name == target_class
            is_chrome_dialog = cls_name == "#32770" and bool(title)
            if not (is_chrome_win or is_chrome_dialog):
                return True

        pid = get_window_pid(hwnd)
        if pid <= 0:
            return True

        windows_by_pid.setdefault(pid, []).append(
            VisibleWindowInfo(hwnd=hwnd, pid=pid, class_name=cls_name, title=title)
        )
        return True

    enum_proc = WNDENUMPROC(_callback)
    user32.EnumWindows(enum_proc, 0)
    return windows_by_pid


def get_foreground_pid() -> int:
    hwnd = user32.GetForegroundWindow()
    if not hwnd:
        return 0
    return get_window_pid(hwnd)


def wait_process_exit(pid: int, expected_creation_ticks: int, timeout_ms: int) -> bool:
    """Wait up to timeout_ms on the OS process handle. Return True if it exited."""
    h_proc = kernel32.OpenProcess(
        SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, False, pid
    )
    if not h_proc:
        return True
    try:
        times = get_process_times(h_proc)
        if not times or times[0] != expected_creation_ticks:
            return True
        res = kernel32.WaitForSingleObject(h_proc, timeout_ms)
        return res == WAIT_OBJECT_0
    finally:
        kernel32.CloseHandle(h_proc)


def wait_multiple_processes_exit(
    targets: List[Tuple[int, int]], timeout_ms: int
) -> None:
    """Wait up to timeout_ms for all (pid, creation_ticks) processes to exit."""
    if not targets:
        return
    handles: List[int] = []
    try:
        for pid, expected_creation in targets[:64]:
            h_proc = kernel32.OpenProcess(
                SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, False, pid
            )
            if not h_proc:
                continue
            times = get_process_times(h_proc)
            if times and times[0] == expected_creation:
                handles.append(h_proc)
            else:
                kernel32.CloseHandle(h_proc)

        if handles:
            arr = (wintypes.HANDLE * len(handles))(*handles)
            kernel32.WaitForMultipleObjects(len(handles), arr, True, timeout_ms)
    finally:
        for h in handles:
            kernel32.CloseHandle(h)


def terminate_pid_verified(pid: int, expected_creation_ticks: int) -> bool:
    """Terminate a process ONLY if its creation_ticks still match (prevents PID reuse)."""
    h_proc = kernel32.OpenProcess(
        PROCESS_TERMINATE | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, False, pid
    )
    if not h_proc:
        return False
    try:
        times = get_process_times(h_proc)
        if not times or times[0] != expected_creation_ticks:
            return False
        ok = bool(kernel32.TerminateProcess(h_proc, 1))
        if ok:
            kernel32.WaitForSingleObject(h_proc, 1000)
        return ok
    finally:
        kernel32.CloseHandle(h_proc)


def sample_pids_cpu_ticks(pids: List[int]) -> int:
    """Return sum of kernel+user 100ns CPU ticks across the given PIDs."""
    total = 0
    for pid in pids:
        h_proc = kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid)
        if not h_proc:
            continue
        try:
            times = get_process_times(h_proc)
            if times:
                total += times[1]
        finally:
            kernel32.CloseHandle(h_proc)
    return total


def acquire_single_instance_mutex(name: str = "Local\\KillChrome_Daemon_Mutex") -> Optional[int]:
    """Acquire a named mutex; return handle if primary instance, None if already running."""
    h_mutex = kernel32.CreateMutexW(None, True, name)
    if not h_mutex:
        return None
    if ctypes.get_last_error() == ERROR_ALREADY_EXISTS:
        kernel32.CloseHandle(h_mutex)
        return None
    return int(h_mutex)


def close_handle(handle: Optional[int]) -> None:
    if handle:
        kernel32.CloseHandle(handle)
