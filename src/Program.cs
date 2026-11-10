using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("KillChrome")]
[assembly: AssemblyDescription("Event-driven Chrome & PWA lifecycle guard for Windows")]
[assembly: AssemblyProduct("KillChrome")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace KillChrome
{
    internal static class Program
    {
        private const string MutexName = @"Local\KillChrome_Daemon_Mutex";

        private static string GetLogPath()
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(baseDir, "KillChrome", "killchrome.log");
        }

        private static int RunSelfTest()
        {
            uint? sid = NativeQueries.GetCurrentSessionId();
            if (!sid.HasValue)
            {
                Console.Error.WriteLine("[FAIL] Could not read session ID.");
                return 1;
            }

            List<ProcessSnapshot> procs = NativeQueries.SnapshotProcesses("chrome.exe");
            Console.WriteLine(string.Format("[PASS] SnapshotProcesses(chrome.exe) -> {0} process(es)", procs.Count));

            IntPtr unowned = Win32.CreateWindowExW(
                0x08000000, "Static", "KillChromeSelfTestUnowned",
                0x80000000 | 0x10000000, -32000, -32000, 10, 10,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            IntPtr owned = Win32.CreateWindowExW(
                0x08000000, "Static", "KillChromeSelfTestOwned",
                0x80000000 | 0x10000000, -32000, -32000, 10, 10,
                unowned, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

            try
            {
                if (unowned == IntPtr.Zero || owned == IntPtr.Zero)
                {
                    Console.Error.WriteLine("[FAIL] Failed to create test Win32 windows.");
                    return 1;
                }
                Dictionary<uint, List<VisibleWindowInfo>> map = NativeQueries.EnumerateVisibleChromeWindows("Static");
                uint myPid = Win32.GetCurrentProcessId();
                List<VisibleWindowInfo> myWins;
                if (!map.TryGetValue(myPid, out myWins))
                {
                    Console.Error.WriteLine("[FAIL] EnumWindows did not detect unowned test window.");
                    return 1;
                }

                bool foundUnowned = false;
                bool foundOwned = false;
                for (int i = 0; i < myWins.Count; i++)
                {
                    if (myWins[i].Hwnd == unowned) foundUnowned = true;
                    if (myWins[i].Hwnd == owned) foundOwned = true;
                }
                if (!foundUnowned || foundOwned)
                {
                    Console.Error.WriteLine(string.Format("[FAIL] Window filter mismatch (unowned={0}, owned={1})", foundUnowned, foundOwned));
                    return 1;
                }
                Console.WriteLine("[PASS] Win32 EnumWindows + GW_OWNER filter verified.");
            }
            finally
            {
                if (owned != IntPtr.Zero) Win32.DestroyWindow(owned);
                if (unowned != IntPtr.Zero) Win32.DestroyWindow(unowned);
            }

            if (!ReaperEngine.IsExcludedBrowser("chrome.exe --headless=new") ||
                !ReaperEngine.IsExcludedBrowser("chrome.exe --remote-debugging-port=9222") ||
                ReaperEngine.IsExcludedBrowser("chrome.exe --app=https://calendar.google.com"))
            {
                Console.Error.WriteLine("[FAIL] Browser exclusion rule check failed.");
                return 1;
            }

            ProcessSnapshot main = new ProcessSnapshot
            {
                Pid = 100, Ppid = 1, SessionId = sid.Value, CreationTicks = 2000, CommandLine = "chrome.exe"
            };
            ProcessSnapshot childValid = new ProcessSnapshot
            {
                Pid = 101, Ppid = 100, SessionId = sid.Value, CreationTicks = 2100, CommandLine = "chrome.exe --type=renderer"
            };
            ProcessSnapshot childRecycled = new ProcessSnapshot
            {
                Pid = 102, Ppid = 100, SessionId = sid.Value, CreationTicks = 1500, CommandLine = "chrome.exe --type=utility"
            };
            ProcessSnapshot otherSession = new ProcessSnapshot
            {
                Pid = 103, Ppid = 1, SessionId = sid.Value + 1, CreationTicks = 2000, CommandLine = "chrome.exe"
            };

            if (!ReaperEngine.IsMainBrowserProcess(main, sid.Value) ||
                ReaperEngine.IsMainBrowserProcess(childValid, sid.Value) ||
                ReaperEngine.IsMainBrowserProcess(otherSession, sid.Value))
            {
                Console.Error.WriteLine("[FAIL] Main browser detection check failed.");
                return 1;
            }

            List<ProcessSnapshot> tree = ReaperEngine.CollectProcessTree(main, new List<ProcessSnapshot> { main, childValid, childRecycled });
            if (tree.Count != 1 || tree[0].Pid != 101)
            {
                Console.Error.WriteLine("[FAIL] Process tree PID-reuse guard failed.");
                return 1;
            }
            Console.WriteLine("[PASS] Exclusion, session isolation, and PID-reuse checks verified.");
            return 0;
        }

        private static int PrintStatus()
        {
            uint? sid = NativeQueries.GetCurrentSessionId();
            List<ProcessSnapshot> procs = NativeQueries.SnapshotProcesses("chrome.exe");
            Dictionary<uint, List<VisibleWindowInfo>> wins = NativeQueries.EnumerateVisibleChromeWindows("Chrome_WidgetWin_1");
            long totalRam = 0;
            for (int i = 0; i < procs.Count; i++) totalRam += procs[i].RamBytes;

            Console.WriteLine(string.Format("Session: {0} | Chrome Processes: {1} ({2})",
                sid, procs.Count, ReaperEngine.FormatMemory(totalRam)));
            if (sid.HasValue)
            {
                for (int i = 0; i < procs.Count; i++)
                {
                    if (!ReaperEngine.IsMainBrowserProcess(procs[i], sid.Value)) continue;
                    List<VisibleWindowInfo> list;
                    int winCount = wins.TryGetValue(procs[i].Pid, out list) ? list.Count : 0;
                    Console.WriteLine(string.Format("  Main PID={0} visible_windows={1} excluded={2} cmd={3}",
                        procs[i].Pid, winCount, ReaperEngine.IsExcludedBrowser(procs[i].CommandLine), procs[i].CommandLine));
                }
            }
            return 0;
        }

        private static List<ProcessSnapshot> FindOldPythonDaemons()
        {
            List<ProcessSnapshot> list = new List<ProcessSnapshot>();
            List<ProcessSnapshot> pys = NativeQueries.SnapshotProcesses("python.exe", "pythonw.exe");
            for (int i = 0; i < pys.Count; i++)
            {
                string cmd = pys[i].CommandLine;
                if (!string.IsNullOrEmpty(cmd) &&
                    cmd.IndexOf("killchrome.py", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    cmd.IndexOf("daemon", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    list.Add(pys[i]);
                }
            }
            return list;
        }

        private static IntPtr AcquireMutexOrOfferTakeover()
        {
            IntPtr mutex = Win32.CreateMutexW(IntPtr.Zero, true, MutexName);
            int err = Marshal.GetLastWin32Error();
            if (mutex != IntPtr.Zero && err != Win32.ERROR_ALREADY_EXISTS)
            {
                return mutex;
            }
            if (mutex != IntPtr.Zero)
            {
                Win32.CloseHandle(mutex);
            }

            List<ProcessSnapshot> oldPy = FindOldPythonDaemons();
            if (oldPy.Count > 0)
            {
                DialogResult ans = MessageBox.Show(
                    "偵測到舊的 Python 背景版 KillChrome 正在運行。\n\n是否先停止舊版，並由本程式（KillChrome.exe）接管？",
                    "KillChrome",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question
                );
                if (ans == DialogResult.Yes)
                {
                    for (int i = 0; i < oldPy.Count; i++)
                    {
                        if (oldPy[i].CreationTicks.HasValue)
                        {
                            NativeQueries.TerminatePidVerified(oldPy[i].Pid, oldPy[i].CreationTicks.Value);
                        }
                    }
                    Thread.Sleep(250);
                    mutex = Win32.CreateMutexW(IntPtr.Zero, true, MutexName);
                    if (mutex != IntPtr.Zero && Marshal.GetLastWin32Error() != Win32.ERROR_ALREADY_EXISTS)
                    {
                        return mutex;
                    }
                    if (mutex != IntPtr.Zero) Win32.CloseHandle(mutex);
                }
                return IntPtr.Zero;
            }

            MessageBox.Show(
                "KillChrome 已經在右下角系統匣運行中！",
                "KillChrome",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
            return IntPtr.Zero;
        }

        [STAThread]
        private static int Main(string[] args)
        {
            bool dryRun = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--self-test")
                {
                    return RunSelfTest();
                }
                if (a == "--status")
                {
                    return PrintStatus();
                }
                if (a == "--dry-run")
                {
                    dryRun = true;
                }
            }

            Win32.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            IntPtr mutex = AcquireMutexOrOfferTakeover();
            if (mutex == IntPtr.Zero)
            {
                return 0;
            }

            Logger logger = new Logger(GetLogPath());
            TrayApplicationContext ctx = new TrayApplicationContext(logger, dryRun, mutex);
            Application.Run(ctx);
            return 0;
        }
    }
}

