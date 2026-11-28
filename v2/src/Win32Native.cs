using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace KillChrome
{
    internal static class Win32
    {
        public const uint TH32CS_SNAPPROCESS = 0x00000002;
        public const uint PROCESS_TERMINATE = 0x0001;
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const uint SYNCHRONIZE = 0x00100000;

        public const uint WAIT_OBJECT_0 = 0x00000000;
        public const int PROCESS_COMMAND_LINE_INFORMATION = 60;

        public const uint GW_OWNER = 4;
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_APPWINDOW = 0x00040000;

        public const uint EVENT_OBJECT_CREATE = 0x8000;
        public const uint EVENT_OBJECT_DESTROY = 0x8001;
        public const uint EVENT_OBJECT_SHOW = 0x8002;
        public const uint EVENT_OBJECT_HIDE = 0x8003;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        public const int OBJID_WINDOW = 0;
        public const int CHILDID_SELF = 0;

        public const int ERROR_ALREADY_EXISTS = 183;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct UNICODE_STRING
        {
            public ushort Length;
            public ushort MaximumLength;
            public IntPtr Buffer;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_MEMORY_COUNTERS
        {
            public uint cb;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize;
            public UIntPtr WorkingSetSize;
            public UIntPtr QuotaPeakPagedPoolUsage;
            public UIntPtr QuotaPagedPoolUsage;
            public UIntPtr QuotaPeakNonPagedPoolUsage;
            public UIntPtr QuotaNonPagedPoolUsage;
            public UIntPtr PagefileUsage;
            public UIntPtr PeakPagefileUsage;
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        public delegate void WinEventDelegate(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime
        );

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForMultipleObjects(uint nCount, IntPtr[] lpHandles, bool bWaitAll, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetProcessTimes(
            IntPtr hProcess,
            out long lpCreationTime,
            out long lpExitTime,
            out long lpKernelTime,
            out long lpUserTime
        );

        [DllImport("kernel32.dll")]
        public static extern void GetSystemTimeAsFileTime(out long lpSystemTimeAsFileTime);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentProcessId();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateMutexW(IntPtr lpMutexAttributes, bool bInitialOwner, string lpName);

        [DllImport("psapi.dll", SetLastError = true)]
        public static extern bool GetProcessMemoryInfo(IntPtr hProcess, out PROCESS_MEMORY_COUNTERS ppsmemCounters, uint cb);

        [DllImport("ntdll.dll")]
        public static extern int NtQueryInformationProcess(
            IntPtr processHandle,
            int processInformationClass,
            IntPtr processInformation,
            uint processInformationLength,
            out uint returnLength
        );

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(
            uint eventMin,
            uint eventMax,
            IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags
        );

        [DllImport("user32.dll")]
        public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWindowExW(
            uint dwExStyle,
            string lpClassName,
            string lpWindowName,
            uint dwStyle,
            int x,
            int y,
            int nWidth,
            int nHeight,
            IntPtr hWndParent,
            IntPtr hMenu,
            IntPtr hInstance,
            IntPtr lpParam
        );

        [DllImport("user32.dll")]
        public static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);
    }

    internal sealed class ProcessSnapshot
    {
        public uint Pid;
        public uint Ppid;
        public string ExeName;
        public uint? SessionId;
        public long? CreationTicks;
        public long CpuTicks;
        public long RamBytes;
        public string CommandLine;
    }

    internal sealed class VisibleWindowInfo
    {
        public IntPtr Hwnd;
        public uint Pid;
        public string ClassName;
        public string Title;
    }

    internal sealed class CleanupStats
    {
        public int Count;
        public long FreedBytes;
    }

    internal static class NativeQueries
    {
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        public static uint? GetCurrentSessionId()
        {
            uint sid;
            if (Win32.ProcessIdToSessionId(Win32.GetCurrentProcessId(), out sid))
            {
                return sid;
            }
            return null;
        }

        public static string GetWindowClass(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(256);
            int len = Win32.GetClassNameW(hwnd, sb, sb.Capacity);
            return len > 0 ? sb.ToString(0, len) : string.Empty;
        }

        public static string GetWindowTitle(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(256);
            int len = Win32.GetWindowTextW(hwnd, sb, sb.Capacity);
            return len > 0 ? sb.ToString(0, len) : string.Empty;
        }

        public static uint GetWindowPid(IntPtr hwnd)
        {
            uint pid;
            Win32.GetWindowThreadProcessId(hwnd, out pid);
            return pid;
        }

        public static uint GetForegroundPid()
        {
            IntPtr hwnd = Win32.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return 0;
            }
            return GetWindowPid(hwnd);
        }

        public static string ReadCommandLine(IntPtr hProc)
        {
            uint retLen;
            Win32.NtQueryInformationProcess(hProc, Win32.PROCESS_COMMAND_LINE_INFORMATION, IntPtr.Zero, 0, out retLen);
            if (retLen == 0)
            {
                return null;
            }

            uint bufSize = retLen + 64;
            IntPtr mem = Marshal.AllocHGlobal((int)bufSize);
            try
            {
                int status = Win32.NtQueryInformationProcess(
                    hProc, Win32.PROCESS_COMMAND_LINE_INFORMATION, mem, bufSize, out retLen);
                if (status != 0)
                {
                    return null;
                }
                Win32.UNICODE_STRING ustr = (Win32.UNICODE_STRING)Marshal.PtrToStructure(mem, typeof(Win32.UNICODE_STRING));
                if (ustr.Buffer == IntPtr.Zero || ustr.Length == 0)
                {
                    return string.Empty;
                }
                return Marshal.PtrToStringUni(ustr.Buffer, ustr.Length / 2);
            }
            finally
            {
                Marshal.FreeHGlobal(mem);
            }
        }

        public static List<ProcessSnapshot> SnapshotProcesses(params string[] exeNames)
        {
            List<ProcessSnapshot> results = new List<ProcessSnapshot>();
            HashSet<string> targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < exeNames.Length; i++)
            {
                targets.Add(exeNames[i]);
            }

            IntPtr snap = Win32.CreateToolhelp32Snapshot(Win32.TH32CS_SNAPPROCESS, 0);
            if (snap == IntPtr.Zero || snap == InvalidHandle)
            {
                return results;
            }

            try
            {
                Win32.PROCESSENTRY32W entry = new Win32.PROCESSENTRY32W();
                entry.dwSize = (uint)Marshal.SizeOf(typeof(Win32.PROCESSENTRY32W));
                if (!Win32.Process32FirstW(snap, ref entry))
                {
                    return results;
                }

                do
                {
                    if (!targets.Contains(entry.szExeFile))
                    {
                        continue;
                    }

                    uint pid = entry.th32ProcessID;
                    uint sid;
                    uint? sessionId = Win32.ProcessIdToSessionId(pid, out sid) ? (uint?)sid : null;
                    long? creationTicks = null;
                    long cpuTicks = 0;
                    long ramBytes = 0;
                    string cmdline = null;

                    IntPtr hProc = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                    if (hProc != IntPtr.Zero)
                    {
                        try
                        {
                            long cTime, eTime, kTime, uTime;
                            if (Win32.GetProcessTimes(hProc, out cTime, out eTime, out kTime, out uTime))
                            {
                                creationTicks = cTime;
                                cpuTicks = kTime + uTime;
                            }
                            Win32.PROCESS_MEMORY_COUNTERS pmc;
                            uint pmcSize = (uint)Marshal.SizeOf(typeof(Win32.PROCESS_MEMORY_COUNTERS));
                            if (Win32.GetProcessMemoryInfo(hProc, out pmc, pmcSize))
                            {
                                ramBytes = (long)pmc.WorkingSetSize.ToUInt64();
                            }
                            cmdline = ReadCommandLine(hProc);
                        }
                        finally
                        {
                            Win32.CloseHandle(hProc);
                        }
                    }

                    results.Add(new ProcessSnapshot
                    {
                        Pid = pid,
                        Ppid = entry.th32ParentProcessID,
                        ExeName = entry.szExeFile,
                        SessionId = sessionId,
                        CreationTicks = creationTicks,
                        CpuTicks = cpuTicks,
                        RamBytes = ramBytes,
                        CommandLine = cmdline
                    });
                }
                while (Win32.Process32NextW(snap, ref entry));
            }
            finally
            {
                Win32.CloseHandle(snap);
            }

            return results;
        }

        public static bool IsCountedVisibleChromeWindow(
            IntPtr hwnd,
            string targetClass,
            out string className,
            out string title)
        {
            className = string.Empty;
            title = string.Empty;
            if (!Win32.IsWindowVisible(hwnd))
            {
                return false;
            }
            if (Win32.GetWindow(hwnd, Win32.GW_OWNER) != IntPtr.Zero)
            {
                return false;
            }
            int exStyle = Win32.GetWindowLong(hwnd, Win32.GWL_EXSTYLE);
            if ((exStyle & Win32.WS_EX_TOOLWINDOW) != 0 && (exStyle & Win32.WS_EX_APPWINDOW) == 0)
            {
                return false;
            }

            className = GetWindowClass(hwnd);
            title = GetWindowTitle(hwnd);
            if (targetClass != null)
            {
                bool isChromeWin = string.Equals(className, targetClass, StringComparison.Ordinal);
                bool isDialog = string.Equals(className, "#32770", StringComparison.Ordinal) && !string.IsNullOrEmpty(title);
                if (!isChromeWin && !isDialog)
                {
                    return false;
                }
            }
            return true;
        }

        public static int CountHiddenTopLevelWindows(uint targetPid, string targetClass)
        {
            int count = 0;
            Win32.EnumWindowsProc cb = delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (GetWindowPid(hwnd) != targetPid)
                {
                    return true;
                }
                if (Win32.IsWindowVisible(hwnd))
                {
                    return true;
                }
                if (string.Equals(GetWindowClass(hwnd), targetClass, StringComparison.Ordinal))
                {
                    count++;
                }
                return true;
            };
            Win32.EnumWindows(cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            return count;
        }

        public static Dictionary<uint, List<VisibleWindowInfo>> EnumerateVisibleChromeWindows(string targetClass)
        {
            Dictionary<uint, List<VisibleWindowInfo>> map = new Dictionary<uint, List<VisibleWindowInfo>>();

            Win32.EnumWindowsProc cb = delegate(IntPtr hwnd, IntPtr lParam)
            {
                string cls;
                string title;
                if (!IsCountedVisibleChromeWindow(hwnd, targetClass, out cls, out title))
                {
                    return true;
                }

                uint pid = GetWindowPid(hwnd);
                if (pid == 0)
                {
                    return true;
                }

                List<VisibleWindowInfo> list;
                if (!map.TryGetValue(pid, out list))
                {
                    list = new List<VisibleWindowInfo>();
                    map[pid] = list;
                }
                list.Add(new VisibleWindowInfo
                {
                    Hwnd = hwnd,
                    Pid = pid,
                    ClassName = cls,
                    Title = title
                });
                return true;
            };

            Win32.EnumWindows(cb, IntPtr.Zero);
            GC.KeepAlive(cb);
            return map;
        }

        public static bool WaitProcessExit(uint pid, long expectedCreationTicks, int timeoutMs)
        {
            IntPtr hProc = Win32.OpenProcess(Win32.SYNCHRONIZE | Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero)
            {
                return true;
            }
            try
            {
                long cTime, eTime, kTime, uTime;
                if (!Win32.GetProcessTimes(hProc, out cTime, out eTime, out kTime, out uTime) || cTime != expectedCreationTicks)
                {
                    return true;
                }
                uint res = Win32.WaitForSingleObject(hProc, (uint)timeoutMs);
                return res == Win32.WAIT_OBJECT_0;
            }
            finally
            {
                Win32.CloseHandle(hProc);
            }
        }

        public static void WaitMultipleProcessesExit(List<ProcessSnapshot> targets, int timeoutMs)
        {
            if (targets == null || targets.Count == 0)
            {
                return;
            }

            List<IntPtr> handles = new List<IntPtr>();
            try
            {
                int limit = Math.Min(64, targets.Count);
                for (int i = 0; i < limit; i++)
                {
                    ProcessSnapshot p = targets[i];
                    if (!p.CreationTicks.HasValue)
                    {
                        continue;
                    }
                    IntPtr hProc = Win32.OpenProcess(Win32.SYNCHRONIZE | Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, p.Pid);
                    if (hProc == IntPtr.Zero)
                    {
                        continue;
                    }
                    long cTime, eTime, kTime, uTime;
                    if (Win32.GetProcessTimes(hProc, out cTime, out eTime, out kTime, out uTime) && cTime == p.CreationTicks.Value)
                    {
                        handles.Add(hProc);
                    }
                    else
                    {
                        Win32.CloseHandle(hProc);
                    }
                }

                if (handles.Count > 0)
                {
                    Win32.WaitForMultipleObjects((uint)handles.Count, handles.ToArray(), true, (uint)timeoutMs);
                }
            }
            finally
            {
                for (int i = 0; i < handles.Count; i++)
                {
                    Win32.CloseHandle(handles[i]);
                }
            }
        }

        public static bool TerminatePidVerified(uint pid, long expectedCreationTicks)
        {
            IntPtr hProc = Win32.OpenProcess(
                Win32.PROCESS_TERMINATE | Win32.PROCESS_QUERY_LIMITED_INFORMATION | Win32.SYNCHRONIZE,
                false,
                pid
            );
            if (hProc == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                long cTime, eTime, kTime, uTime;
                if (!Win32.GetProcessTimes(hProc, out cTime, out eTime, out kTime, out uTime) || cTime != expectedCreationTicks)
                {
                    return false;
                }
                bool ok = Win32.TerminateProcess(hProc, 1);
                if (ok)
                {
                    Win32.WaitForSingleObject(hProc, 1000);
                }
                return ok;
            }
            finally
            {
                Win32.CloseHandle(hProc);
            }
        }

        public static long SamplePidsCpuTicks(List<uint> pids)
        {
            long total = 0;
            for (int i = 0; i < pids.Count; i++)
            {
                IntPtr hProc = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pids[i]);
                if (hProc == IntPtr.Zero)
                {
                    continue;
                }
                try
                {
                    long cTime, eTime, kTime, uTime;
                    if (Win32.GetProcessTimes(hProc, out cTime, out eTime, out kTime, out uTime))
                    {
                        total += (kTime + uTime);
                    }
                }
                finally
                {
                    Win32.CloseHandle(hProc);
                }
            }
            return total;
        }
    }
}

