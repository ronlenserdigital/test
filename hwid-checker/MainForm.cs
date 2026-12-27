using System.Runtime.InteropServices;
using System.Text.Json;

namespace HwidChecker;

/// <summary>Borderless host window (custom title bar, native snap/resize) and the scan controller.</summary>
public class MainForm : Form
{
    readonly AppState state = new();
    readonly Shell shell;
    readonly System.Windows.Forms.Timer timer = new();
    readonly float fit = 1f;
    bool scanning;

    float dpiScale = 1f;
    readonly bool startMinimized = Environment.GetCommandLineArgs().Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
    NotifyIcon tray;
    string appliedTheme;
    bool appliedStartup;

    public MainForm()
    {
        Text = AppInfo.Name;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.Sizable;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.Manual;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        bool qc = Qc.Load(state);
        if (!qc) { state.Load(); Auth.Load(); }
        else Auth.Persist = false;
        ApplyTheme(force: true);
        BackColor = T.Main;

        shell = new Shell(state) { Dock = DockStyle.Fill };
        Controls.Add(shell);

        // proportional zoom: DPI scale, reduced if the 1585×992 design would not fit the screen
        dpiScale = DeviceDpi / 96f;
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        fit = Math.Min(1f, Math.Min(wa.Width * 0.96f / (1585 * dpiScale), wa.Height * 0.94f / (992 * dpiScale)));
        if (qc && Qc.Zoom > 0) { fit = Qc.Zoom / dpiScale; }
        shell.Z = ZoomFor(dpiScale);
        MinimumSize = new Size((int)(1060 * shell.Z), (int)(900 * shell.Z));
        var size = new Size((int)Math.Round(1585 * shell.Z), (int)Math.Round(992 * shell.Z));
        Size = size;
        Location = qc ? new Point(0, 0) : new Point(wa.X + (wa.Width - size.Width) / 2, wa.Y + (wa.Height - size.Height) / 2);
        if (!qc) RestoreWindow();

        shell.MinimizeRequested = () => WindowState = FormWindowState.Minimized;
        shell.MaximizeRequested = () => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        shell.CloseRequested = Close;
        shell.IsMaximized = () => WindowState == FormWindowState.Maximized;
        shell.RescanRequested = () => _ = Scan();
        shell.SettingsChanged = OnSettingsChanged;
        shell.BaselineRequested = SaveBaseline;
        shell.ClearHistoryRequested = ClearHistory;
        shell.ClipboardCopied = ScheduleClipboardClear;

        shell.AuthCompleted = () => _ = StartMonitoring();
        shell.UpdateCheckRequested = () => _ = Updater.CheckAsync(state.Settings.AutoUpdate);
        shell.UpdateDownloadRequested = () => _ = Updater.DownloadAsync();
        shell.UpdateRestartRequested = RestartToUpdate;
        Updater.Changed += () => { try { if (IsHandleCreated) BeginInvoke(OnUpdateChanged); } catch { } };
        updateTimer.Tick += (_, _) => { if (state.Settings.AutoUpdate) _ = Updater.CheckAsync(true); };
        shell.SignedOut = () => { };

        if (qc) { Qc.Apply(shell); }
        else if (!Auth.TryRestoreSession())
            shell.ShowAuth(Auth.Users.Count == 0 ? AuthMode.Signup : AuthMode.Login);

        timer.Tick += async (_, _) => await Scan();
        // auto-lock: back to the sign-in screen after the chosen idle time (monitoring keeps running)
        lockTimer.Tick += (_, _) =>
        {
            var m = state.Settings.AutoLockMinutes;
            if (Qc.Active || m <= 0 || Auth.Current == null || shell.Page == Page.Auth) return;
            if (DateTime.Now - shell.LastActivity > TimeSpan.FromMinutes(m)) shell.Lock();
        };
        lockTimer.Start();
        Shown += async (_, _) =>
        {
            ApplyDarkFrame();
            ActiveControl = shell;
            if (qc) return;
            UpdateTray();
            SingleInstance.OnShow(() => { try { BeginInvoke(RestoreFromTray); } catch { } });
            appliedStartup = Startup.IsEnabled();
            if (appliedStartup) _ = Task.Run(() => Startup.Set(true)); // keeps the startup copy current
            if (state.Settings.LaunchWithWindows != appliedStartup) { state.Settings.LaunchWithWindows = appliedStartup; Store.SaveSettings(state.Settings); }
            if (startMinimized) { if (state.Settings.MinimizeToTray) HideToTray(); else WindowState = FormWindowState.Minimized; }
            if (shell.Page == Page.Auth) shell.FocusAuth();
            if (Auth.Current != null) await StartMonitoring();
        };
        DpiChanged += (_, e) => { dpiScale = e.DeviceDpiNew / 96f; shell.Z = ZoomFor(dpiScale); shell.Invalidate(); };
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized && state.Settings.MinimizeToTray && !Qc.Active) HideToTray();
            shell.Invalidate();
        };
        FormClosing += (_, _) => { SaveWindow(); if (tray != null) tray.Visible = false; };
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (state.Settings.Theme == "system") try { if (IsHandleCreated) BeginInvoke(() => { ApplyTheme(); shell.ApplyTheme(); ApplyDarkFrame(); }); } catch { }
        };
    }

    float ZoomFor(float dpi) => state.Settings.Scale > 0 ? dpi * fit * state.Settings.Scale / 100f : dpi * fit;

    readonly System.Windows.Forms.Timer lockTimer = new() { Interval = 15000 };
    bool started;

    readonly System.Windows.Forms.Timer updateTimer = new() { Interval = 6 * 60 * 60 * 1000 };
    UpdateState lastUpdateState;

    void OnUpdateChanged()
    {
        if (Updater.State == UpdateState.Ready && lastUpdateState != UpdateState.Ready && !Visible && tray != null && state.Settings.Notifications)
            tray.ShowBalloonTip(5000, $"{AppInfo.Name} {Updater.LatestVersion} is ready", "It installs the next time HWID Checker starts.", ToolTipIcon.Info);
        lastUpdateState = Updater.State;
        shell.Invalidate();
    }

    void RestartToUpdate()
    {
        SaveWindow();
        if (Updater.ApplyAndRestart(state.Settings.MinimizeToTray && !Visible ? "--minimized" : ""))
        {
            if (tray != null) tray.Visible = false;
            Environment.Exit(0);
        }
        else shell.Confirm("Update not installed", Updater.Error ?? "The update couldn't be installed.", "OK", null);
    }

    /// <summary>Starts scanning once someone is signed in (first time only; later sign-ins just resume the UI).</summary>
    async Task StartMonitoring()
    {
        if (started) return;
        started = true;
        // one-time patch notes after an update; first install just records the version
        var seen = state.Settings.LastSeenVersion;
        if (seen != AppInfo.Version)
        {
            state.Settings.LastSeenVersion = AppInfo.Version;
            Store.SaveSettings(state.Settings);
            if (seen != null) shell.ShowWhatsNew();
        }
        if (!Updater.Enabled) Updater.State = UpdateState.Disabled;
        else if (state.Settings.AutoUpdate)
        {
            updateTimer.Start();
            _ = Task.Delay(8000).ContinueWith(_ => BeginInvoke(() => _ = Updater.CheckAsync(true)));
        }
        ApplyTimer();
        if (state.Settings.ScanOnLaunch || state.Baseline == null) await Scan();
        else { state.Current = state.Baseline.Items.Select(b => new HwItem(b.C, b.G, b.N, b.V)).ToList(); state.ComputeDiff(); shell.Invalidate(); }
    }

    void ApplyTimer()
    {
        timer.Interval = Math.Max(1, state.Settings.IntervalSeconds) * 1000;
        timer.Enabled = state.Settings.LiveMonitoring && started;
    }

    // ------------------------------------------------------------------ settings side effects
    void OnSettingsChanged()
    {
        if (state.Persist) Store.SaveSettings(state.Settings);
        if (state.Persist) Store.SaveHistory(state.Prune());
        if (Qc.Active) { ApplyTheme(); shell.ApplyTheme(); shell.Invalidate(); return; }
        ApplyTimer();
        updateTimer.Enabled = state.Settings.AutoUpdate && Updater.Enabled && started;
        ApplyTheme();
        shell.ApplyTheme();
        ApplyDarkFrame();
        var z = ZoomFor(dpiScale);
        if (Math.Abs(z - shell.Z) > 0.001f) { shell.Z = z; MinimumSize = new Size((int)(1060 * z), (int)(900 * z)); }
        UpdateTray();
        if (state.Settings.LaunchWithWindows != appliedStartup)
        {
            var want = state.Settings.LaunchWithWindows;
            Task.Run(() => Startup.Set(want)).ContinueWith(t => BeginInvoke(() =>
            {
                appliedStartup = Startup.IsEnabled();
                if (appliedStartup != want) { state.Settings.LaunchWithWindows = appliedStartup; Store.SaveSettings(state.Settings); shell.Toast("Couldn't change the startup task"); }
                shell.Invalidate();
            }));
        }
        shell.Invalidate();
    }

    void ApplyTheme(bool force = false)
    {
        var t = state.Settings.Theme == "system" ? (SystemUsesLight() ? "light" : "dark") : state.Settings.Theme;
        if (!force && t == appliedTheme) return;
        appliedTheme = t;
        T.P = t == "light" ? Palette.Light : Palette.Dark;
        BackColor = T.Main;
    }

    static bool SystemUsesLight()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ tray + notifications
    void UpdateTray()
    {
        bool need = state.Settings.MinimizeToTray || state.Settings.Notifications;
        if (need && tray == null)
        {
            tray = new NotifyIcon { Icon = Icon, Text = AppInfo.Name };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open HWID Checker", null, (_, _) => RestoreFromTray());
            menu.Items.Add("Rescan now", null, (_, _) => _ = Scan());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (_, _) => { tray.Visible = false; Close(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (_, _) => RestoreFromTray();
            tray.BalloonTipClicked += (_, _) => { RestoreFromTray(); shell.Navigate(Page.ChangeLog); };
        }
        if (tray != null) tray.Visible = need;
    }

    void HideToTray()
    {
        UpdateTray();
        if (tray == null) return;
        Hide(); // also leaves the taskbar; changing ShowInTaskbar would rebuild the window
    }

    void RestoreFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    void Notify(List<HistoryEvent> ev)
    {
        var changes = ev.Where(e => e.IsChange && e.Type != EventTypes.Restored).ToList();
        if (!state.Settings.Notifications || changes.Count == 0 || tray == null) return;
        var first = changes[0];
        var title = changes.Count == 1 ? $"Hardware identifier {first.Type.ToLowerInvariant()}" : $"{changes.Count} hardware identifiers changed";
        var body = changes.Count == 1 ? $"{first.Component} · {first.Group} · {first.Name}" : string.Join(", ", changes.Select(c => c.Component).Distinct()) + ". Open HWID Checker for details.";
        tray.ShowBalloonTip(5000, title, body, ToolTipIcon.Warning);
    }

    // ------------------------------------------------------------------ clipboard auto-clear
    void ScheduleClipboardClear(string copied)
    {
        int secs = state.Settings.ClipboardClearSeconds;
        if (secs <= 0 || string.IsNullOrEmpty(copied)) return;
        var t = new System.Windows.Forms.Timer { Interval = secs * 1000 };
        t.Tick += (_, _) =>
        {
            t.Stop(); t.Dispose();
            try { if (Clipboard.ContainsText() && Clipboard.GetText() == copied) Clipboard.Clear(); } catch { }
        };
        t.Start();
    }

    // ------------------------------------------------------------------ window placement
    void RestoreWindow()
    {
        var s = state.Settings;
        if (!s.RememberWindow || s.WindowW <= 0 || s.WindowH <= 0) return;
        var r = new Rectangle(s.WindowX, s.WindowY, s.WindowW, s.WindowH);
        if (!Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(r) && Rectangle.Intersect(sc.WorkingArea, r).Width > 200)) return;
        Bounds = r;
        if (s.WindowMaximized) WindowState = FormWindowState.Maximized;
    }

    void SaveWindow()
    {
        if (Qc.Active || !state.Settings.RememberWindow) return;
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        var s = state.Settings;
        s.WindowX = b.X; s.WindowY = b.Y; s.WindowW = b.Width; s.WindowH = b.Height; s.WindowMaximized = WindowState == FormWindowState.Maximized;
        Store.SaveSettings(s);
    }

    // ------------------------------------------------------------------ scanning
    async Task Scan()
    {
        if (scanning || Qc.Active) return;
        scanning = true;
        shell.SetScanning(true);
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var items = await Task.Run(Collector.Collect);
            state.LastScanMs = sw.ElapsedMilliseconds;
            state.ScanErrors = Collector.LastErrors;
            var ev = state.ApplyScan(items, DateTime.Now);
            Notify(ev);
        }
        catch (Exception ex) { shell.Toast("Scan failed: " + ex.GetType().Name); }
        finally { scanning = false; shell.SetScanning(false); }
    }

    void SaveBaseline()
    {
        if (state.Current.Count == 0) { shell.Toast("Nothing scanned yet"); return; }
        var changed = state.ChangeCount;
        shell.Confirm("Replace the baseline?",
            (state.Baseline == null ? "" : $"The baseline saved {state.Baseline.Saved:MMM d, h:mm tt} will be replaced. ") +
            (changed > 0 ? $"The {changed} current difference{(changed == 1 ? "" : "s")} will be accepted as the new normal. " : "") +
            "Future scans compare against these values. The previous baseline is kept as a backup file.",
            "Save baseline", () =>
            {
                state.SaveBaseline(DateTime.Now);
                shell.Toast("Baseline saved");
            }, false, Ic.Doc);
    }

    void ClearHistory()
    {
        shell.Confirm("Clear change history?", $"All {state.History.Count} history entries on this PC will be deleted. This can't be undone. Your baseline is not affected.",
            "Clear history", () => { state.ClearHistory(); shell.Toast("History cleared"); }, true, Ic.Trash);
    }

    // ------------------------------------------------------------------ borderless window plumbing
    const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84, WM_NCACTIVATE = 0x86;
    const int HTCLIENT = 1, HTCAPTION = 2, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct NCCALCSIZE_PARAMS { public RECT r0, r1, r2; public IntPtr pos; }
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int idx, uint dpi);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int idx);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    int FrameThickness()
    {
        try { return GetSystemMetricsForDpi(32, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi); }
        catch { return GetSystemMetrics(32) + GetSystemMetrics(92); }
    }

    void ApplyDarkFrame()
    {
        try
        {
            int on = T.P.IsDark ? 1 : 0; DwmSetWindowAttribute(Handle, 20, ref on, 4); // immersive dark mode
            int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);     // rounded corners (Win 11)
            var bc = T.P.SidebarBorder; int border = bc.R | bc.G << 8 | bc.B << 16; DwmSetWindowAttribute(Handle, 34, ref border, 4); // border colour (COLORREF BGR)
        }
        catch { }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            // Remove the native caption/border; keep WS_THICKFRAME behaviour (snap, resize, animations).
            if (WindowState == FormWindowState.Maximized)
            {
                var p = Marshal.PtrToStructure<NCCALCSIZE_PARAMS>(m.LParam);
                int f = FrameThickness();
                p.r0.L += f; p.r0.T += f; p.r0.R -= f; p.r0.B -= f;
                Marshal.StructureToPtr(p, m.LParam, false);
            }
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WM_NCACTIVATE) { m.Result = (IntPtr)1; return; }
        if (m.Msg == WM_NCHITTEST)
        {
            var sp = new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF));
            var cp = PointToClient(sp);
            int e = WindowState == FormWindowState.Maximized ? 0 : (int)(6 * shell.Z);
            bool l = cp.X < e, r = cp.X >= ClientSize.Width - e, t = cp.Y < e, b = cp.Y >= ClientSize.Height - e;
            m.Result = (IntPtr)(t && l ? HTTOPLEFT : t && r ? HTTOPRIGHT : b && l ? HTBOTTOMLEFT : b && r ? HTBOTTOMRIGHT
                : l ? HTLEFT : r ? HTRIGHT : t ? HTTOP : b ? HTBOTTOM : shell.InCaption(cp) ? HTCAPTION : HTCLIENT);
            return;
        }
        base.WndProc(ref m);
    }
}

