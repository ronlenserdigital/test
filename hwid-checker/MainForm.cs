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

    public MainForm()
    {
        Text = "HWID Checker";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.Sizable;
        BackColor = T.Main;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.Manual;

        bool qc = Qc.Load(state);
        if (!qc) { state.Load(); Auth.Load(); }
        else Auth.Persist = false;

        shell = new Shell(state) { Dock = DockStyle.Fill };
        Controls.Add(shell);

        // proportional zoom: DPI scale, reduced if the 1585×992 design would not fit the screen
        float dpi = DeviceDpi / 96f;
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        fit = Math.Min(1f, Math.Min(wa.Width * 0.96f / (1585 * dpi), wa.Height * 0.94f / (992 * dpi)));
        if (qc && Qc.Zoom > 0) { fit = Qc.Zoom / dpi; }
        shell.Z = dpi * fit;
        MinimumSize = new Size((int)(1060 * shell.Z), (int)(660 * shell.Z));
        var size = new Size((int)Math.Round(1585 * shell.Z), (int)Math.Round(992 * shell.Z));
        Size = size;
        Location = qc ? new Point(0, 0) : new Point(wa.X + (wa.Width - size.Width) / 2, wa.Y + (wa.Height - size.Height) / 2);

        shell.MinimizeRequested = () => WindowState = FormWindowState.Minimized;
        shell.MaximizeRequested = () => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        shell.CloseRequested = Close;
        shell.IsMaximized = () => WindowState == FormWindowState.Maximized;
        shell.RescanRequested = () => _ = Scan();
        shell.SettingsChanged = OnSettingsChanged;
        shell.BaselineRequested = SaveBaseline;
        shell.ClearHistoryRequested = ClearHistory;

        shell.AuthCompleted = () => _ = StartMonitoring();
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
            if (shell.Page == Page.Auth) shell.FocusAuth();
            if (Auth.Current != null) await StartMonitoring();
        };
        DpiChanged += (_, e) => { shell.Z = e.DeviceDpiNew / 96f * fit; shell.Invalidate(); };
        Resize += (_, _) => shell.Invalidate();
    }

    readonly System.Windows.Forms.Timer lockTimer = new() { Interval = 15000 };
    bool started;

    /// <summary>Starts scanning once someone is signed in (first time only; later sign-ins just resume the UI).</summary>
    async Task StartMonitoring()
    {
        if (started) return;
        started = true;
        ApplyTimer();
        if (state.Settings.ScanOnLaunch || state.Baseline == null) await Scan();
        else { state.Current = state.Baseline.Items.Select(b => new HwItem(b.C, b.G, b.N, b.V)).ToList(); state.ComputeDiff(); shell.Invalidate(); }
    }

    void ApplyTimer()
    {
        timer.Interval = Math.Max(1, state.Settings.IntervalSeconds) * 1000;
        timer.Enabled = state.Settings.LiveMonitoring;
    }

    void OnSettingsChanged()
    {
        if (state.Persist) Store.SaveSettings(state.Settings);
        if (state.Persist) Store.SaveHistory(state.Prune());
        if (!Qc.Active) ApplyTimer();
        shell.Invalidate();
    }

    async Task Scan()
    {
        if (scanning || Qc.Active) return;
        scanning = shell.Scanning = true;
        shell.Invalidate();
        try
        {
            var items = await Task.Run(Collector.Collect);
            state.ApplyScan(items, DateTime.Now);
        }
        catch (Exception ex) { shell.Toast("Scan failed: " + ex.Message); }
        finally { scanning = shell.Scanning = false; shell.Invalidate(); }
    }

    void SaveBaseline()
    {
        if (state.Current.Count == 0) { shell.Toast("Nothing scanned yet"); return; }
        var r = MessageBox.Show(this, "Replace the baseline with the current values?\nFuture scans will be compared against these.", "Save baseline",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r != DialogResult.Yes) return;
        state.SaveBaseline(DateTime.Now);
        shell.Toast("Baseline saved");
        shell.Invalidate();
    }

    void ClearHistory()
    {
        if (MessageBox.Show(this, "Delete all change history entries?", "Clear change history", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        state.ClearHistory();
        shell.Toast("History cleared");
        shell.Invalidate();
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
            int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4);           // immersive dark mode
            int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);     // rounded corners (Win 11)
            int border = 0x002b2622; DwmSetWindowAttribute(Handle, 34, ref border, 4); // border colour (COLORREF BGR)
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
        else if (page == "settings") shell.Navigate(Page.Settings);
        else shell.Navigate(Page.Identifiers, page);
#endif
    }
}
