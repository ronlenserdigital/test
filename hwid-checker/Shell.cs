namespace HwidChecker;

public enum Page { Identifiers, ChangeLog, Security, Cleaner, Settings, Help, Auth }

/// <summary>
/// One double-buffered, custom-rendered surface for the whole window. Everything is laid out in reference
/// pixels (1585×992 design) and drawn through a zoom transform Z, so the UI scales proportionally with DPI.
/// Interactive regions are registered as hit-rects during paint.
/// </summary>
public partial class Shell : Control
{
    public const float TitleH = 47, SideW = 287, StatusH = 66;

    public readonly AppState S;
    public float Z = 1f;
    public Page Page = Page.Identifiers;
    public string Component = "All";          // "All" or a Collector.Components entry
    public bool Scanning;

    // host callbacks
    public Action RescanRequested, SettingsChanged, BaselineRequested, MinimizeRequested, MaximizeRequested, CloseRequested, ClearHistoryRequested;
    public Func<bool> IsMaximized = () => false;

    // ---- hit testing ----
    class Hit
    {
        public RectangleF R; public string Id; public Action Click; public Action<PointF> Drag; public bool Hand = true;
        public bool Focusable; public Action<PointF> Context; public string Tooltip; public Cursor Cursor; public Action DoubleClick; public float Radius = 7;
    }
    readonly List<Hit> hits = new();
    string hoverId, pressId;
    PointF mouse = new(-1, -1);
    Action<PointF> dragging;
    DateTime lastClick; string lastClickId;

    // ---- popups / context menus ----
    class Popup { public RectangleF Anchor; public string[] Items; public int Selected = -1; public Action<int> Pick; public float Width; public bool AlignRight, Above; public string Id; public int Key = -1; public bool[] Danger; }
    Popup popup;

    // ---- modal dialogs ----
    public class ModalButton { public string Text; public Action Act; public bool Primary, Danger; }
    class Modal { public string Title, Body; public Ic Icon; public Color IconColor; public ModalButton[] Buttons; public Func<Graphics, float, float, float, float> Content; public float Width = 560; public int Focus; }
    Modal modal;

    // ---- toast / copied bubble ----
    string toast; DateTime toastUntil;
    PointF? copiedAt; DateTime copiedUntil;

    // ---- animation (hover fades, spinner) ----
    readonly Dictionary<string, float> hoverAmt = new();
    readonly System.Windows.Forms.Timer anim = new() { Interval = 15 };
    DateTime lastAnim = DateTime.Now;
    float spin;
    const float HoverMs = 135f;

    // ---- keyboard focus ----
    string focusId; bool focusVisible;

    // ---- text inputs ----
    internal readonly TextBox idSearch, logSearch, helpSearch, cleanerSearch;