/// <summary>
/// Design-review preview (DEBUG builds only): loads a snapshot JSON instead of reading hardware so screens can be
/// screenshotted and compared against the reference artwork. Compiled out of Release builds entirely.
/// </summary>
static class Qc
{
#pragma warning disable CS0649 // assigned only in DEBUG preview builds
    public static bool Active;
    public static float Zoom;
#pragma warning restore CS0649
#if DEBUG
    class Snapshot
    {
        public List<BaselineItem> Items { get; set; }
        public Baseline Baseline { get; set; }
        public List<HistoryEvent> History { get; set; }
        public AppSettings Settings { get; set; }
        public DateTime LastScan { get; set; }
        public string Page { get; set; }
        public string Component { get; set; }
        public float Zoom { get; set; } = 1;
    }
    static Snapshot snap;
#endif

    public static bool Load(AppState s)
    {
#if DEBUG
        var path = Environment.GetEnvironmentVariable("HWID_QC_DATA");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
        snap = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(path));
        Active = true; Zoom = snap.Zoom;
        s.Persist = false;
        s.Settings = snap.Settings ?? new AppSettings();
        s.History = snap.History ?? new();
        s.Baseline = snap.Baseline;
        s.Current = snap.Items.Select(i => new HwItem(i.C, i.G, i.N, i.V)).ToList();
        s.LastScan = snap.LastScan;
        s.Fingerprint = AppState.ComputeFingerprint(s.Current);
        s.ComputeDiff();
        return true;
#else
        return false;
#endif
    }

    public static void Apply(Shell shell)
    {
#if DEBUG
        var page = Environment.GetEnvironmentVariable("HWID_QC_PAGE") ?? snap.Page ?? "All";
        Auth.Current = new UserAccount { Username = "preview" };
        if (page.StartsWith("auth-")) { shell.ShowAuth(Enum.Parse<AuthMode>(page[5..], true)); return; }
        if (page == "log") shell.Navigate(Page.ChangeLog);
        else if (page == "help") shell.Navigate(Page.Help);
        else if (page == "settings") shell.Navigate(Page.Settings);
        else shell.Navigate(Page.Identifiers, page);
#endif
    }
}

