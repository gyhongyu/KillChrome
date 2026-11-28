using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KillChrome
{
    internal sealed class TrayApplicationContext : ApplicationContext
    {
        private const string RunRegSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppValueName = "KillChrome";

        private readonly Logger _logger;
        private readonly ReaperEngine _engine;
        private readonly IntPtr _mutexHandle;
        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _pauseItem;
        private readonly ToolStripMenuItem _autostartItem;
        private readonly System.Windows.Forms.Timer _fallbackTimer;

        private readonly AutoResetEvent _wakeupEvent = new AutoResetEvent(false);
        private readonly ManualResetEventSlim _stopEvent = new ManualResetEventSlim(false);
        private readonly object _triggerLock = new object();
        private string _pendingTrigger = "timer";

        private readonly Win32.WinEventDelegate _winEventDelegate;
        private IntPtr _winEventHook;
        private Thread _workerThread;
        private bool _paused;
        private readonly CleanupStats _stats = new CleanupStats();
        private Icon _activeIcon;
        private Icon _pausedIcon;

        public TrayApplicationContext(Logger logger, bool dryRun, IntPtr mutexHandle)
        {
            _logger = logger;
            _mutexHandle = mutexHandle;
            _engine = new ReaperEngine(logger, dryRun);
            _engine.CleanupCompleted += OnCleanupCompleted;

            _activeIcon = CreateTrayIcon(Color.FromArgb(16, 185, 129));
            _pausedIcon = CreateTrayIcon(Color.FromArgb(156, 163, 175));

            _statusItem = new ToolStripMenuItem("KillChrome 2.0 守護中 | 已釋放 0 次");
            _statusItem.Enabled = false;

            ToolStripMenuItem checkNowItem = new ToolStripMenuItem("查看即時 Chrome 狀態");
            checkNowItem.Click += OnCheckStatusClick;

            _pauseItem = new ToolStripMenuItem("暫停自動清理");
            _pauseItem.Click += OnTogglePauseClick;

            _autostartItem = new ToolStripMenuItem("開機自動啟動");
            _autostartItem.Checked = IsAutoStartRegistered();
            _autostartItem.Click += OnToggleAutoStartClick;

            ToolStripMenuItem openLogItem = new ToolStripMenuItem("開啟運行日誌");
            openLogItem.Click += OnOpenLogClick;

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出 KillChrome 2.0");
            exitItem.Click += OnExitClick;

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add(_statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(checkNowItem);
            menu.Items.Add(_pauseItem);
            menu.Items.Add(_autostartItem);
            menu.Items.Add(openLogItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _activeIcon;
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += OnCheckStatusClick;
            UpdateTrayText();

            _winEventDelegate = new Win32.WinEventDelegate(WinEventCallback);
            _winEventHook = Win32.SetWinEventHook(
                Win32.EVENT_OBJECT_CREATE,
                Win32.EVENT_OBJECT_HIDE,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS
            );

            _workerThread = new Thread(WorkerLoop);
            _workerThread.IsBackground = true;
            _workerThread.Name = "KillChromeWorker";
            _workerThread.Start();

            _fallbackTimer = new System.Windows.Forms.Timer();
            _fallbackTimer.Interval = 5000;
            _fallbackTimer.Tick += delegate { SignalWorker("timer"); };
            _fallbackTimer.Start();

            _logger.Info(string.Format(
                "KillChrome_v2.exe started (v2.1 cold-launch guard, dry_run={0}, session={1}, hook={2})",
                dryRun, _engine.SessionId, _winEventHook != IntPtr.Zero));

            SignalWorker("timer");
            _trayIcon.ShowBalloonTip(
                2500,
                "KillChrome 2.0 已啟動",
                "視窗全關後將自動清理殘留 Chrome 並修復正常退出狀態（右鍵管理設定）",
                ToolTipIcon.Info
            );
        }

        private static Icon CreateTrayIcon(Color badgeColor)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(Color.FromArgb(30, 41, 59)))
                {
                    g.FillEllipse(bg, 1, 1, 30, 30);
                }
                using (Pen ring = new Pen(badgeColor, 2.5f))
                {
                    g.DrawEllipse(ring, 2, 2, 28, 28);
                }
                using (Font f = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush fg = new SolidBrush(Color.White))
                {
                    StringFormat sf = new StringFormat();
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("K", f, fg, new RectangleF(1, 1, 30, 30), sf);
                }
                using (SolidBrush dot = new SolidBrush(badgeColor))
                {
                    g.FillEllipse(dot, 22, 22, 8, 8);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    return (Icon)Icon.FromHandle(hIcon).Clone();
                }
                finally
                {
                    Win32.DestroyIcon(hIcon);
                }
            }
        }

        private void WinEventCallback(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            if (idObject != Win32.OBJID_WINDOW || idChild != Win32.CHILDID_SELF || hwnd == IntPtr.Zero)
            {
                return;
            }
            if (eventType == Win32.EVENT_OBJECT_SHOW)
            {
                string cls;
                string title;
                if (NativeQueries.IsCountedVisibleChromeWindow(hwnd, "Chrome_WidgetWin_1", out cls, out title))
                {
                    uint pid = NativeQueries.GetWindowPid(hwnd);
                    _engine.RegisterHwnd(hwnd, pid, true);
                }
                return;
            }
            if (eventType == Win32.EVENT_OBJECT_HIDE)
            {
                if (_engine.IsKnownHwnd(hwnd) ||
                    (NativeQueries.GetWindowClass(hwnd) == "Chrome_WidgetWin_1" &&
                     Win32.GetWindow(hwnd, Win32.GW_OWNER) == IntPtr.Zero))
                {
                    SignalWorker("win_event");
                }
                return;
            }
            if (eventType == Win32.EVENT_OBJECT_DESTROY)
            {
                if (_engine.PopKnownHwnd(hwnd))
                {
                    SignalWorker("win_event");
                }
            }
        }

        private void SignalWorker(string source)
        {
            if (_paused || _stopEvent.IsSet)
            {
                return;
            }
            lock (_triggerLock)
            {
                if (source == "win_event" || _pendingTrigger != "win_event")
                {
                    _pendingTrigger = source;
                }
            }
            _wakeupEvent.Set();
        }

        private void WorkerLoop()
        {
            while (!_stopEvent.IsSet)
            {
                _wakeupEvent.WaitOne();
                if (_stopEvent.IsSet)
                {
                    break;
                }
                if (_paused)
                {
                    continue;
                }

                string src;
                lock (_triggerLock)
                {
                    src = _pendingTrigger;
                    _pendingTrigger = "timer";
                }

                try
                {
                    _engine.EvaluateOnce(src);
                }
                catch (Exception ex)
                {
                    _logger.Error("Unhandled worker exception: " + ex.Message);
                }
            }
        }

        private void OnCleanupCompleted(uint mainPid, int procCount, long freedBytes)
        {
            lock (_stats)
            {
                _stats.Count++;
                _stats.FreedBytes += freedBytes;
            }
            try
            {
                if (_trayIcon.ContextMenuStrip != null && _trayIcon.ContextMenuStrip.IsHandleCreated)
                {
                    _trayIcon.ContextMenuStrip.BeginInvoke((MethodInvoker)delegate
                    {
                        UpdateTrayText();
                        _trayIcon.ShowBalloonTip(
                            2000,
                            "KillChrome 2.0 已釋放記憶體",
                            string.Format("已清理 {0} 個殘留 Chrome 進程（約 {1}）", procCount, ReaperEngine.FormatMemory(freedBytes)),
                            ToolTipIcon.Info
                        );
                    });
                }
            }
            catch
            {
            }
        }

        private void UpdateTrayText()
        {
            int count;
            long freed;
            lock (_stats)
            {
                count = _stats.Count;
                freed = _stats.FreedBytes;
            }
            string memText = ReaperEngine.FormatMemory(freed);
            _statusItem.Text = _paused
                ? string.Format("KillChrome 2.0 已暫停 | 已釋放 {0} 次 ({1})", count, memText)
                : string.Format("KillChrome 2.0 守護中 | 已釋放 {0} 次 ({1})", count, memText);

            string tip = _paused
                ? string.Format("KillChrome 2.0 暫停 | 已釋放 {0} 次 ({1})", count, memText)
                : string.Format("KillChrome 2.0 守護中 | 已釋放 {0} 次 ({1})", count, memText);
            if (tip.Length > 63)
            {
                tip = tip.Substring(0, 63);
            }
            _trayIcon.Text = tip;
        }

        private void OnCheckStatusClick(object sender, EventArgs e)
        {
            List<ProcessSnapshot> procs = NativeQueries.SnapshotProcesses("chrome.exe");
            Dictionary<uint, List<VisibleWindowInfo>> wins = NativeQueries.EnumerateVisibleChromeWindows("Chrome_WidgetWin_1");
            long totalRam = 0;
            int mainCount = 0;
            int visWinCount = 0;
            uint sid = _engine.SessionId.HasValue ? _engine.SessionId.Value : 0;
            for (int i = 0; i < procs.Count; i++)
            {
                totalRam += procs[i].RamBytes;
                if (ReaperEngine.IsMainBrowserProcess(procs[i], sid))
                {
                    mainCount++;
                    List<VisibleWindowInfo> list;
                    if (wins.TryGetValue(procs[i].Pid, out list))
                    {
                        visWinCount += list.Count;
                    }
                }
            }

            string msg = procs.Count == 0
                ? "目前沒有任何 Chrome 進程在運行（0 MB）"
                : string.Format("進程數: {0}（主進程 {1} 個）| 可見視窗: {2} 個 | 記憶體: {3}",
                    procs.Count, mainCount, visWinCount, ReaperEngine.FormatMemory(totalRam));

            _trayIcon.ShowBalloonTip(3000, "KillChrome 2.0 即時狀態", msg, ToolTipIcon.Info);
        }

        private void OnTogglePauseClick(object sender, EventArgs e)
        {
            _paused = !_paused;
            _pauseItem.Text = _paused ? "恢復自動清理" : "暫停自動清理";
            _trayIcon.Icon = _paused ? _pausedIcon : _activeIcon;
            UpdateTrayText();
            _logger.Info(_paused ? "User paused KillChrome 2.0." : "User resumed KillChrome 2.0.");
            if (!_paused)
            {
                SignalWorker("timer");
            }
        }

        private static bool IsAutoStartRegistered()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegSubKey, false))
                {
                    if (key == null)
                    {
                        return false;
                    }
                    object val = key.GetValue(AppValueName);
                    if (val == null)
                    {
                        return false;
                    }
                    return val.ToString().IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                return false;
            }
        }

        private void OnToggleAutoStartClick(object sender, EventArgs e)
        {
            bool enable = !_autostartItem.Checked;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegSubKey, true))
                {
                    if (key == null)
                    {
                        return;
                    }
                    if (enable)
                    {
                        string cmd = string.Format("\"{0}\"", Application.ExecutablePath);
                        key.SetValue(AppValueName, cmd, RegistryValueKind.String);
                        _autostartItem.Checked = true;
                        _trayIcon.ShowBalloonTip(2000, "KillChrome 2.0", "已設定為開機自動啟動。", ToolTipIcon.Info);
                        _logger.Info("Registered HKCU Run autostart: " + cmd);
                    }
                    else
                    {
                        if (key.GetValue(AppValueName) != null)
                        {
                            key.DeleteValue(AppValueName, false);
                        }
                        _autostartItem.Checked = false;
                        _trayIcon.ShowBalloonTip(2000, "KillChrome 2.0", "已取消開機自動啟動。", ToolTipIcon.Info);
                        _logger.Info("Removed HKCU Run autostart.");
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("無法修改開機啟動設定: " + ex.Message, "KillChrome 2.0", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnOpenLogClick(object sender, EventArgs e)
        {
            try
            {
                if (!File.Exists(_logger.LogPath))
                {
                    _logger.Info("Log opened by user.");
                }
                Process.Start("notepad.exe", _logger.LogPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show("無法開啟日誌: " + ex.Message, "KillChrome 2.0", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            _logger.Info("KillChrome_v2.exe exiting on user request.");
            ExitThread();
        }

        protected override void ExitThreadCore()
        {
            _stopEvent.Set();
            _wakeupEvent.Set();
            if (_fallbackTimer != null)
            {
                _fallbackTimer.Stop();
                _fallbackTimer.Dispose();
            }
            if (_winEventHook != IntPtr.Zero)
            {
                Win32.UnhookWinEvent(_winEventHook);
                _winEventHook = IntPtr.Zero;
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            if (_activeIcon != null)
            {
                _activeIcon.Dispose();
            }
            if (_pausedIcon != null)
            {
                _pausedIcon.Dispose();
            }
            if (_mutexHandle != IntPtr.Zero)
            {
                Win32.CloseHandle(_mutexHandle);
            }
            base.ExitThreadCore();
        }
    }
}