    public Shell(AppState state)
    {
        S = state;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque | ControlStyles.Selectable, true);
        idSearch = MakeInput();
        logSearch = MakeInput();
        helpSearch = MakeInput();
        cleanerSearch = MakeInput();
        anim.Tick += (_, _) => AnimTick();
    }

    bool Reduced => S.Settings.ReducedMotion;

    /// <summary>Advances hover fades and the scan spinner; the timer only runs while something is moving.</summary>
    void AnimTick()
    {
        var now = DateTime.Now;
        float dt = (float)(now - lastAnim).TotalMilliseconds;
        lastAnim = now;
        bool moving = false;
        foreach (var k in hoverAmt.Keys.ToList())
        {
            float target = k == hoverId ? 1 : 0;
            float v = hoverAmt[k];
            if (v == target) { if (target == 0) hoverAmt.Remove(k); continue; }
            v = target > v ? Math.Min(1, v + dt / HoverMs) : Math.Max(0, v - dt / HoverMs);
            hoverAmt[k] = v; moving = true;
        }
        if (Scanning && !Reduced) { spin = (spin + dt * 0.36f) % 360; moving = true; }
        if (toast != null && now > toastUntil) toast = null;
        if (copiedAt != null && now > copiedUntil) copiedAt = null;
        if (toast != null || copiedAt != null) moving = true;
        Invalidate();
        if (!moving) anim.Stop();
    }

    void Kick() { if (!anim.Enabled) { lastAnim = DateTime.Now; anim.Start(); } }

    public void SetScanning(bool on) { Scanning = on; if (on) Kick(); Invalidate(); }

    /// <summary>0..1 hover amount for an element (eased over ~135 ms; instant with reduced motion).</summary>
    float H(string id)
    {
        bool hot = hoverId == id && (popup == null || id.StartsWith("popup:")) && (modal == null || id.StartsWith("modal:"));
        if (Reduced) return hot ? 1 : 0;
        if (hoverAmt.TryGetValue(id, out var v)) return v;
        return 0;
    }
    bool Hover(string id) => H(id) > 0.5f;

    TextBox MakeInput()
    {
        var t = new TextBox { BorderStyle = BorderStyle.None, BackColor = T.InputBg, ForeColor = T.Text, Visible = false, TabStop = true };
        t.TextChanged += (_, _) => { scroll[Page] = 0; Invalidate(); };
        t.LostFocus += (_, _) => { if (t.Text.Length == 0) { t.Visible = false; Invalidate(); } };
        t.GotFocus += (_, _) => Invalidate();
        t.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { t.Text = ""; Focus(); e.SuppressKeyPress = true; }
            if (e.KeyCode == Keys.Down && t == idSearch) { Focus(); MoveSelection(1); e.SuppressKeyPress = true; }
        };
        Controls.Add(t);
        return t;
    }

    /// <summary>Re-applies palette colours to the native text boxes after a theme change.</summary>
    public void ApplyTheme()
    {
        foreach (var t in Controls.OfType<TextBox>()) { t.BackColor = T.InputBg; t.ForeColor = T.Text; }
        Invalidate();
    }

    void ShowInput(TextBox t)
    {
        t.Visible = true;
        PositionInputs();
        t.Focus();
        t.SelectionStart = t.Text.Length;
    }

    RectangleF idSearchRect, logSearchRect, helpSearchRect, cleanerSearchRect;

    void PositionInputs()
    {
        void Place(TextBox t, RectangleF r, bool active)
        {
            if (!active || modal != null) { if (t.Visible) t.Visible = false; return; }
            var f = new Font(T.UiFamily, 18.75f * Z, FontStyle.Regular, GraphicsUnit.Pixel);
            if (t.Font.Size != f.Size) t.Font = f; else f.Dispose();
            var h = t.PreferredHeight;
            var b = new Rectangle((int)(r.X * Z), (int)((r.Y + r.Height / 2) * Z - h / 2f), (int)(r.Width * Z), h);
            if (t.Bounds != b) t.Bounds = b;
            if (t.Text.Length > 0 && !t.Visible) t.Visible = true;
        }
        Place(idSearch, idSearchRect, Page == Page.Identifiers);
        Place(logSearch, logSearchRect, Page == Page.ChangeLog);
        Place(helpSearch, helpSearchRect, Page == Page.Help);
        Place(cleanerSearch, cleanerSearchRect, Page == Page.Cleaner && cleanTarget == null);
        PositionAuthInputs();
    }

    // ---- per page scroll ----
    readonly Dictionary<Page, float> scroll = new() { [Page.Identifiers] = 0, [Page.ChangeLog] = 0, [Page.Settings] = 0, [Page.Help] = 0, [Page.Auth] = 0, [Page.Security] = 0, [Page.Cleaner] = 0 };
    readonly Dictionary<Page, (float top, float bottom, float content)> scrollArea = new();

    float LW => Width / Z;
    float LH => Height / Z;
    float X0 => 313;
    float X1 => LW - 19;

    public bool RequireAuth = true;

    public void Navigate(Page p, string component = null)
    {
        if (RequireAuth && Auth.Current == null && p != Page.Auth) return;
        Page = p;
        if (component != null && component != Component) { Component = component; scroll[Page.Identifiers] = 0; selectedKey = null; }
        popup = null;
        Focus();
        Invalidate();
    }

    public void Toast(string msg) { toast = msg; toastUntil = DateTime.Now.AddSeconds(1.8); Kick(); Invalidate(); }

    /// <summary>Copies text; shows a brief "Copied!" bubble at the source (or a toast), and schedules clipboard clearing if enabled.</summary>
    public void CopyText(string s, string what = null, PointF? at = null, bool sensitive = true)
    {
        try
        {
            Clipboard.SetText(string.IsNullOrEmpty(s) ? " " : s);
            if (at != null) { copiedAt = at; copiedUntil = DateTime.Now.AddSeconds(1.2); Kick(); }
            else Toast(what ?? "Copied!");
            if (sensitive) ClipboardCopied?.Invoke(s);
        }
        catch { Toast("Clipboard unavailable"); }
    }
    public Action<string> ClipboardCopied;

    /// <summary>Value as displayed on screen: sensitive identifiers are masked when "Mask identifiers on screen" is on.</summary>
    internal string Show(string v, string name = null) => S.Settings.MaskOnScreen && (name == null || D.Sensitive(name)) ? D.Mask(v) : v;

    // =====================================================================
    // Modal dialogs
    // =====================================================================
    public void Confirm(string title, string body, string okText, Action ok, bool danger = false, Ic icon = Ic.Info)
    {
        modal = new Modal
        {
            Title = title, Body = body, Icon = icon, IconColor = danger ? T.P.Danger : T.P.Cyan,
            Buttons = ok == null ? new[] { new ModalButton { Text = okText, Primary = true } }
                : new[] { new ModalButton { Text = "Cancel" }, new ModalButton { Text = okText, Act = ok, Primary = !danger, Danger = danger } },
        };
        modal.Focus = modal.Buttons.Length - 1;
        popup = null; focusVisible = false;
        Invalidate();
    }

    void ShowModal(string title, Ic icon, Func<Graphics, float, float, float, float> content, float width, params ModalButton[] buttons)
    {
        modal = new Modal { Title = title, Icon = icon, IconColor = T.P.Cyan, Content = content, Width = width, Buttons = buttons, Focus = buttons.Length - 1 };
        popup = null; focusVisible = false;
        Invalidate();
    }

    void CloseModal() { modal = null; Invalidate(); }

    void PaintModal(Graphics g)
    {
        if (modal == null) return;
        D.Fill(g, new RectangleF(0, TitleH, LW, LH - TitleH), T.P.Overlay);
        AddHit(new RectangleF(0, 0, LW, LH), "modal:backdrop", () => { }, false);
        float w = Math.Min(modal.Width, LW - 80), pad = 28;
        var bodyF = T.F(17.5f);
        var lines = modal.Body == null ? new List<string>() : D.Wrap(modal.Body, bodyF, w - pad * 2 - 44);
        // measure custom content
        float contentH = 0;
        if (modal.Content != null)
        {
            var st = g.Save(); g.SetClip(new RectangleF(0, 0, 0, 0));
            int hc = hits.Count;
            contentH = modal.Content(g, 0, 0, w - pad * 2);
            hits.RemoveRange(hc, hits.Count - hc); // measuring pass only
            g.Restore(st);
        }
        float h = pad + 34 + (lines.Count > 0 ? 12 + lines.Count * 26 : 0) + (contentH > 0 ? 16 + contentH : 0) + 26 + 42 + pad;
        h = Math.Min(h, LH - TitleH - 40);
        var r = new RectangleF((LW - w) / 2, TitleH + (LH - TitleH - h) / 2, w, h);
        using (var sp = D.Round(new RectangleF(r.X - 2, r.Y + 6, r.Width + 4, r.Height + 6), 14))
        using (var sb = new SolidBrush(T.P.Shadow)) g.FillPath(sb, sp);
        D.Box(g, r, T.MenuBg, T.MenuBorder, 12);
        AddHit(r, "modal:frame", () => { }, false);
        float x = r.X + pad, y = r.Y + pad;
        if (modal.Icon != Ic.None)
        {
            Icons.Draw(g, modal.Icon, x + 12, y + 16, 24, modal.IconColor, 1.9f);
            D.Text(g, modal.Title, T.F(21f, FontStyle.Bold), T.Text, x + 40, y + 16, w - pad * 2 - 40);
        }
        else D.Text(g, modal.Title, T.F(21f, FontStyle.Bold), T.Text, x, y + 16, w - pad * 2);
        y += 34;
        if (lines.Count > 0)
        {
            y += 12;
            foreach (var l in lines) { D.Text(g, l, bodyF, T.Text2, x + (modal.Icon != Ic.None ? 40 : 0), y + 12); y += 26; }
        }
        if (modal.Content != null)
        {
            y += 16;
            var st = g.Save();
            g.SetClip(new RectangleF(r.X, y, r.Width, r.Bottom - pad - 42 - 26 - y));
            modal.Content(g, x, y, w - pad * 2);
            g.Restore(st);
        }
        // buttons, right aligned
        float bx = r.Right - pad, by = r.Bottom - pad - 42;
        for (int i = modal.Buttons.Length - 1; i >= 0; i--)
        {
            var b = modal.Buttons[i];
            var bf = T.F(17.5f, b.Primary || b.Danger ? FontStyle.Bold : FontStyle.Regular);
            float bw = Math.Max(104, D.W(b.Text, bf) + 40);
            var br = new RectangleF(bx - bw, by, bw, 42);
            var id = "modal:b" + i;
            float hv = H(id);
            if (b.Primary) D.Fill(g, br, D.Mix(T.Primary, T.PrimaryHover, hv), 7);
            else if (b.Danger) D.Fill(g, br, D.Mix(T.P.Danger, ControlPaint.Dark(T.P.Danger, 0.1f), hv), 7);
            else D.Box(g, br, D.Mix(T.BtnBg, T.BtnBgHover, hv), T.BtnBorder, 7);
            D.Text(g, b.Text, bf, b.Primary || b.Danger ? Color.White : T.Text, br.X + bw / 2, br.Y + 21, bw, StringAlignment.Center);
            if (focusVisible && modal.Focus == i) D.Ring(g, br, T.P.Cyan, 7);
            var bb = b;
            AddHit(br, id, () => { CloseModal(); bb.Act?.Invoke(); });
            bx -= bw + 12;
        }
    }

    // =====================================================================
    // Painting
    // =====================================================================
    protected override void OnPaint(PaintEventArgs e) => Render(e.Graphics);

    public void Render(Graphics g)
    {
        hits.Clear();
        rowRects.Clear();
        D.Setup(g);
        g.ScaleTransform(Z, Z);

        D.Fill(g, new RectangleF(0, 0, LW, LH), T.Main);

        switch (Page)
        {
            case Page.Identifiers: PaintIdentifiers(g); break;
            case Page.ChangeLog: PaintLog(g); break;
            case Page.Settings: PaintSettings(g); break;
            case Page.Help: PaintHelp(g); break;
            case Page.Cleaner: PaintCleaner(g); break;
            case Page.Security: PaintSecurity(g); break;
            case Page.Auth: PaintAuth(g); break;
        }
        if (Page != Page.Auth)
        {
            PaintStatusBar(g);
            PaintSidebar(g);
        }
        PaintTitleBar(g);
        PaintFocusRing(g);
        PaintPopup(g);
        PaintModal(g);
        PaintTip(g);
        PaintCopied(g);
        PaintToast(g);
        PositionInputs();
    }

    Hit AddHit(RectangleF r, string id, Action click, bool hand = true, Action<PointF> drag = null)
    {
        var h = new Hit { R = r, Id = id, Click = click, Hand = hand, Drag = drag, Focusable = click != null && hand };
        hits.Add(h);
        return h;
    }

    bool HoverRect(RectangleF r) => popup == null && modal == null && r.Contains(mouse);

    void PaintFocusRing(Graphics g)
    {
        if (!focusVisible || focusId == null || modal != null) return;
        var h = hits.LastOrDefault(x => x.Id == focusId);
        if (h != null) D.Ring(g, h.R, T.P.Cyan, h.Radius);
    }

    // ---------------------------------------------------------------- title bar
    void PaintTitleBar(Graphics g)
    {
        D.Fill(g, new RectangleF(0, 0, LW, TitleH), T.TitleBar);
        D.HLine(g, 0, LW, TitleH - 1, T.TitleLine);
        Icons.Logo(g, 35, 23, 27, 2.1f);
        D.Text(g, AppInfo.Name, T.F(19.75f, FontStyle.Bold), T.Text, 65, 23);

        var btns = new (Ic ic, string id, Action a)[]
        {
            (Ic.WinMin, "win:min", () => MinimizeRequested?.Invoke()),
            (IsMaximized() ? Ic.WinRestore : Ic.WinMax, "win:max", () => MaximizeRequested?.Invoke()),
            (Ic.WinClose, "win:close", () => CloseRequested?.Invoke()),
        };
        PaintUpdatePill(g);
        float bw = 62, x = LW - bw * 3;
        foreach (var b in btns)
        {
            var r = new RectangleF(x, 0, bw, TitleH - 1);
            float hv = H(b.id);
            if (hv > 0) D.Fill(g, r, D.Alpha(b.id == "win:close" ? T.CloseHover : T.P.WinBtnHover, (int)(255 * hv)));
            Icons.Draw(g, b.ic, x + bw / 2 - 1, 23, 22, b.id == "win:close" && hv > 0.5f ? Color.White : T.Text, 1.4f);
            var h = AddHit(r, b.id, b.a, false); h.Focusable = false;
            x += bw;
        }
    }

    public bool InCaption(Point clientPx)
    {
        float x = clientPx.X / Z, y = clientPx.Y / Z;
        return y < TitleH && x < LW - 186;
    }

    // ---------------------------------------------------------------- sidebar
    static readonly (string comp, string label, Ic icon)[] NavComponents =
    {
        ("All", "All hardware", Ic.Layers), ("BIOS", "BIOS", Ic.Rom), ("Motherboard", "Motherboard", Ic.Board), ("CPU", "CPU", Ic.Cpu),
        ("GPU", "GPU", Ic.Gpu), ("Storage", "Storage", Ic.Database), ("Network", "Network", Ic.Wifi), ("Displays", "Displays", Ic.Monitor), ("System", "System", Ic.Tower)
    };

    void PaintSidebar(Graphics g)
    {
        D.Fill(g, new RectangleF(0, TitleH, SideW, LH - TitleH), T.Sidebar);
        D.VLine(g, SideW, TitleH, LH, T.SidebarBorder);

        // primary = filled blue selection; secondary = subtle navy + 3px indicator
        void Item(float cy, string id, string label, Ic icon, bool selected, bool primary, Action click, string count = null, Color? countColor = null)
        {
            var r = new RectangleF(12, cy - 23, 264, 46);
            float hv = H(id);
            if (selected && primary)
            {
                D.Fill(g, r, T.Selected, 7);
                D.Box(g, r, Color.Transparent, T.P.SelectedBorder, 7);
            }
            else if (selected)
            {
                D.Fill(g, r, T.P.NavSelected, 7);
                D.Fill(g, new RectangleF(12, cy - 17, 3, 34), T.Primary, 1.5f);
            }
            else if (hv > 0) D.Fill(g, r, D.Alpha(T.NavHover, (int)(255 * hv)), 7);
            Icons.Draw(g, icon, primary ? 43 : 44, cy, 24, T.Icon, 1.7f);
            D.Text(g, label, T.F(19f), T.Text, primary ? 76 : 79, cy, 160);
            if (count != null) D.Text(g, count, T.F(19f), countColor ?? T.Muted, 261, cy, 80, StringAlignment.Far);
            AddHit(r, id, click);
        }

        Item(97, "nav:ident", "Identifiers", Ic.Identifiers, Page == Page.Identifiers, true, () => Navigate(Page.Identifiers));
        Item(147, "nav:log", "Change log", Ic.History, Page == Page.ChangeLog, true, () => Navigate(Page.ChangeLog));
        Item(197, "nav:sec", "Security", Ic.Shield, Page == Page.Security, true, () => { Navigate(Page.Security); LoadSecurity(); });
        Item(247, "nav:clean", "Cleaner", Ic.Trash, Page == Page.Cleaner, true, () => { Navigate(Page.Cleaner); LoadPrograms(); });
        D.HLine(g, 20, 268, 286, T.Divider);
        DrawSpaced(g, "COMPONENTS", T.F(15.5f), T.Muted, 29, 318, 0.9f);

        float y = 366;
        foreach (var n in NavComponents)
        {
            string count = null; Color? cc = null;
            if (n.comp == "All") count = S.Rows.Count(r => r.Status != RowStatus.Missing).ToString();
            else
            {
                var ch = S.Rows.Where(r => r.IsChange && r.Item.Component == n.comp).ToList();
                if (ch.Count > 0) { count = ch.Count.ToString(); cc = ch.All(c => c.Status == RowStatus.New) ? T.P.New : ch.Any(c => c.Status == RowStatus.Missing) && ch.All(c => c.Status == RowStatus.Missing) ? T.P.Removed : T.P.Changed; }
            }
            var comp = n.comp;
            Item(y, "nav:c:" + comp, n.label, n.icon, Page == Page.Identifiers && Component == comp, false, () => Navigate(Page.Identifiers, comp), count, cc);
            y += 46.5f;
        }

        D.HLine(g, 20, 268, LH - 140, T.Divider);
        Item(LH - 105, "nav:help", "Help & support", Ic.Help, Page == Page.Help, false, () => Navigate(Page.Help));
        Item(LH - 41, "nav:settings", "Settings", Ic.Gear, Page == Page.Settings, false, () => Navigate(Page.Settings));
    }

    static void DrawSpaced(Graphics g, string s, Font f, Color c, float x, float cy, float spacing)
    {
        foreach (var ch in s)
        {
            var str = ch.ToString();
            D.Text(g, str, f, c, x, cy);
            x += D.W(str, f) + spacing;
        }
    }

    // ---------------------------------------------------------------- status bar
    void PaintStatusBar(Graphics g)
    {
        float top = LH - StatusH, cy = LH - 35;
        D.Fill(g, new RectangleF(SideW, top, LW - SideW, StatusH), T.StatusBar);
        D.HLine(g, SideW, LW, top, T.StatusLine);

        var live = S.Settings.LiveMonitoring;
        using (var b = new SolidBrush(Scanning ? T.P.Cyan : live ? T.Green : T.Faint)) g.FillEllipse(b, 313.5f, cy - 5.5f, 11, 11);
        D.Text(g, Scanning ? "Scanning…" : live ? "Live monitoring" : "Monitoring paused", T.F(17.75f), T.Text, 339, cy, 145);

        var dd = new RectangleF(492, cy - 18, 130, 36);
        DrawDropdown(g, dd, AppSettings.IntervalShort(S.Settings.IntervalSeconds), "dd:interval-bar", 17.5f, T.DropBg);
        AddHit(dd, "dd:interval-bar", () => OpenPopup("dd:interval-bar", dd, AppSettings.Intervals.Select(AppSettings.IntervalShort).ToArray(),
            Array.IndexOf(AppSettings.Intervals, S.Settings.IntervalSeconds), i => { S.Settings.IntervalSeconds = AppSettings.Intervals[i]; SettingsChanged?.Invoke(); }, 160, false, true)).Radius = 6;

        var tg = new RectangleF(643, cy - 14, 51, 28);
        D.Toggle(g, tg, live, H("tg:live-bar"));
        var th = AddHit(tg, "tg:live-bar", () => { S.Settings.LiveMonitoring = !S.Settings.LiveMonitoring; SettingsChanged?.Invoke(); });
        th.Radius = 14; th.Tooltip = live ? "Pause live monitoring" : "Resume live monitoring";

        // fingerprint, right aligned (copy icon centre at W-36)
        var fpFont = T.Mono(19.5f);
        float copyCx = LW - 36;
        var fp = Show(S.Fingerprint);
        float fpW = D.W(fp, fpFont);
        float fpX = copyCx - 26 - fpW;
        D.Text(g, fp, fpFont, T.Text, fpX, cy);
        D.Text(g, "Fingerprint", T.F(18f), T.Muted, fpX - 20, cy, 200, StringAlignment.Far);
        var cr = new RectangleF(copyCx - 15, cy - 15, 30, 30);
        float hv = H("copy:fp");
        if (hv > 0) D.Fill(g, cr, D.Alpha(T.BtnBgHover, (int)(255 * hv)), 5);
        Icons.Draw(g, Ic.Copy, copyCx, cy, 22, T.Icon, 1.6f);
        var ch = AddHit(cr, "copy:fp", () => CopyText(S.Fingerprint, null, new PointF(copyCx, cy - 20)));
        ch.Tooltip = "Copy fingerprint"; ch.Radius = 5;
    }

    // ---------------------------------------------------------------- shared widgets
    internal void DrawDropdown(Graphics g, RectangleF r, string text, string id, float fontPx, Color bg)
    {
        var open = popup?.Id == id;
        float hv = Math.Max(H(id), open ? 1 : 0);
        D.Box(g, r, D.Mix(bg, T.BtnBgHover, hv), open ? T.InputBorderFocus : D.Mix(T.DropBorder, T.P.InputBorderHover, hv), 6);
        D.Text(g, text, T.F(fontPx), T.Text, r.X + 15, r.Y + r.Height / 2, r.Width - 48);
        Icons.Draw(g, Ic.ChevronDown, r.Right - 22, r.Y + r.Height / 2, 18, T.Icon, 1.6f, open && !Reduced ? 180 : 0);
    }

    /// <summary>Outlined (or primary) button. Icon centre and text start are offsets from the left edge, as measured in the reference.</summary>
    internal void Button(Graphics g, RectangleF r, string id, Ic icon, string text, Action click, bool primary = false, float iconDx = 37, float textDx = 65, bool chevron = false, float fontPx = 19.5f, float iconRotate = 0, string tooltip = null)
    {
        float hv = Math.Max(H(id), popup?.Id == id ? 1 : 0);
        if (primary) D.Fill(g, r, D.Mix(T.Primary, T.PrimaryHover, hv), 7);
        else D.Box(g, r, D.Mix(T.BtnBg, T.BtnBgHover, hv), T.BtnBorder, 7);
        float cy = r.Y + r.Height / 2;
        if (icon != Ic.None) Icons.Draw(g, icon, r.X + iconDx, cy, 25, primary ? Color.White : T.Icon, 1.8f, iconRotate);
        D.Text(g, text, T.F(fontPx), primary ? Color.White : T.Text, r.X + textDx, cy, r.Width - textDx - (chevron ? 36 : 8));
        if (chevron) Icons.Draw(g, Ic.ChevronDown, r.Right - 23, cy, 18, T.Icon, 1.6f);
        AddHit(r, id, click).Tooltip = tooltip;
    }

    /// <summary>Square icon-only button with a tooltip.</summary>
    internal void IconButton(Graphics g, RectangleF r, string id, Ic icon, string tooltip, Action click)
    {
        float hv = H(id);
        D.Box(g, r, D.Mix(T.BtnBg, T.BtnBgHover, hv), T.BtnBorder, 7);
        Icons.Draw(g, icon, r.X + r.Width / 2, r.Y + r.Height / 2, 22, T.Icon, 1.8f);
        AddHit(r, id, click).Tooltip = tooltip;
    }

    internal void OpenPopup(string id, RectangleF anchor, string[] items, int selected, Action<int> pick, float width = 0, bool alignRight = false, bool above = false, bool[] danger = null)
    {
        if (popup?.Id == id) { popup = null; Invalidate(); return; }
        popup = new Popup { Id = id, Anchor = anchor, Items = items, Selected = selected, Pick = pick, Width = width <= 0 ? anchor.Width : width, AlignRight = alignRight, Above = above, Danger = danger, Key = focusVisible ? Math.Max(0, selected) : -1 };
        Invalidate();
    }

    /// <summary>Right-click menu at the pointer.</summary>
    internal void ContextMenu(PointF at, params (string text, Action act)[] items)
    {
        var acts = items.Where(i => i.text != null).ToArray();
        popup = new Popup
        {
            Id = "ctx", Anchor = new RectangleF(at.X, at.Y - 6, 1, 1), Items = acts.Select(a => a.text).ToArray(), Width = 270,
            Pick = i => acts[i].act?.Invoke(), Danger = acts.Select(a => a.text.StartsWith("Delete") || a.text.StartsWith("Clear")).ToArray()
        };
        if (at.X + 270 > LW - 8) popup.AlignRight = true;
        Invalidate();
    }

    void PaintPopup(Graphics g)
    {
        if (popup == null) return;
        float ih = 38, pad = 6;
        float h = popup.Items.Length * ih + pad * 2;
        float x = popup.AlignRight ? popup.Anchor.Right - popup.Width : popup.Anchor.X;
        float y = popup.Above ? popup.Anchor.Y - h - 6 : popup.Anchor.Bottom + 6;
        if (!popup.Above && y + h > LH - 4) y = popup.Anchor.Y - h - 6;
        x = Math.Clamp(x, 4, LW - popup.Width - 4);
        var r = new RectangleF(x, y, popup.Width, h);
        using (var sp = D.Round(new RectangleF(r.X - 2, r.Y + 2, r.Width + 4, r.Height + 6), 9))
        using (var sb = new SolidBrush(T.P.Shadow)) g.FillPath(sb, sp);
        D.Box(g, r, T.MenuBg, T.MenuBorder, 8);
        AddHit(r, "popup:frame", () => { }, false).Focusable = false;
        for (int i = 0; i < popup.Items.Length; i++)
        {
            var ir = new RectangleF(r.X + 5, r.Y + pad + i * ih, r.Width - 10, ih);
            var id = "popup:" + i;
            float hv = Math.Max(H(id), popup.Key == i ? 1 : 0);
            if (hv > 0) D.Fill(g, ir, D.Alpha(T.Selected, (int)(255 * hv)), 6);
            bool danger = popup.Danger != null && i < popup.Danger.Length && popup.Danger[i];
            D.Text(g, popup.Items[i], T.F(17.5f), danger ? T.P.Danger : T.Text, ir.X + 12, ir.Y + ih / 2, ir.Width - 44);
            if (i == popup.Selected) Icons.Draw(g, Ic.Check, ir.Right - 18, ir.Y + ih / 2, 18, T.P.Cyan, 2f);
            int idx = i; var p = popup;
            AddHit(ir, id, () => { popup = null; p.Pick?.Invoke(idx); Invalidate(); }).Focusable = false;
        }
    }

    internal (string text, float x, float y, bool mono)? tip;
    DateTime hoverSince = DateTime.Now;
    void PaintTip(Graphics g)
    {
        // hover tooltips for icon buttons (after a short delay)
        if (tip == null && popup == null && modal == null && hoverId != null && (DateTime.Now - hoverSince).TotalMilliseconds > 450)
        {
            var h = hits.LastOrDefault(x => x.Id == hoverId);
            if (h?.Tooltip != null) tip = (h.Tooltip, h.R.X + h.R.Width / 2, h.R.Bottom + 8, false);
        }
        if (tip == null) return;
        var (text, x, y, mono) = tip.Value;
        tip = null;
        var f = mono ? T.Mono(17f) : T.F(16f);
        float w = Math.Min(D.W(text, f) + 24, LW - 24), hgt = 34;
        if (!mono) x -= w / 2 - 12;
        if (x - 12 + w > LW - 8) x = LW - 8 - w + 12;
        if (x - 12 < 8) x = 20;
        if (y + hgt > LH - 4) y -= hgt + 52;
        var r = new RectangleF(x - 12, y, w, hgt);
        using (var sp = D.Round(new RectangleF(r.X - 1, r.Y + 2, r.Width + 2, r.Height + 3), 7))
        using (var sb = new SolidBrush(T.P.Shadow)) g.FillPath(sb, sp);
        D.Box(g, r, T.MenuBg, T.MenuBorder, 6);
        D.Text(g, text, f, T.Text, r.X + 12, r.Y + hgt / 2, w - 24);
    }

    void PaintCopied(Graphics g)
    {
        if (copiedAt == null) return;
        var f = T.F(15.5f, FontStyle.Bold);
        float w = D.W("Copied!", f) + 22, h = 28;
        var p = copiedAt.Value;
        var r = new RectangleF(p.X - w / 2, p.Y - h, w, h);
        D.Fill(g, r, T.P.Success, 6);
        D.Text(g, "Copied!", f, T.P.IsDark ? Color.FromArgb(0x06, 0x2a, 0x1c) : Color.White, p.X, r.Y + h / 2, w, StringAlignment.Center);
    }

    void PaintToast(Graphics g)
    {
        if (toast == null) return;
        var f = T.F(17.5f);
        float w = D.W(toast, f) + 56, h = 44;
        var r = new RectangleF(SideW + (LW - SideW - w) / 2, LH - StatusH - h - 18, w, h);
        if (Page == Page.Auth) r.X = (LW - w) / 2;
        D.Box(g, r, T.MenuBg, T.MenuBorder, 8);
        Icons.Draw(g, Ic.Check, r.X + 22, r.Y + h / 2, 18, T.Green, 2f);
        D.Text(g, toast, f, T.Text, r.X + 38, r.Y + h / 2);
    }

    // =====================================================================
    // Input
    // =====================================================================
    Hit HitAt(PointF p)
    {
        for (int i = hits.Count - 1; i >= 0; i--)
            if (hits[i].R.Contains(p)) return hits[i];
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = new PointF(e.X / Z, e.Y / Z);
        LastActivity = DateTime.Now;
        if (dragging != null) { dragging(mouse); return; }
        var h = HitAt(mouse);
        var id = h?.Id;
        if (popup != null && (id == null || !id.StartsWith("popup:"))) id = null;
        if (modal != null && (id == null || !id.StartsWith("modal:b"))) id = id != null && id.StartsWith("modal:") ? null : id;
        Cursor = h?.Cursor ?? (h != null && h.Hand && id != null ? Cursors.Hand : Cursors.Default);
        if (id != hoverId)
        {
            hoverId = id;
            hoverSince = DateTime.Now;
            if (id != null && !hoverAmt.ContainsKey(id)) hoverAmt[id] = 0;
            Kick();
            if (h?.Tooltip != null) BeginInvokeDelayed(500);
            Invalidate();
        }
        else
        {
            // repaint only when the pointer moves onto a different table row (or a value that may need a tooltip)
            var row = rowRects.FirstOrDefault(r => r.Contains(mouse));
            if (row != hoverRow) { hoverRow = row; hoverSince = DateTime.Now; BeginInvokeDelayed(500); Invalidate(); }
        }
    }
    internal readonly List<RectangleF> rowRects = new();
    RectangleF hoverRow;

    void BeginInvokeDelayed(int ms)
    {
        var t = new System.Windows.Forms.Timer { Interval = ms };
        t.Tick += (_, _) => { t.Stop(); t.Dispose(); Invalidate(); };
        t.Start();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        mouse = new PointF(-1, -1);
        hoverId = null; Kick();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = new PointF(e.X / Z, e.Y / Z);
        var h = HitAt(p);
        focusVisible = false;
        if (e.Button == MouseButtons.Right)
        {
            if (modal != null) return;
            popup = null;
            if (h?.Context != null) h.Context(p);
            Invalidate();
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (popup != null && (h == null || !h.Id.StartsWith("popup:")))
        {
            var wasId = popup.Id;
            popup = null; Invalidate();
            if (h == null || h.Id == wasId) return;
        }
        if (h?.Drag != null) { dragging = h.Drag; Capture = true; h.Drag(p); return; }
        pressId = h?.Id;
        if (h != null && h.Focusable) focusId = h.Id;
        if (!idSearch.Focused && !logSearch.Focused && !helpSearch.Focused && !cleanerSearch.Focused) Focus();
        else if (h == null || !h.Id.StartsWith("search")) Focus();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragging != null) { dragging = null; Capture = false; Invalidate(); return; }
        if (e.Button != MouseButtons.Left) return;
        var p = new PointF(e.X / Z, e.Y / Z);
        var h = HitAt(p);
        if (h != null && h.Id == pressId)
        {
            bool dbl = h.DoubleClick != null && lastClickId == h.Id && (DateTime.Now - lastClick).TotalMilliseconds < SystemInformation.DoubleClickTime;
            if (dbl) { h.DoubleClick(); lastClickId = null; }
            else { h.Click?.Invoke(); lastClickId = h.Id; lastClick = DateTime.Now; }
        }
        pressId = null;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        LastActivity = DateTime.Now;
        if (popup != null || modal != null) return;
        ScrollBy(-e.Delta / 120f * 70);
    }

    void ScrollBy(float dy)
    {
        if (!scrollArea.TryGetValue(Page, out var a)) return;
        var max = Math.Max(0, a.content - (a.bottom - a.top));
        scroll[Page] = Math.Clamp(scroll[Page] + dy, 0, max);
        Invalidate();
    }

    /// <summary>Draws a scrollbar thumb in the right gutter (x ≈ 1571–1579) and registers drag handling.</summary>
    void Scrollbar(Graphics g, float top, float bottom, float content)
    {
        scrollArea[Page] = (top, bottom, content);
        float view = bottom - top;
        var max = Math.Max(0, content - view);
        if (scroll[Page] > max) { scroll[Page] = max; Invalidate(); }
        if (content <= view + 0.5f) return;
        float trackX = X1 + 5;
        float th = Math.Max(40, view * view / content);
        float ty = top + (view - th) * (scroll[Page] / max);
        var thumb = new RectangleF(trackX, ty, 8, th);
        float hv = Math.Max(H("scroll"), dragging != null ? 1 : 0);
        D.Fill(g, thumb, D.Mix(T.Scroll, T.P.ScrollHot, hv), 4);
        float grab = -1;
        var h = AddHit(new RectangleF(trackX - 4, top, 16, view), "scroll", null, false, pt =>
        {
            if (grab < 0) grab = thumb.Contains(pt) ? pt.Y - thumb.Y : th / 2;
            var y = pt.Y - grab - top;
            scroll[Page] = Math.Clamp(y / (view - th) * max, 0, max);
            Invalidate();
        });
        h.Focusable = false;
    }

    /// <summary>Scrolls the current page so that [y0,y1] (content coordinates) is visible.</summary>
    void EnsureVisible(float y0, float y1)
    {
        if (!scrollArea.TryGetValue(Page, out var a)) return;
        float view = a.bottom - a.top, sc = scroll[Page];
        if (y0 < sc) scroll[Page] = y0;
        else if (y1 > sc + view) scroll[Page] = y1 - view;
        var max = Math.Max(0, a.content - view);
        scroll[Page] = Math.Clamp(scroll[Page], 0, max);
    }

    protected override bool IsInputKey(Keys keyData) => true;

    void MoveFocus(int dir)
    {
        var list = hits.Where(h => h.Focusable && (modal == null || h.Id.StartsWith("modal:b")) && h.R.Width > 0 && h.R.Height > 0).ToList();
        if (list.Count == 0) return;
        int i = list.FindIndex(h => h.Id == focusId);
        i = i < 0 ? (dir > 0 ? 0 : list.Count - 1) : (i + dir + list.Count) % list.Count;
        focusId = list[i].Id;
        focusVisible = true;
        if (modal != null && int.TryParse(focusId.AsSpan(7), out var mi)) modal.Focus = mi;
        Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        LastActivity = DateTime.Now;
        bool typing = idSearch.Focused || logSearch.Focused || helpSearch.Focused || cleanerSearch.Focused || authInputs.Values.Any(t => t.Focused);

        // dialogs first
        if (modal != null)
        {
            if (keyData == Keys.Escape) { CloseModal(); return true; }
            if (keyData == Keys.Tab || keyData == Keys.Right) { modal.Focus = (modal.Focus + 1) % modal.Buttons.Length; focusVisible = true; Invalidate(); return true; }
            if (keyData == (Keys.Shift | Keys.Tab) || keyData == Keys.Left) { modal.Focus = (modal.Focus - 1 + modal.Buttons.Length) % modal.Buttons.Length; focusVisible = true; Invalidate(); return true; }
            if (keyData == Keys.Enter || keyData == Keys.Space) { var b = modal.Buttons[modal.Focus]; CloseModal(); b.Act?.Invoke(); return true; }
            return true;
        }
        if (popup != null)
        {
            if (keyData == Keys.Escape) { popup = null; Invalidate(); return true; }
            if (keyData == Keys.Down) { popup.Key = (popup.Key + 1) % popup.Items.Length; Invalidate(); return true; }
            if (keyData == Keys.Up) { popup.Key = popup.Key <= 0 ? popup.Items.Length - 1 : popup.Key - 1; Invalidate(); return true; }
            if ((keyData == Keys.Enter || keyData == Keys.Space) && popup.Key >= 0) { var p = popup; popup = null; p.Pick?.Invoke(p.Key); Invalidate(); return true; }
            return true;
        }
        if (Page == Page.Auth) return base.ProcessCmdKey(ref msg, keyData);

        switch (keyData)
        {
            case Keys.Control | Keys.K:
            case Keys.Control | Keys.F:
                if (Page == Page.Identifiers) ShowInput(idSearch);
                else if (Page == Page.ChangeLog) ShowInput(logSearch);
                else if (Page == Page.Help) ShowInput(helpSearch);
                else if (Page == Page.Cleaner && cleanTarget == null) ShowInput(cleanerSearch);
                else { Navigate(Page.Identifiers); ShowInput(idSearch); }
                return true;
            case Keys.F5: RescanRequested?.Invoke(); return true;
            case Keys.F1: Navigate(Page.Help); return true;
            case Keys.Control | Keys.Oemcomma: Navigate(Page.Settings); return true;
            case Keys.Control | Keys.S: BaselineRequested?.Invoke(); return true;
            case Keys.Control | Keys.E:
                if (Page == Page.ChangeLog) ExportLog(S.Settings.ExportFormat);
                else { if (Page != Page.Identifiers) Navigate(Page.Identifiers); ExportIdentifiers(S.Settings.ExportFormat); }
                return true;
        }
        if (typing) return base.ProcessCmdKey(ref msg, keyData);

        switch (keyData)
        {
            case Keys.Escape:
                if (selectedKey != null) { selectedKey = null; Invalidate(); return true; }
                if (focusVisible) { focusVisible = false; Invalidate(); return true; }
                break;
            case Keys.Tab: MoveFocus(1); return true;
            case Keys.Shift | Keys.Tab: MoveFocus(-1); return true;
            case Keys.Enter:
            case Keys.Space:
                if (focusVisible && focusId != null) { hits.LastOrDefault(h => h.Id == focusId)?.Click?.Invoke(); Invalidate(); return true; }
                if (Page == Page.Identifiers && selectedKey != null && keyData == Keys.Enter) { ShowDetails(selectedKey); return true; }
                break;
            case Keys.Control | Keys.C:
                if (Page == Page.Identifiers && selectedKey != null) { CopySelected(); return true; }
                break;
            case Keys.Down:
                if (Page == Page.Identifiers) { MoveSelection(1); return true; }
                ScrollBy(60); return true;
            case Keys.Up:
                if (Page == Page.Identifiers) { MoveSelection(-1); return true; }
                ScrollBy(-60); return true;
            case Keys.PageDown: ScrollBy(400); return true;
            case Keys.PageUp: ScrollBy(-400); return true;
            case Keys.Home: ScrollBy(-1e6f); return true;
            case Keys.End: ScrollBy(1e6f); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // Let the form handle caption dragging and edge resizing.
    const int WM_NCHITTEST = 0x84, HTTRANSPARENT = -1;
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_NCHITTEST)
        {
            var sp = new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF));
            var cp = PointToClient(sp);
            var edge = IsMaximized() ? 0 : 6;
            if (InCaption(cp) || cp.X < edge || cp.Y < edge || cp.X >= Width - edge || cp.Y >= Height - edge)
            {
                var h = HitAt(new PointF(cp.X / Z, cp.Y / Z));
                if (h == null || h.Id == "modal:backdrop" || cp.Y < edge || cp.X < edge || cp.X >= Width - edge || cp.Y >= Height - edge) { m.Result = (IntPtr)HTTRANSPARENT; return; }
            }
        }
        base.WndProc(ref m);
    }
}
