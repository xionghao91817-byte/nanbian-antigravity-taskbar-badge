using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AntigravityTaskbarBadge
{
    [ComImport]
    [Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ITaskbarList3
    {
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(IntPtr hwnd);
        [PreserveSig] int DeleteTab(IntPtr hwnd);
        [PreserveSig] int ActivateTab(IntPtr hwnd);
        [PreserveSig] int SetActiveAlt(IntPtr hwnd);
        [PreserveSig] int MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fFullscreen);
        [PreserveSig] int SetProgressValue(IntPtr hwnd, ulong ullCompleted, ulong ullTotal);
        [PreserveSig] int SetProgressState(IntPtr hwnd, int tbpFlags);
        [PreserveSig] int RegisterTab(IntPtr hwndTab, IntPtr hwndMDI);
        [PreserveSig] int UnregisterTab(IntPtr hwndTab);
        [PreserveSig] int SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
        [PreserveSig] int SetTabActive(IntPtr hwndTab, IntPtr hwndMDI, uint dwReserved);
        [PreserveSig] int ThumbBarAddButtons(IntPtr hwnd, uint cButtons, IntPtr pButton);
        [PreserveSig] int ThumbBarUpdateButtons(IntPtr hwnd, uint cButtons, IntPtr pButton);
        [PreserveSig] int ThumbBarSetImageList(IntPtr hwnd, IntPtr himl);
        [PreserveSig] int SetOverlayIcon(IntPtr hwnd, IntPtr hIcon, [MarshalAs(UnmanagedType.LPWStr)] string pszDescription);
        [PreserveSig] int SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string pszTip);
        [PreserveSig] int SetThumbnailClip(IntPtr hwnd, IntPtr prcClip);
    }

    [ComImport]
    [Guid("56FDF344-FD6D-11D0-958A-006097C9A090")]
    [ClassInterface(ClassInterfaceType.None)]
    internal class TaskbarList
    {
    }

    internal static class Native
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hWinEventHook);
        [DllImport("user32.dll")] public static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll")] public static extern IntPtr GetThreadDesktop(uint dwThreadId);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetUserObjectInformation(IntPtr hObj, int nIndex, byte[] pvInfo, uint nLength, out uint lpnLengthNeeded);

        public const uint GW_OWNER = 4;
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int SM_CXSMICON = 49;
        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

        public static string GetObjectName(IntPtr handle)
        {
            uint needed = 0;
            GetUserObjectInformation(handle, 2, null, 0, out needed);
            if (needed == 0) return "(unknown)";
            byte[] buf = new byte[needed];
            if (!GetUserObjectInformation(handle, 2, buf, needed, out needed)) return "(unknown)";
            return Encoding.Unicode.GetString(buf).TrimEnd('\0');
        }
    }

    internal class BadgeConfig
    {
        public bool Enabled = true;
        public bool Logging = false;
        public Color BadgeColor = Color.FromArgb(255, 229, 57, 53);
        public Color AttentionColor = Color.FromArgb(255, 255, 109, 0);
        public Color TextColor = Color.White;
        public Color BorderColor = Color.White;
        public HashSet<string> IgnoreTerminationReasons = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "USER_CANCELED" };

        private static Color ParseHex(string hex, Color fallback)
        {
            try
            {
                if (!string.IsNullOrEmpty(hex))
                    return ColorTranslator.FromHtml(hex.Trim());
            }
            catch { }
            return fallback;
        }

        public static BadgeConfig Load(string path)
        {
            var cfg = new BadgeConfig();
            try
            {
                if (!File.Exists(path)) return cfg;
                string raw = File.ReadAllText(path, new UTF8Encoding(false));
                var ser = new JavaScriptSerializer();
                var dict = ser.DeserializeObject(raw) as Dictionary<string, object>;
                if (dict == null) return cfg;

                object v;
                if (dict.TryGetValue("enabled", out v) && v is bool) cfg.Enabled = (bool)v;
                if (dict.TryGetValue("logging", out v) && v is bool) cfg.Logging = (bool)v;
                if (dict.TryGetValue("badge_color", out v) && v is string) cfg.BadgeColor = ParseHex((string)v, cfg.BadgeColor);
                if (dict.TryGetValue("attention_color", out v) && v is string) cfg.AttentionColor = ParseHex((string)v, cfg.AttentionColor);
                if (dict.TryGetValue("text_color", out v) && v is string) cfg.TextColor = ParseHex((string)v, cfg.TextColor);
                if (dict.TryGetValue("border_color", out v) && v is string) cfg.BorderColor = ParseHex((string)v, cfg.BorderColor);

                if (dict.TryGetValue("ignore_termination_reasons", out v) && v is object[])
                {
                    cfg.IgnoreTerminationReasons.Clear();
                    foreach (var item in (object[])v)
                    {
                        var s = item as string;
                        if (!string.IsNullOrEmpty(s)) cfg.IgnoreTerminationReasons.Add(s.Trim());
                    }
                }
            }
            catch { }
            return cfg;
        }
    }

    internal sealed class BadgeDaemonContext : ApplicationContext
    {
        private const string PipeName = "AntigravityTaskbarBadge_v1";

        private readonly string _dataDir;
        private readonly string _configPath;
        private readonly string _logPath;
        private readonly object _logLock = new object();
        private readonly Control _invoker;
        private readonly System.Windows.Forms.Timer _watchTimer;
        private readonly Native.WinEventDelegate _winEventDelegate;

        private BadgeConfig _config;
        private DateTime _configLastWrite = DateTime.MinValue;
        private ITaskbarList3 _taskbar;
        private IntPtr _winEventHook = IntPtr.Zero;
        private IntPtr _currentIcon = IntPtr.Zero;
        private string _currentBadgeText = string.Empty;
        private readonly HashSet<IntPtr> _badgedWindows = new HashSet<IntPtr>();

        private int _completedCount = 0;
        private bool _attentionActive = false;
        private int _zeroProcessTicks = 0;
        private volatile bool _stopping = false;
        private Thread _pipeThread;

        private static string ResolveDataDir()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            if (File.Exists(Path.Combine(exeDir, "config.json"))) return exeDir;
            var parent = Directory.GetParent(exeDir);
            if (parent != null && (File.Exists(Path.Combine(parent.FullName, "config.json")) || File.Exists(Path.Combine(parent.FullName, "plugin.json"))))
                return parent.FullName;
            return exeDir;
        }

        public BadgeDaemonContext(string initialEvent, string initialReason, string initialFullyIdle)
        {
            _dataDir = ResolveDataDir();
            _configPath = Path.Combine(_dataDir, "config.json");
            _logPath = Path.Combine(_dataDir, "daemon.log");
            ReloadConfigIfNeeded(true);

            _invoker = new Control();
            var unusedHandle = _invoker.Handle;

            string winSta = Native.GetObjectName(Native.GetProcessWindowStation());
            string desktop = Native.GetObjectName(Native.GetThreadDesktop(Native.GetCurrentThreadId()));
            Log(string.Format("Daemon starting (PID={0}, WinSta={1}, Desktop={2})", Process.GetCurrentProcess().Id, winSta, desktop));

            try
            {
                _taskbar = (ITaskbarList3)new TaskbarList();
                int hr = _taskbar.HrInit();
                Log(string.Format("ITaskbarList3.HrInit() => HRESULT=0x{0:X8}", hr));
                if (hr != 0)
                {
                    Log("ERROR: Taskbar COM unavailable in current desktop (" + desktop + "). Exiting cleanly.");
                    _stopping = true;
                    _invoker.BeginInvoke(new Action(ExitThread));
                    return;
                }
            }
            catch (Exception ex)
            {
                Log("EXCEPTION initializing ITaskbarList3: " + ex.Message);
                _stopping = true;
                _invoker.BeginInvoke(new Action(ExitThread));
                return;
            }

            _winEventDelegate = OnWinEvent;
            _winEventHook = Native.SetWinEventHook(
                Native.EVENT_SYSTEM_FOREGROUND,
                Native.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
            Log(string.Format("SetWinEventHook(FOREGROUND) => 0x{0:X}", _winEventHook.ToInt64()));

            _watchTimer = new System.Windows.Forms.Timer { Interval = 3000 };
            _watchTimer.Tick += OnWatchTimerTick;
            _watchTimer.Start();

            _pipeThread = new Thread(PipeServerLoop) { IsBackground = true, Name = "BadgePipeServer" };
            _pipeThread.Start();

            if (!string.IsNullOrEmpty(initialEvent))
            {
                var initDict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                initDict["cmd"] = initialEvent;
                if (!string.IsNullOrEmpty(initialReason)) initDict["terminationReason"] = initialReason;
                if (!string.IsNullOrEmpty(initialFullyIdle)) initDict["fullyIdle"] = initialFullyIdle;
                _invoker.BeginInvoke(new Action(() => HandleCommandOnUiThread(initDict)));
            }
        }

        private void Log(string msg)
        {
            if (_config != null && !_config.Logging) return;
            try
            {
                lock (_logLock)
                {
                    if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 524288)
                    {
                        string oldLog = Path.Combine(_dataDir, "daemon.log.old");
                        if (File.Exists(oldLog)) File.Delete(oldLog);
                        File.Move(_logPath, oldLog);
                    }
                    string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss.fff}] {1}{2}", DateTime.Now, msg, Environment.NewLine);
                    File.AppendAllText(_logPath, line, new UTF8Encoding(false));
                }
            }
            catch { }
        }

        private void ReloadConfigIfNeeded(bool force)
        {
            try
            {
                DateTime wt = File.Exists(_configPath) ? File.GetLastWriteTimeUtc(_configPath) : DateTime.MinValue;
                if (force || wt != _configLastWrite)
                {
                    _config = BadgeConfig.Load(_configPath);
                    _configLastWrite = wt;
                }
            }
            catch { }
        }

        private static HashSet<uint> GetAntigravityPids()
        {
            var pids = new HashSet<uint>();
            try
            {
                foreach (var p in Process.GetProcessesByName("Antigravity"))
                {
                    pids.Add((uint)p.Id);
                    p.Dispose();
                }
            }
            catch { }
            return pids;
        }

        private static bool IsAntigravityForeground(HashSet<uint> pids, out string fgDebug)
        {
            fgDebug = "fg=0x0";
            if (pids.Count == 0) return false;
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint fgPid;
            Native.GetWindowThreadProcessId(fg, out fgPid);
            bool iconic = Native.IsIconic(fg);
            bool vis = Native.IsWindowVisible(fg);
            string procName = "?";
            try { using (var p = Process.GetProcessById((int)fgPid)) { procName = p.ProcessName; } } catch { }
            fgDebug = string.Format("fg=0x{0:X} pid={1} proc={2} vis={3} iconic={4}",
                fg.ToInt64(), fgPid, procName, vis, iconic);
            if (!vis || iconic) return false;
            return pids.Contains(fgPid);
        }

        private static List<IntPtr> GetAntigravityTaskbarWindows(HashSet<uint> pids)
        {
            var list = new List<IntPtr>();
            if (pids.Count == 0) return list;

            Native.EnumWindows((hWnd, lParam) =>
            {
                uint pid;
                Native.GetWindowThreadProcessId(hWnd, out pid);
                if (!pids.Contains(pid)) return true;
                if (!Native.IsWindowVisible(hWnd)) return true;
                if (Native.GetWindow(hWnd, Native.GW_OWNER) != IntPtr.Zero) return true;
                int exStyle = Native.GetWindowLong(hWnd, Native.GWL_EXSTYLE);
                if ((exStyle & Native.WS_EX_TOOLWINDOW) != 0) return true;

                var sbTitle = new StringBuilder(256);
                if (Native.GetWindowText(hWnd, sbTitle, sbTitle.Capacity) <= 0) return true;

                list.Add(hWnd);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (_stopping || eventType != Native.EVENT_SYSTEM_FOREGROUND || hwnd == IntPtr.Zero) return;
            if (_completedCount == 0 && !_attentionActive) return;

            uint fgPid;
            Native.GetWindowThreadProcessId(hwnd, out fgPid);
            if (Native.IsIconic(hwnd) || !Native.IsWindowVisible(hwnd)) return;
            var pids = GetAntigravityPids();
            if (pids.Contains(fgPid))
            {
                Log(string.Format("Antigravity gained foreground (HWND=0x{0:X}, PID={1}). Clearing badge.", hwnd.ToInt64(), fgPid));
                ClearBadgeOnUiThread(pids);
            }
        }

        private void OnWatchTimerTick(object sender, EventArgs e)
        {
            if (_stopping) return;
            ReloadConfigIfNeeded(false);

            var pids = GetAntigravityPids();
            if (pids.Count == 0)
            {
                _zeroProcessTicks++;
                if (_zeroProcessTicks >= 2)
                {
                    Log("All Antigravity processes exited. Shutting down daemon cleanly.");
                    ShutdownOnUiThread();
                }
                return;
            }
            _zeroProcessTicks = 0;

            if (!_config.Enabled)
            {
                if (_completedCount > 0 || _attentionActive || _badgedWindows.Count > 0)
                {
                    ClearBadgeOnUiThread(pids);
                }
                return;
            }

            if (_completedCount > 0 || _attentionActive)
            {
                string fgDbg;
                if (IsAntigravityForeground(pids, out fgDbg))
                {
                    Log("Watchdog detected Antigravity in foreground (" + fgDbg + "). Clearing badge.");
                    ClearBadgeOnUiThread(pids);
                    return;
                }

                var currentWins = GetAntigravityTaskbarWindows(pids);
                bool changed = false;
                foreach (var h in currentWins)
                {
                    if (!_badgedWindows.Contains(h)) { changed = true; break; }
                }
                if (changed && _currentIcon != IntPtr.Zero)
                {
                    ApplyIconToWindows(currentWins, _currentIcon, _currentBadgeText);
                }
            }
        }

        private IntPtr CreateBadgeIcon(string text, Color bgColor)
        {
            int smCx = Native.GetSystemMetrics(Native.SM_CXSMICON);
            int size = Math.Max(32, smCx * 2);

            using (var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                float pad = Math.Max(1f, size * 0.04f);
                float diam = size - pad * 2f;
                var rect = new RectangleF(pad, pad, diam, diam);

                using (var bgBrush = new SolidBrush(bgColor))
                {
                    g.FillEllipse(bgBrush, rect);
                }

                float borderWidth = Math.Max(1.2f, size * 0.06f);
                using (var borderPen = new Pen(Color.FromArgb(235, _config.BorderColor), borderWidth))
                {
                    float inset = borderWidth / 2f;
                    g.DrawEllipse(borderPen, rect.X + inset, rect.Y + inset, rect.Width - borderWidth, rect.Height - borderWidth);
                }

                float fontSize = text.Length > 1 ? size * 0.45f : size * 0.58f;
                using (var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var textBrush = new SolidBrush(_config.TextColor))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    var textRect = new RectangleF(0, size * 0.03f, size, size);
                    g.DrawString(text, font, textBrush, textRect, sf);
                }

                return bmp.GetHicon();
            }
        }

        private void ApplyIconToWindows(List<IntPtr> windows, IntPtr hIcon, string desc)
        {
            if (_taskbar == null) return;
            foreach (var h in windows)
            {
                int hr = _taskbar.SetOverlayIcon(h, hIcon, desc);
                if (hIcon != IntPtr.Zero) _badgedWindows.Add(h);
                if (hr != 0)
                {
                    Log(string.Format("SetOverlayIcon(HWND=0x{0:X}, '{1}') failed: 0x{2:X8}", h.ToInt64(), desc, hr));
                }
            }
        }

        private void RenderBadgeOnUiThread(HashSet<uint> pids)
        {
            if (!_attentionActive && _completedCount <= 0)
            {
                ClearBadgeOnUiThread(pids);
                return;
            }

            string text = _attentionActive ? "!" : (_completedCount > 9 ? "9+" : _completedCount.ToString());
            Color bg = _attentionActive ? _config.AttentionColor : _config.BadgeColor;

            IntPtr newIcon = CreateBadgeIcon(text, bg);
            var windows = GetAntigravityTaskbarWindows(pids);
            _badgedWindows.Clear();
            ApplyIconToWindows(windows, newIcon, text);

            if (_currentIcon != IntPtr.Zero)
            {
                Native.DestroyIcon(_currentIcon);
            }
            _currentIcon = newIcon;
            _currentBadgeText = text;
            Log(string.Format("Badge updated => '{0}' on {1} window(s)", text, windows.Count));
        }

        private void ClearBadgeOnUiThread(HashSet<uint> pids)
        {
            _completedCount = 0;
            _attentionActive = false;
            _currentBadgeText = string.Empty;

            var toClear = new HashSet<IntPtr>(_badgedWindows);
            foreach (var h in GetAntigravityTaskbarWindows(pids)) toClear.Add(h);

            if (_taskbar != null)
            {
                foreach (var h in toClear)
                {
                    try { _taskbar.SetOverlayIcon(h, IntPtr.Zero, string.Empty); } catch { }
                }
            }
            _badgedWindows.Clear();

            if (_currentIcon != IntPtr.Zero)
            {
                Native.DestroyIcon(_currentIcon);
                _currentIcon = IntPtr.Zero;
            }
        }

        private void HandleCommandOnUiThread(Dictionary<string, object> msg)
        {
            if (_stopping || msg == null) return;
            ReloadConfigIfNeeded(false);

            object cmdObj;
            if (!msg.TryGetValue("cmd", out cmdObj) || !(cmdObj is string)) return;
            string cmd = ((string)cmdObj).Trim().ToLowerInvariant();

            if (cmd == "ping")
            {
                Log("Received PING.");
                return;
            }

            if (cmd == "quit")
            {
                Log("Received QUIT command.");
                ShutdownOnUiThread();
                return;
            }

            var pids = GetAntigravityPids();
            if (cmd == "clear")
            {
                Log("Received CLEAR command.");
                ClearBadgeOnUiThread(pids);
                return;
            }

            if (!_config.Enabled)
            {
                Log("Ignored '" + cmd + "' (disabled in config.json).");
                return;
            }

            if (cmd == "stop")
            {
                object reasonObj;
                string reason = (msg.TryGetValue("terminationReason", out reasonObj) && reasonObj is string) ? (string)reasonObj : string.Empty;
                object idleObj;
                string fullyIdle = (msg.TryGetValue("fullyIdle", out idleObj) && idleObj is string) ? (string)idleObj : "missing";
                if (!string.IsNullOrEmpty(reason) && _config.IgnoreTerminationReasons.Contains(reason))
                {
                    Log("Ignored STOP due to terminationReason=" + reason);
                    return;
                }
                if (fullyIdle.Equals("false", StringComparison.OrdinalIgnoreCase))
                {
                    Log("Ignored STOP because fullyIdle=false (background task still running).");
                    return;
                }

                string fgDbg;
                if (IsAntigravityForeground(pids, out fgDbg))
                {
                    Log(string.Format("Received STOP while Antigravity is foreground (reason={0}, fullyIdle={1}, {2}). Skipping badge.", reason, fullyIdle, fgDbg));
                    if (_completedCount > 0 || _attentionActive) ClearBadgeOnUiThread(pids);
                    return;
                }

                _completedCount++;
                Log(string.Format("Received STOP in background (reason={0}, fullyIdle={1}, {2}). completed_count={3}", reason, fullyIdle, fgDbg, _completedCount));
                RenderBadgeOnUiThread(pids);
            }
            else if (cmd == "pretooluse" || cmd == "attention")
            {
                object toolObj;
                string toolName = (msg.TryGetValue("toolName", out toolObj) && toolObj is string) ? (string)toolObj : string.Empty;
                string fgDbg;
                if (IsAntigravityForeground(pids, out fgDbg))
                {
                    Log(string.Format("Received {0} (tool={1}) while Antigravity is foreground ({2}). Skipping '!'.", cmd, toolName, fgDbg));
                    return;
                }

                _attentionActive = true;
                Log(string.Format("Received {0} in background (tool={1}, {2}). Setting attention '!' badge.", cmd, toolName, fgDbg));
                RenderBadgeOnUiThread(pids);
            }
            else if (cmd == "posttooluse")
            {
                object toolObj;
                string toolName = (msg.TryGetValue("toolName", out toolObj) && toolObj is string) ? (string)toolObj : string.Empty;
                if (_attentionActive)
                {
                    _attentionActive = false;
                    Log(string.Format("Received posttooluse (tool={0}). Clearing attention '!' state.", toolName));
                    RenderBadgeOnUiThread(pids);
                }
            }
        }

        private void PipeServerLoop()
        {
            var ser = new JavaScriptSerializer();
            while (!_stopping)
            {
                NamedPipeServerStream server = null;
                try
                {
                    server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    IAsyncResult ar = server.BeginWaitForConnection(null, null);
                    while (!_stopping && !ar.AsyncWaitHandle.WaitOne(250)) { }
                    if (_stopping) break;
                    server.EndWaitForConnection(ar);

                    string line = null;
                    using (var reader = new StreamReader(server, new UTF8Encoding(false), false, 1024, true))
                    {
                        line = reader.ReadLine();
                    }

                    if (!string.IsNullOrEmpty(line))
                    {
                        var dict = ser.DeserializeObject(line) as Dictionary<string, object>;
                        if (dict != null && !_stopping && _invoker.IsHandleCreated)
                        {
                            _invoker.BeginInvoke(new Action(() => HandleCommandOnUiThread(dict)));
                        }
                    }

                    try
                    {
                        using (var writer = new StreamWriter(server, new UTF8Encoding(false), 256, true))
                        {
                            writer.WriteLine("OK");
                            writer.Flush();
                        }
                    }
                    catch { }
                }
                catch (Exception ex)
                {
                    if (!_stopping)
                    {
                        Log("PipeServerLoop warning: " + ex.Message);
                        Thread.Sleep(50);
                    }
                }
                finally
                {
                    if (server != null)
                    {
                        try { server.Dispose(); } catch { }
                    }
                }
            }
        }

        private void ShutdownOnUiThread()
        {
            if (_stopping) return;
            _stopping = true;
            try
            {
                if (_watchTimer != null) _watchTimer.Stop();
                if (_winEventHook != IntPtr.Zero)
                {
                    Native.UnhookWinEvent(_winEventHook);
                    _winEventHook = IntPtr.Zero;
                }
                ClearBadgeOnUiThread(GetAntigravityPids());
                if (_taskbar != null)
                {
                    Marshal.ReleaseComObject(_taskbar);
                    _taskbar = null;
                }
                _invoker.Dispose();
            }
            catch { }
            ExitThread();
        }
    }

    internal static class Program
    {
        private const string MutexName = "Local\\AntigravityTaskbarBadgeDaemon_v1";

        [STAThread]
        private static int Main(string[] args)
        {
            Native.SetProcessDPIAware();

            string initialEvent = null;
            string initialReason = null;
            string initialFullyIdle = null;
            foreach (var a in args)
            {
                if (a.StartsWith("--initial-event=", StringComparison.OrdinalIgnoreCase))
                    initialEvent = a.Substring("--initial-event=".Length);
                else if (a.StartsWith("--termination-reason=", StringComparison.OrdinalIgnoreCase))
                    initialReason = a.Substring("--termination-reason=".Length);
                else if (a.StartsWith("--fully-idle=", StringComparison.OrdinalIgnoreCase))
                    initialFullyIdle = a.Substring("--fully-idle=".Length);
            }

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew) return 0;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new BadgeDaemonContext(initialEvent, initialReason, initialFullyIdle));
                return 0;
            }
        }
    }
}
