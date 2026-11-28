using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace KillChrome
{
    internal sealed class Logger
    {
        private readonly object _sync = new object();
        private readonly string _logPath;

        public Logger(string logPath)
        {
            _logPath = logPath;
            string dir = Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        public string LogPath
        {
            get { return _logPath; }
        }

        public void Info(string msg)
        {
            Write("INFO", msg);
        }

        public void Warn(string msg)
        {
            Write("WARN", msg);
        }

        public void Error(string msg)
        {
            Write("ERROR", msg);
        }

        private void Write(string level, string msg)
        {
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss}  [{1}]  {2}", DateTime.Now, level, msg);
            lock (_sync)
            {
                try
                {
                    FileInfo fi = new FileInfo(_logPath);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        string bak = _logPath + ".1";
                        if (File.Exists(bak))
                        {
                            File.Delete(bak);
                        }
                        File.Move(_logPath, bak);
                    }
                    File.AppendAllText(_logPath, line + Environment.NewLine, new UTF8Encoding(false));
                }
                catch
                {
                }
            }
        }
    }

    internal sealed class ReaperEngine
    {
        private static readonly Regex ExcludeRegex = new Regex(
            @"--headless|--remote-debugging|--enable-automation|--test-type|" +
            @"--remote-allow-origins|--load-extension|--disable-extensions-except|" +
            @"playwright|puppeteer|selenium|chromedriver|webdriver|mcp-chrome",
            RegexOptions.IgnoreCase | RegexOptions.Compiled
        );

        private static readonly Regex TypeFlagRegex = new Regex(@"(?:^|\s)--type=", RegexOptions.Compiled);
        private static readonly Regex NoStartupWindowRegex = new Regex(@"(?:^|\s)--no-startup-window(?:\s|=|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private const int GracefulWaitMs = 2200;
        private const int CpuSampleMs = 350;
        private const double CpuBusyThresholdPct = 3.0;
        private const double MaxBusyExtensionSec = 5.0;
        private const int ChildExitWaitMs = 1200;
        private const double SilentAutostartMinAgeSec = 12.0;
        private const double ColdLaunchMinAgeSec = 60.0;
        private const double RecentChildSpawnGuardSec = 15.0;
        private const double EventMinAgeSec = 2.0;
        private const double DownloadGuardSec = 15.0;
        private const double DryRunCooldownSec = 25.0;

        private readonly Logger _logger;
        private readonly bool _dryRun;
        private readonly uint? _sessionId;
        private readonly object _lock = new object();
        private int _showSeq;
        private readonly HashSet<IntPtr> _knownHwnds = new HashSet<IntPtr>();
        private readonly Dictionary<uint, long> _pidsWithWindow = new Dictionary<uint, long>();
        private readonly Dictionary<string, DateTime> _dryRunCooldown = new Dictionary<string, DateTime>();

        public event Action<uint, int, long> CleanupCompleted;

        public ReaperEngine(Logger logger, bool dryRun)
        {
            _logger = logger;
            _dryRun = dryRun;
            _sessionId = NativeQueries.GetCurrentSessionId();
        }

        public uint? SessionId
        {
            get { return _sessionId; }
        }

        public static bool HasTypeFlag(string cmdLine)
        {
            if (string.IsNullOrEmpty(cmdLine))
            {
                return false;
            }
            return TypeFlagRegex.IsMatch(cmdLine);
        }

        public static bool IsNoStartupWindowLaunch(string cmdLine)
        {
            if (string.IsNullOrEmpty(cmdLine))
            {
                return false;
            }
            return NoStartupWindowRegex.IsMatch(cmdLine);
        }

        public static double GetRequiredMinAgeSec(bool hasShownWindow, string cmdLine)
        {
            if (hasShownWindow)
            {
                return EventMinAgeSec;
            }
            if (IsNoStartupWindowLaunch(cmdLine))
            {
                return SilentAutostartMinAgeSec;
            }
            return ColdLaunchMinAgeSec;
        }

        public static bool HasRecentChildActivity(List<ProcessSnapshot> tree, long nowTicks)
        {
            if (tree == null || tree.Count == 0)
            {
                return false;
            }
            long guardTicks = (long)(RecentChildSpawnGuardSec * 10000000.0);
            for (int i = 0; i < tree.Count; i++)
            {
                long? created = tree[i].CreationTicks;
                if (!created.HasValue)
                {
                    continue;
                }
                long ageTicks = nowTicks - created.Value;
                if (ageTicks >= 0 && ageTicks < guardTicks)
                {
                    return true;
                }
            }
            return false;
        }

        public void RegisterHwnd(IntPtr hwnd, uint pid, bool isShow)
        {
            lock (_lock)
            {
                _knownHwnds.Add(hwnd);
                if (pid != 0)
                {
                    _pidsWithWindow[pid] = Environment.TickCount;
                }
                if (isShow)
                {
                    _showSeq++;
                }
            }
        }

        public bool IsKnownHwnd(IntPtr hwnd)
        {
            lock (_lock)
            {
                return _knownHwnds.Contains(hwnd);
            }
        }

        public bool PopKnownHwnd(IntPtr hwnd)
        {
            lock (_lock)
            {
                return _knownHwnds.Remove(hwnd);
            }
        }

        public int GetShowSeq()
        {
            lock (_lock)
            {
                return _showSeq;
            }
        }

        private void SyncVisibleWindows(Dictionary<uint, List<VisibleWindowInfo>> windowsByPid, HashSet<uint> livePids)
        {
            long nowTick = Environment.TickCount;
            lock (_lock)
            {
                foreach (KeyValuePair<uint, List<VisibleWindowInfo>> kv in windowsByPid)
                {
                    if (kv.Value.Count > 0)
                    {
                        _pidsWithWindow[kv.Key] = nowTick;
                        for (int i = 0; i < kv.Value.Count; i++)
                        {
                            _knownHwnds.Add(kv.Value[i].Hwnd);
                        }
                    }
                }

                List<uint> dead = new List<uint>();
                foreach (uint pid in _pidsWithWindow.Keys)
                {
                    if (!livePids.Contains(pid))
                    {
                        dead.Add(pid);
                    }
                }
                for (int i = 0; i < dead.Count; i++)
                {
                    _pidsWithWindow.Remove(dead[i]);
                }

                if (_knownHwnds.Count > 200)
                {
                    List<IntPtr> invalid = new List<IntPtr>();
                    foreach (IntPtr h in _knownHwnds)
                    {
                        if (!Win32.IsWindow(h))
                        {
                            invalid.Add(h);
                        }
                    }
                    for (int i = 0; i < invalid.Count; i++)
                    {
                        _knownHwnds.Remove(invalid[i]);
                    }
                }
            }
        }

        private bool HasPidShownWindow(uint pid)
        {
            lock (_lock)
            {
                return _pidsWithWindow.ContainsKey(pid);
            }
        }

        public static bool IsMainBrowserProcess(ProcessSnapshot proc, uint currentSession)
        {
            if (!proc.SessionId.HasValue || proc.SessionId.Value != currentSession)
            {
                return false;
            }
            if (string.IsNullOrEmpty(proc.CommandLine) || !proc.CreationTicks.HasValue)
            {
                return false;
            }
            return !HasTypeFlag(proc.CommandLine);
        }

        public static bool IsExcludedBrowser(string cmdLine)
        {
            return ExcludeRegex.IsMatch(cmdLine);
        }

        public static bool HasRecentCrDownload()
        {
            try
            {
                string downloads = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Downloads"
                );
                if (!Directory.Exists(downloads))
                {
                    return false;
                }
                DateTime cutoff = DateTime.UtcNow.AddSeconds(-DownloadGuardSec);
                string[] files = Directory.GetFiles(downloads, "*.crdownload");
                for (int i = 0; i < files.Length; i++)
                {
                    if (File.GetLastWriteTimeUtc(files[i]) >= cutoff)
                    {
                        return true;
                    }
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        public static List<ProcessSnapshot> CollectProcessTree(ProcessSnapshot root, List<ProcessSnapshot> allProcs)
        {
            List<ProcessSnapshot> children = new List<ProcessSnapshot>();
            if (!root.CreationTicks.HasValue)
            {
                return children;
            }

            HashSet<uint> seen = new HashSet<uint>();
            seen.Add(root.Pid);
            Queue<uint> q = new Queue<uint>();
            q.Enqueue(root.Pid);

            while (q.Count > 0)
            {
                uint cur = q.Dequeue();
                for (int i = 0; i < allProcs.Count; i++)
                {
                    ProcessSnapshot p = allProcs[i];
                    if (seen.Contains(p.Pid) || p.Ppid != cur)
                    {
                        continue;
                    }
                    if (!p.CreationTicks.HasValue || p.CreationTicks.Value < root.CreationTicks.Value)
                    {
                        continue;
                    }
                    seen.Add(p.Pid);
                    children.Add(p);
                    q.Enqueue(p.Pid);
                }
            }
            return children;
        }

        private static double MeasureTreeCpuPercent(List<uint> pids)
        {
            if (pids.Count == 0)
            {
                return 0.0;
            }
            Stopwatch sw = Stopwatch.StartNew();
            long c0 = NativeQueries.SamplePidsCpuTicks(pids);
            Thread.Sleep(CpuSampleMs);
            long c1 = NativeQueries.SamplePidsCpuTicks(pids);
            sw.Stop();

            double elapsedTicks = Math.Max(1.0, sw.Elapsed.TotalSeconds * 10000000.0);
            int cores = Math.Max(1, Environment.ProcessorCount);
            long delta = Math.Max(0L, c1 - c0);
            return (delta / (elapsedTicks * cores)) * 100.0;
        }

        private static bool VerifyStillIdleAndWindowless(ProcessSnapshot main, List<ProcessSnapshot> tree)
        {
            Dictionary<uint, List<VisibleWindowInfo>> windows = NativeQueries.EnumerateVisibleChromeWindows("Chrome_WidgetWin_1");
            List<VisibleWindowInfo> list;
            if (windows.TryGetValue(main.Pid, out list) && list.Count > 0)
            {
                return false;
            }

            uint fgPid = NativeQueries.GetForegroundPid();
            if (fgPid == main.Pid)
            {
                return false;
            }
            for (int i = 0; i < tree.Count; i++)
            {
                if (tree[i].Pid == fgPid)
                {
                    return false;
                }
            }

            if (HasRecentCrDownload())
            {
                return false;
            }
            return true;
        }

        public static string FormatMemory(long bytes)
        {
            double mb = bytes / (1024.0 * 1024.0);
            if (mb >= 1024.0)
            {
                return string.Format("{0:F2} GB", mb / 1024.0);
            }
            return string.Format("{0:F1} MB", mb);
        }

        private ProcessSnapshot FindMatchingMain(List<ProcessSnapshot> procs, uint pid, long creationTicks)
        {
            for (int j = 0; j < procs.Count; j++)
            {
                if (procs[j].Pid == pid && procs[j].CreationTicks == creationTicks)
                {
                    return procs[j];
                }
            }
            return null;
        }

        public int EvaluateOnce(string triggerSource)
        {
            if (!_sessionId.HasValue || _sessionId.Value == 0)
            {
                _logger.Error("Refusing to run in Session 0 or unknown session.");
                return 0;
            }

            List<ProcessSnapshot> procs = NativeQueries.SnapshotProcesses("chrome.exe");
            if (procs.Count == 0)
            {
                _dryRunCooldown.Clear();
                return 0;
            }

            List<ProcessSnapshot> mains = new List<ProcessSnapshot>();
            HashSet<uint> liveMainPids = new HashSet<uint>();
            for (int i = 0; i < procs.Count; i++)
            {
                if (IsMainBrowserProcess(procs[i], _sessionId.Value))
                {
                    mains.Add(procs[i]);
                    liveMainPids.Add(procs[i].Pid);
                }
            }
            if (mains.Count == 0)
            {
                return 0;
            }

            Dictionary<uint, List<VisibleWindowInfo>> windowsByPid = NativeQueries.EnumerateVisibleChromeWindows("Chrome_WidgetWin_1");
            SyncVisibleWindows(windowsByPid, liveMainPids);

            long nowTicks;
            Win32.GetSystemTimeAsFileTime(out nowTicks);
            int acted = 0;
            HashSet<string> touchedUserDataDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < mains.Count; i++)
            {
                ProcessSnapshot main = mains[i];
                if (!main.CreationTicks.HasValue || string.IsNullOrEmpty(main.CommandLine))
                {
                    continue;
                }
                if (IsExcludedBrowser(main.CommandLine))
                {
                    continue;
                }

                List<VisibleWindowInfo> wins;
                if (windowsByPid.TryGetValue(main.Pid, out wins) && wins.Count > 0)
                {
                    continue;
                }

                bool hasShownWindow = HasPidShownWindow(main.Pid);
                double ageSec = Math.Max(0.0, (nowTicks - main.CreationTicks.Value) / 10000000.0);
                double minAge = GetRequiredMinAgeSec(hasShownWindow, main.CommandLine);
                if (ageSec < minAge)
                {
                    continue;
                }

                string key = string.Format("{0}|{1}", main.Pid, main.CreationTicks.Value);
                DateTime lastDry;
                if (_dryRun && _dryRunCooldown.TryGetValue(key, out lastDry))
                {
                    if ((DateTime.UtcNow - lastDry).TotalSeconds < DryRunCooldownSec)
                    {
                        continue;
                    }
                }

                List<ProcessSnapshot> tree = CollectProcessTree(main, procs);
                if (!hasShownWindow && HasRecentChildActivity(tree, nowTicks))
                {
                    continue;
                }
                if (!VerifyStillIdleAndWindowless(main, tree))
                {
                    continue;
                }

                int showSeqBefore = GetShowSeq();
                if (triggerSource == "win_event")
                {
                    if (NativeQueries.WaitProcessExit(main.Pid, main.CreationTicks.Value, GracefulWaitMs))
                    {
                        _logger.Info(string.Format("Chrome main={0} exited gracefully within {1}ms.", main.Pid, GracefulWaitMs));
                        continue;
                    }
                }

                if (GetShowSeq() != showSeqBefore)
                {
                    continue;
                }

                List<ProcessSnapshot> procsAfter = NativeQueries.SnapshotProcesses("chrome.exe");
                ProcessSnapshot mainAfter = FindMatchingMain(procsAfter, main.Pid, main.CreationTicks.Value);
                if (mainAfter == null)
                {
                    continue;
                }

                List<ProcessSnapshot> treeAfter = CollectProcessTree(mainAfter, procsAfter);
                if (!VerifyStillIdleAndWindowless(mainAfter, treeAfter))
                {
                    continue;
                }

                Stopwatch busyWatch = Stopwatch.StartNew();
                while (busyWatch.Elapsed.TotalSeconds < MaxBusyExtensionSec)
                {
                    List<uint> checkPids = new List<uint>();
                    checkPids.Add(mainAfter.Pid);
                    for (int k = 0; k < treeAfter.Count; k++)
                    {
                        checkPids.Add(treeAfter[k].Pid);
                    }

                    double cpuPct = MeasureTreeCpuPercent(checkPids);
                    if (cpuPct < CpuBusyThresholdPct)
                    {
                        break;
                    }

                    if (NativeQueries.WaitProcessExit(mainAfter.Pid, mainAfter.CreationTicks.Value, 450) ||
                        GetShowSeq() != showSeqBefore)
                    {
                        mainAfter = null;
                        break;
                    }

                    procsAfter = NativeQueries.SnapshotProcesses("chrome.exe");
                    mainAfter = FindMatchingMain(procsAfter, main.Pid, main.CreationTicks.Value);
                    if (mainAfter == null)
                    {
                        break;
                    }

                    treeAfter = CollectProcessTree(mainAfter, procsAfter);
                    if (!VerifyStillIdleAndWindowless(mainAfter, treeAfter))
                    {
                        mainAfter = null;
                        break;
                    }
                }

                if (mainAfter == null ||
                    !VerifyStillIdleAndWindowless(mainAfter, treeAfter) ||
                    GetShowSeq() != showSeqBefore)
                {
                    continue;
                }

                long nowAfterTicks;
                Win32.GetSystemTimeAsFileTime(out nowAfterTicks);
                bool shownAfter = HasPidShownWindow(mainAfter.Pid);
                if (!shownAfter && HasRecentChildActivity(treeAfter, nowAfterTicks))
                {
                    continue;
                }

                long totalRam = mainAfter.RamBytes;
                for (int k = 0; k < treeAfter.Count; k++)
                {
                    totalRam += treeAfter[k].RamBytes;
                }

                int hiddenHwnds = shownAfter ? 0 : NativeQueries.CountHiddenTopLevelWindows(mainAfter.Pid, "Chrome_WidgetWin_1");

                if (_dryRun)
                {
                    _logger.Info(string.Format(
                        "DRYRUN would terminate main={0} children={1} ram={2} trigger={3} shown={4} hidden_hwnds={5} cmd={6}",
                        mainAfter.Pid, treeAfter.Count, FormatMemory(totalRam), triggerSource, shownAfter, hiddenHwnds, mainAfter.CommandLine));
                    _dryRunCooldown[key] = DateTime.UtcNow;
                    acted++;
                    continue;
                }

                string userDataDir = ChromeExitHealer.ResolveUserDataDir(mainAfter.CommandLine);
                _logger.Info(string.Format(
                    "CLEANUP terminating main={0} children={1} ram={2} trigger={3} shown={4} hidden_hwnds={5} cmd={6}",
                    mainAfter.Pid, treeAfter.Count, FormatMemory(totalRam), triggerSource, shownAfter, hiddenHwnds, mainAfter.CommandLine));

                NativeQueries.TerminatePidVerified(mainAfter.Pid, mainAfter.CreationTicks.Value);
                NativeQueries.WaitMultipleProcessesExit(treeAfter, ChildExitWaitMs);

                int swept = 0;
                for (int k = 0; k < treeAfter.Count; k++)
                {
                    if (treeAfter[k].CreationTicks.HasValue &&
                        NativeQueries.TerminatePidVerified(treeAfter[k].Pid, treeAfter[k].CreationTicks.Value))
                    {
                        swept++;
                    }
                }

                if (!string.IsNullOrEmpty(userDataDir))
                {
                    touchedUserDataDirs.Add(userDataDir);
                }

                _logger.Info(string.Format(
                    "CLEANUP complete main={0} swept_leftovers={1} freed~={2}",
                    mainAfter.Pid, swept, FormatMemory(totalRam)));

                Action<uint, int, long> handler = CleanupCompleted;
                if (handler != null)
                {
                    handler(mainAfter.Pid, treeAfter.Count + 1, totalRam);
                }
                acted++;
            }

            if (!_dryRun && touchedUserDataDirs.Count > 0)
            {
                List<ProcessSnapshot> remainingProcs = NativeQueries.SnapshotProcesses("chrome.exe");
                foreach (string dir in touchedUserDataDirs)
                {
                    if (ChromeExitHealer.IsUserDataDirInUse(dir, remainingProcs))
                    {
                        _logger.Info("HEAL deferred because another chrome.exe still uses: " + dir);
                        continue;
                    }
                    ChromeExitHealer.HealUserDataCleanExit(dir, _logger);
                }
            }

            return acted;
        }
    }
}

