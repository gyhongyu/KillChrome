using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("KillChrome 2.0")]
[assembly: AssemblyDescription("Event-driven Chrome & PWA lifecycle guard for Windows (with clean-exit recovery)")]
[assembly: AssemblyProduct("KillChrome")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace KillChrome
{
    internal static class Program
    {
        private const string MutexName = @"Local\KillChrome_Daemon_Mutex";

        private static string GetLogPath()
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(baseDir, "KillChrome", "killchrome_v2.log");
        }

        private static bool RunExitHealerTests(uint sid)
        {
            string expectedDefault = ChromeExitHealer.GetDefaultUserDataDir();
            if (!string.Equals(
                    ChromeExitHealer.ResolveUserDataDir("\"chrome.exe\" --profile-directory=Default"),
                    expectedDefault, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("[FAIL] Default user-data-dir fallback failed.");
                return false;
            }

            string customSpaceDir = ChromeExitHealer.NormalizeDirPath(@"C:\Temp\My Chrome Dir");
            string[] cmdForms = new string[]
            {
                "\"chrome.exe\" \"--user-data-dir=C:\\Temp\\My Chrome Dir\" --app=https://example.com",
                "\"chrome.exe\" --user-data-dir=\"C:\\Temp\\My Chrome Dir\" --no-first-run",
                "\"chrome.exe\" --user-data-dir=C:\\Temp\\MyChromePlain",
                "\"chrome.exe\" --user-data-dir \"C:\\Temp\\My Chrome Dir\""
            };
            string[] expectedDirs = new string[]
            {
                customSpaceDir,
                customSpaceDir,
                ChromeExitHealer.NormalizeDirPath(@"C:\Temp\MyChromePlain"),
                customSpaceDir
            };
            for (int i = 0; i < cmdForms.Length; i++)
            {
                string resolved = ChromeExitHealer.ResolveUserDataDir(cmdForms[i]);
                if (!string.Equals(resolved, expectedDirs[i], StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine(string.Format("[FAIL] ResolveUserDataDir mismatch form={0} got={1}", i, resolved));
                    return false;
                }
            }

            List<ProcessSnapshot> busyProcs = new List<ProcessSnapshot>();
            busyProcs.Add(new ProcessSnapshot
            {
                Pid = 9001,
                Ppid = 1,
                SessionId = sid,
                CreationTicks = 1000,
                CommandLine = "\"chrome.exe\" --user-data-dir=\"C:\\Temp\\My Chrome Dir\""
            });
            if (!ChromeExitHealer.IsUserDataDirInUse(customSpaceDir, busyProcs))
            {
                Console.Error.WriteLine("[FAIL] IsUserDataDirInUse failed to detect matching live process.");
                return false;
            }
            if (ChromeExitHealer.IsUserDataDirInUse(ChromeExitHealer.NormalizeDirPath(@"C:\Temp\OtherDir"), busyProcs))
            {
                Console.Error.WriteLine("[FAIL] IsUserDataDirInUse falsely blocked unrelated directory.");
                return false;
            }

            string tempRoot = Path.Combine(Path.GetTempPath(), "KillChromeSelfTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                string profDefault = Path.Combine(tempRoot, "Default");
                string profClean = Path.Combine(tempRoot, "Profile 2");
                string profReadOnly = Path.Combine(tempRoot, "Profile 3");
                Directory.CreateDirectory(profDefault);
                Directory.CreateDirectory(profClean);
                Directory.CreateDirectory(profReadOnly);

                string decoy = "\"ext_cache\":{\"sample\":\"\\\"exit_type\\\":\\\"Crashed\\\"\",\"title\":\"測試視窗 \\\"quote\\\"\"}";
                string defaultJson = "{\"extensions\":{" + decoy + "},\"profile\":{\"content_settings\":{},\"exit_type\":\"Crashed\",\"exited_cleanly\":false,\"name\":\"中文用戶\"}}";
                string cleanJson = "{\"profile\":{\"exit_type\":\"Normal\",\"name\":\"KeepUntouched\"}}";
                string readOnlyJson = "{\"profile\":{\"exit_type\":\"Crashed\"}}";
                string localStateJson = "{\"glic\":{\"launcher_enabled\":true},\"user_experience_metrics\":{\"stability\":{\"exited_cleanly\":false,\"id\":42}}}";

                UTF8Encoding utf8 = new UTF8Encoding(false);
                string defaultPath = Path.Combine(profDefault, "Preferences");
                string cleanPath = Path.Combine(profClean, "Preferences");
                string roPath = Path.Combine(profReadOnly, "Preferences");
                string lsPath = Path.Combine(tempRoot, "Local State");

                File.WriteAllText(defaultPath, defaultJson, utf8);
                File.WriteAllText(cleanPath, cleanJson, utf8);
                File.WriteAllText(roPath, readOnlyJson, utf8);
                File.SetAttributes(roPath, FileAttributes.ReadOnly);
                File.WriteAllText(lsPath, localStateJson, utf8);

                int healed = ChromeExitHealer.HealUserDataCleanExit(tempRoot, null);
                if (healed != 2)
                {
                    Console.Error.WriteLine(string.Format("[FAIL] Expected 2 healed files (Default + Local State), got {0}.", healed));
                    return false;
                }

                string defaultAfter = File.ReadAllText(defaultPath, utf8);
                string expectedDefaultAfter = "{\"extensions\":{" + decoy + "},\"profile\":{\"content_settings\":{},\"exit_type\":\"Normal\",\"exited_cleanly\":true,\"name\":\"中文用戶\"}}";
                if (!string.Equals(defaultAfter, expectedDefaultAfter, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("[FAIL] Default Preferences surgical patch altered unexpected content: " + defaultAfter);
                    return false;
                }

                string cleanAfter = File.ReadAllText(cleanPath, utf8);
                if (!string.Equals(cleanAfter, cleanJson, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("[FAIL] Already-clean Preferences should remain untouched.");
                    return false;
                }

                string roAfter = File.ReadAllText(roPath, utf8);
                if (!string.Equals(roAfter, readOnlyJson, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("[FAIL] ReadOnly Preferences should not be modified.");
                    return false;
                }

                string lsAfter = File.ReadAllText(lsPath, utf8);
                string expectedLsAfter = "{\"glic\":{\"launcher_enabled\":true},\"user_experience_metrics\":{\"stability\":{\"exited_cleanly\":true,\"id\":42}}}";
                if (!string.Equals(lsAfter, expectedLsAfter, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("[FAIL] Local State surgical patch mismatch: " + lsAfter);
                    return false;
                }

                Console.WriteLine("[PASS] ChromeExitHealer surgical JSON & UserData safety tests verified.");
                return true;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempRoot))
                    {
                        string[] allFiles = Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories);
                        for (int i = 0; i < allFiles.Length; i++)
                        {
                            File.SetAttributes(allFiles[i], FileAttributes.Normal);
                        }
                        Directory.Delete(tempRoot, true);
                    }
                }
                catch
                {
                }
            }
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
            IntPtr hiddenUnowned = Win32.CreateWindowExW(
                0x08000000, "Static", "KillChromeSelfTestHidden",
                0x80000000, -32000, -32000, 10, 10,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

            try
            {
                if (unowned == IntPtr.Zero || owned == IntPtr.Zero || hiddenUnowned == IntPtr.Zero)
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
                bool foundHidden = false;
                for (int i = 0; i < myWins.Count; i++)
                {
                    if (myWins[i].Hwnd == unowned) foundUnowned = true;
                    if (myWins[i].Hwnd == owned) foundOwned = true;
                    if (myWins[i].Hwnd == hiddenUnowned) foundHidden = true;
                }
                if (!foundUnowned || foundOwned || foundHidden)
                {
                    Console.Error.WriteLine(string.Format("[FAIL] Window filter mismatch (unowned={0}, owned={1}, hidden={2})", foundUnowned, foundOwned, foundHidden));
                    return 1;
                }
                if (NativeQueries.CountHiddenTopLevelWindows(myPid, "Static") < 1)
                {
                    Console.Error.WriteLine("[FAIL] CountHiddenTopLevelWindows did not detect hidden test window.");
                    return 1;
                }
                Console.WriteLine("[PASS] Win32 EnumWindows + GW_OWNER + hidden-window filter verified.");
            }
            finally
            {
                if (hiddenUnowned != IntPtr.Zero) Win32.DestroyWindow(hiddenUnowned);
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

            if (Math.Abs(ReaperEngine.GetRequiredMinAgeSec(true, "chrome.exe --single-argument http://127.0.0.1") - 2.0) > 0.01 ||
                Math.Abs(ReaperEngine.GetRequiredMinAgeSec(false, "chrome.exe --no-startup-window /prefetch:5") - 12.0) > 0.01 ||
                Math.Abs(ReaperEngine.GetRequiredMinAgeSec(false, "chrome.exe --single-argument http://127.0.0.1:58292/qr") - 60.0) > 0.01)
            {
                Console.Error.WriteLine("[FAIL] Cold-launch min-age guardrail check failed.");
                return 1;
            }

            long fakeNow = 5000000000L;
            List<ProcessSnapshot> activeChildren = new List<ProcessSnapshot>();
            activeChildren.Add(new ProcessSnapshot { Pid = 201, Ppid = 100, CreationTicks = fakeNow - 50000000L });
            List<ProcessSnapshot> staleChildren = new List<ProcessSnapshot>();
            staleChildren.Add(new ProcessSnapshot { Pid = 202, Ppid = 100, CreationTicks = fakeNow - 200000000L });
            if (!ReaperEngine.HasRecentChildActivity(activeChildren, fakeNow) ||
                ReaperEngine.HasRecentChildActivity(staleChildren, fakeNow))
            {
                Console.Error.WriteLine("[FAIL] Recent child-activity guard check failed.");
                return 1;
            }
            Console.WriteLine("[PASS] Cold-launch protection & recent child-activity guard verified.");

            if (!RunExitHealerTests(sid.Value))
            {
                return 1;
            }
            return 0;
        }

        private static int PrintStatus()
        {
            uint? sid = NativeQueries.GetCurrentSessionId();
            List<ProcessSnapshot> procs = NativeQueries.SnapshotProcesses("chrome.exe");
            Dictionary<uint, List<VisibleWindowInfo>> wins = NativeQueries.EnumerateVisibleChromeWindows("Chrome_WidgetWin_1");
            long totalRam = 0;
            for (int i = 0; i < procs.Count; i++) totalRam += procs[i].RamBytes;

            Console.WriteLine(string.Format("Version: 2.0 | Session: {0} | Chrome Processes: {1} ({2})",
                sid, procs.Count, ReaperEngine.FormatMemory(totalRam)));
            if (sid.HasValue)
            {
                for (int i = 0; i < procs.Count; i++)
                {
                    if (!ReaperEngine.IsMainBrowserProcess(procs[i], sid.Value)) continue;
                    List<VisibleWindowInfo> list;
                    int winCount = wins.TryGetValue(procs[i].Pid, out list) ? list.Count : 0;
                    Console.WriteLine(string.Format("  Main PID={0} visible_windows={1} excluded={2} user_data={3} cmd={4}",
                        procs[i].Pid, winCount, ReaperEngine.IsExcludedBrowser(procs[i].CommandLine),
                        ChromeExitHealer.ResolveUserDataDir(procs[i].CommandLine), procs[i].CommandLine));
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
                    "偵測到舊的 Python 背景版 KillChrome 正在運行。\n\n是否先停止舊版，並由 KillChrome 2.0 接管？",
                    "KillChrome 2.0",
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
                "KillChrome（或 2.0）已經在右下角系統匣運行中！",
                "KillChrome 2.0",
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