/// <summary>Launch at sign-in via Task Scheduler (a Run key can't start an app that requires elevation).</summary>
static class Startup
{
    const string TaskName = "HWID Checker";
    static string SafeCopy => Path.Combine(Store.SafeDir, "HWIDChecker.exe");

    static int Schtasks(string args)
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(WinTool.Path("schtasks.exe"), args)
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            p.WaitForExit(10000);
            return p.ExitCode;
        }
        catch { return -1; }
    }

    public static bool IsEnabled() => Schtasks($"/Query /TN \"{TaskName}\"") == 0;

    public static void Set(bool on)
    {
        if (on)
        {
            // the task starts with administrator rights and no prompt, so it must not point at a file other programs can replace
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            if (!exe.Equals(SafeCopy, StringComparison.OrdinalIgnoreCase))
                try
                {
                    var have = File.Exists(SafeCopy) ? System.Diagnostics.FileVersionInfo.GetVersionInfo(SafeCopy).FileVersion : null;
                    if (have == null || Updater.Compare(System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion, have) > 0)
                    {
                        Directory.CreateDirectory(Store.SafeDir);
                        File.Copy(exe, SafeCopy, true);
                    }
                    exe = SafeCopy;
                }
                catch { return; }
            Schtasks($"/Create /F /TN \"{TaskName}\" /SC ONLOGON /RL HIGHEST /TR \"\\\"{exe}\\\" --minimized\"");
        }
        else
        {
            if (!SafeCopy.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) try { File.Delete(SafeCopy); } catch { }
            Schtasks($"/Delete /F /TN \"{TaskName}\"");
        }
    }
}
