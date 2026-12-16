using System.Runtime.InteropServices;

namespace HwidChecker;

public enum Page { Identifiers, ChangeLog, Settings, Auth }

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
    public Action RescanRequested, SettingsChanged, BaselineRequested, MinimizeRequested, MaximizeRequested, CloseRequested;
    public Func<bool> IsMaximized = () => false;

    // ---- hit testing ----
    class Hit { public RectangleF R; public string Id; public Action Click; public Action<PointF> Drag; public bool Hand = true; }
    readonly List<Hit> hits = new();
    string hoverId, pressId;
    PointF mouse = new(-1, -1);
    Action<PointF> dragging;

    // ---- popups ----
    class Popup { public RectangleF Anchor; public string[] Items; public int Selected = -1; public Action<int> Pick; public float Width; public bool AlignRight; public string Id; }
    Popup popup;

    // ---- toast ----
    string toast; DateTime toastUntil;
    readonly System.Windows.Forms.Timer uiTimer = new() { Interval = 250 };

    // ---- text inputs ----
    internal readonly TextBox idSearch, logSearch;

    public Shell(AppState state)
    {
        S = state;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque | ControlStyles.Selectable, true);
        idSearch = MakeInput();
        logSearch = MakeInput();
        uiTimer.Tick += (_, _) =>
        {
            if (toast != null && DateTime.Now > toastUntil) { toast = null; Invalidate(); }
            if (Scanning) Invalidate();
        };
        uiTimer.Start();
    }

    TextBox MakeInput()
    {
        var t = new TextBox { BorderStyle = BorderStyle.None, BackColor = T.InputBg, ForeColor = T.Text, Visible = false, TabStop = true };
        t.TextChanged += (_, _) => { scroll[Page] = 0; Invalidate(); };
        t.LostFocus += (_, _) => { if (t.Text.Length == 0) { t.Visible = false; Invalidate(); } };
        t.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { t.Text = ""; Focus(); e.SuppressKeyPress = true; }
        };
        Controls.Add(t);
        return t;
    }

    void ShowInput(TextBox t)
    {
        t.Visible = true;
        PositionInputs();
        t.Focus();
        t.SelectionStart = t.Text.Length;
    }

    RectangleF idSearchRect, logSearchRect;

    void PositionInputs()
    {
        void Place(TextBox t, RectangleF r, bool active)
        {
            if (!active) { if (t.Visible) t.Visible = false; return; }
            var f = new Font(T.UiFamily, 18.75f * Z, FontStyle.Regular, GraphicsUnit.Pixel);
            if (t.Font.Size != f.Size) t.Font = f; else f.Dispose();
            var h = t.PreferredHeight;
            var b = new Rectangle((int)(r.X * Z), (int)((r.Y + r.Height / 2) * Z - h / 2f), (int)(r.Width * Z), h);
            if (t.Bounds != b) t.Bounds = b;
            if (t.Text.Length > 0 && !t.Visible) t.Visible = true;
        }
        Place(idSearch, idSearchRect, Page == Page.Identifiers);
        Place(logSearch, logSearchRect, Page == Page.ChangeLog);
        PositionAuthInputs();
    }

    // ---- per page scroll ----
    readonly Dictionary<Page, float> scroll = new() { [Page.Identifiers] = 0, [Page.ChangeLog] = 0, [Page.Settings] = 0 };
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
        if (component != null && component != Component) { Component = component; scroll[Page.Identifiers] = 0; }
        popup = null;
        Focus();
        Invalidate();
    }

    public void Toast(string msg) { toast = msg; toastUntil = DateTime.Now.AddSeconds(1.6); Invalidate(); }

    public void CopyText(string s, string what = "Copied to clipboard")
    {
        try { Clipboard.SetText(string.IsNullOrEmpty(s) ? " " : s); Toast(what); } catch { Toast("Clipboard unavailable"); }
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
            case Page.Auth: PaintAuth(g); break;
        }
        if (Page != Page.Auth)
        {
            PaintStatusBar(g);
            PaintSidebar(g);
        }
        PaintTitleBar(g);
        PaintPopup(g);
        PaintTip(g);
        PaintToast(g);
        PositionInputs();
    }

    void AddHit(RectangleF r, string id, Action click, bool hand = true, Action<PointF> drag = null) =>
        hits.Add(new Hit { R = r, Id = id, Click = click, Hand = hand, Drag = drag });

    bool Hover(string id) => hoverId == id && popup == null || (popup != null && hoverId == id && id.StartsWith("popup:"));
    bool HoverRect(RectangleF r) => popup == null && r.Contains(mouse);

    // ---------------------------------------------------------------- title bar
    void PaintTitleBar(Graphics g)
    {
        D.Fill(g, new RectangleF(0, 0, LW, TitleH), T.TitleBar);
        D.HLine(g, 0, LW, TitleH - 1, T.TitleLine);
        Icons.Draw(g, Ic.Logo, 35, 23, 26, T.Blue, 2.1f);
        D.Text(g, "HWID Checker", T.F(19.75f, FontStyle.Bold), T.Text, 65, 23);

        // caption buttons (62 px each, glyph centres at 1430 / 1491 / 1553 in the reference)
        var btns = new (Ic ic, string id, Action a)[]
        {
            (Ic.WinMin, "win:min", () => MinimizeRequested?.Invoke()),
            (IsMaximized() ? Ic.WinRestore : Ic.WinMax, "win:max", () => MaximizeRequested?.Invoke()),
            (Ic.WinClose, "win:close", () => CloseRequested?.Invoke()),
        };
        float bw = 62, x = LW - bw * 3;
        foreach (var b in btns)
        {
            var r = new RectangleF(x, 0, bw, TitleH - 1);
            if (Hover(b.id)) D.Fill(g, r, b.id == "win:close" ? T.CloseHover : Color.FromArgb(0x2a, 0x2f, 0x37));
            Icons.Draw(g, b.ic, x + bw / 2 - 1, 23, 22, T.Text, 1.4f);
            AddHit(r, b.id, b.a, false);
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
        ("All", "All hardware", Ic.Layers), ("BIOS", "BIOS", Ic.Chip), ("Motherboard", "Motherboard", Ic.Board), ("CPU", "CPU", Ic.Chip),
        ("GPU", "GPU", Ic.Gpu), ("Storage", "Storage", Ic.Database), ("Network", "Network", Ic.Wifi), ("Displays", "Displays", Ic.Monitor), ("System", "System", Ic.System)
    };

    void PaintSidebar(Graphics g)
    {
        D.Fill(g, new RectangleF(0, TitleH, SideW, LH - TitleH), T.Sidebar);
        D.VLine(g, SideW, TitleH, LH, T.SidebarBorder);

        void Item(float cy, string id, string label, Ic icon, bool selected, Action click, string count = null, Color? countColor = null)
        {
            var r = new RectangleF(12, cy - 23, 264, 46);
            if (selected) D.Fill(g, r, T.Selected, 7);
            else if (Hover(id)) D.Fill(g, r, T.NavHover, 7);
            Icons.Draw(g, icon, 43, cy, 24, T.Icon, 1.7f);
            D.Text(g, label, T.F(19f), T.Text, 76, cy, 170);
            if (count != null) D.Text(g, count, T.F(19f), countColor ?? T.Muted, 261, cy, 80, StringAlignment.Far);
            AddHit(r, id, click);
        }

        Item(97, "nav:ident", "Identifiers", Ic.Identifiers, Page == Page.Identifiers, () => Navigate(Page.Identifiers));
        Item(147, "nav:log", "Change log", Ic.History, Page == Page.ChangeLog, () => Navigate(Page.ChangeLog));
        D.HLine(g, 20, 268, 192, T.Divider);
        DrawSpaced(g, "COMPONENTS", T.F(15.5f), T.Muted, 29, 228, 0.9f);

        float y = 280;
        foreach (var n in NavComponents)
        {
            string count = null; Color? cc = null;
            if (n.comp == "All") count = S.Rows.Count(r => r.Status != RowStatus.Missing).ToString();
            else { var c = S.ChangesIn(n.comp); if (c > 0) { count = c.ToString(); cc = T.Amber; } }
            var comp = n.comp;
            Item(y, "nav:c:" + comp, n.label, n.icon, Page == Page.Identifiers && Component == comp, () => Navigate(Page.Identifiers, comp), count, cc);
            y += 47.4f;
        }

        D.HLine(g, 20, 268, LH - 74, T.Divider);
        Item(LH - 41, "nav:settings", "Settings", Ic.Gear, Page == Page.Settings, () => Navigate(Page.Settings));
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
        using (var b = new SolidBrush(Scanning ? T.Blue : live ? T.Green : T.Faint)) g.FillEllipse(b, 313.5f, cy - 5.5f, 11, 11);
        D.Text(g, Scanning ? "Scanning…" : live ? "Live monitoring" : "Monitoring paused", T.F(17.75f), T.Text, 339, cy);

        var dd = new RectangleF(492, cy - 18, 130, 36);
        DrawDropdown(g, dd, AppSettings.IntervalShort(S.Settings.IntervalSeconds), "dd:interval-bar", 17.5f, T.DropBg);
        AddHit(dd, "dd:interval-bar", () => OpenPopup("dd:interval-bar", dd, AppSettings.Intervals.Select(AppSettings.IntervalShort).ToArray(),
            Array.IndexOf(AppSettings.Intervals, S.Settings.IntervalSeconds), i => { S.Settings.IntervalSeconds = AppSettings.Intervals[i]; SettingsChanged?.Invoke(); }, 160, false, true));

        var tg = new RectangleF(643, cy - 14, 51, 28);
        D.Toggle(g, tg, live, Hover("tg:live-bar"));
        AddHit(tg, "tg:live-bar", () => { S.Settings.LiveMonitoring = !S.Settings.LiveMonitoring; SettingsChanged?.Invoke(); });

        // fingerprint, right aligned (copy icon centre at W-36)
        var fpFont = T.Mono(19.5f);
        float copyCx = LW - 36;
        float fpW = D.W(S.Fingerprint, fpFont);
        float fpX = copyCx - 26 - fpW;
        D.Text(g, S.Fingerprint, fpFont, T.Text, fpX, cy);
        D.Text(g, "Fingerprint", T.F(18f), T.Muted, fpX - 20, cy, 200, StringAlignment.Far);
        var cr = new RectangleF(copyCx - 15, cy - 15, 30, 30);
        if (Hover("copy:fp")) D.Fill(g, cr, T.BtnBgHover, 5);
        Icons.Draw(g, Ic.Copy, copyCx, cy, 22, T.Icon, 1.6f);
        AddHit(cr, "copy:fp", () => CopyText(S.Fingerprint, "Fingerprint copied"));
    }

    // ---------------------------------------------------------------- shared widgets
    internal void DrawDropdown(Graphics g, RectangleF r, string text, string id, float fontPx, Color bg)
    {
        var open = popup?.Id == id;
        D.Box(g, r, Hover(id) || open ? T.BtnBgHover : bg, open ? T.InputBorderFocus : T.DropBorder, 6);
        D.Text(g, text, T.F(fontPx), T.Text, r.X + 15, r.Y + r.Height / 2, r.Width - 48);
        Icons.Draw(g, Ic.ChevronDown, r.Right - 22, r.Y + r.Height / 2, 18, T.Icon, 1.6f);
    }

    /// <summary>Outlined (or primary) button. Icon centre and text start are offsets from the left edge, as measured in the reference.</summary>
    internal void Button(Graphics g, RectangleF r, string id, Ic icon, string text, Action click, bool primary = false, float iconDx = 37, float textDx = 65, bool chevron = false, float fontPx = 19.5f)
    {
        var hov = Hover(id);
        if (primary) D.Fill(g, r, hov ? T.PrimaryHover : T.Primary, 7);
        else D.Box(g, r, hov || popup?.Id == id ? T.BtnBgHover : T.BtnBg, T.BtnBorder, 7);
        float cy = r.Y + r.Height / 2;
        if (icon != Ic.None) Icons.Draw(g, icon, r.X + iconDx, cy, 25, primary ? Color.White : T.Icon, 1.8f);
        D.Text(g, text, T.F(fontPx), primary ? Color.White : T.Text, r.X + textDx, cy);
        if (chevron) Icons.Draw(g, Ic.ChevronDown, r.Right - 23, cy, 18, T.Icon, 1.6f);
        AddHit(r, id, click);
    }

    internal void OpenPopup(string id, RectangleF anchor, string[] items, int selected, Action<int> pick, float width = 0, bool alignRight = false, bool above = false)
    {
        if (popup?.Id == id) { popup = null; Invalidate(); return; }
        popup = new Popup { Id = id, Anchor = anchor, Items = items, Selected = selected, Pick = pick, Width = width <= 0 ? anchor.Width : width, AlignRight = alignRight || above && false };
        popupAbove = above;
        Invalidate();
    }
    bool popupAbove;

    void PaintPopup(Graphics g)
    {
        if (popup == null) return;
        float ih = 38, pad = 6;
        float h = popup.Items.Length * ih + pad * 2;
        float x = popup.AlignRight ? popup.Anchor.Right - popup.Width : popup.Anchor.X;
        float y = popupAbove ? popup.Anchor.Y - h - 6 : popup.Anchor.Bottom + 6;
        if (!popupAbove && y + h > LH - 4) y = popup.Anchor.Y - h - 6;
        var r = new RectangleF(x, y, popup.Width, h);
        // shadow
        using (var sp = D.Round(new RectangleF(r.X - 2, r.Y + 2, r.Width + 4, r.Height + 6), 9))
        using (var sb = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillPath(sb, sp);
        D.Box(g, r, T.MenuBg, T.MenuBorder, 8);
        // swallow clicks inside the menu frame
        AddHit(r, "popup:frame", () => { }, false);
        for (int i = 0; i < popup.Items.Length; i++)
        {
            var ir = new RectangleF(r.X + 5, r.Y + pad + i * ih, r.Width - 10, ih);
            var id = "popup:" + i;
            if (hoverId == id) D.Fill(g, ir, T.Selected, 6);
            D.Text(g, popup.Items[i], T.F(17.5f), T.Text, ir.X + 12, ir.Y + ih / 2, ir.Width - 44);
            if (i == popup.Selected) Icons.Draw(g, Ic.Check, ir.Right - 18, ir.Y + ih / 2, 18, T.Blue, 2f);
            int idx = i; var p = popup;
            AddHit(ir, id, () => { popup = null; p.Pick?.Invoke(idx); Invalidate(); });
        }
    }

    internal (string text, float x, float y)? tip;
    void PaintTip(Graphics g)
    {
        if (tip == null) return;
        var (text, x, y) = tip.Value;
        tip = null;
        var f = T.Mono(17f);
        float w = Math.Min(D.W(text, f) + 24, LW - x - 12), h = 34;
        if (x + w > LW - 8) x = LW - 8 - w;
        var r = new RectangleF(x - 12, y, w, h);
        D.Box(g, r, T.MenuBg, T.MenuBorder, 6);
        D.Text(g, text, f, T.Text, r.X + 12, r.Y + h / 2, w - 24);
    }

    void PaintToast(Graphics g)
    {
        if (toast == null) return;
        var f = T.F(17.5f);
        float w = D.W(toast, f) + 56, h = 44;
        var r = new RectangleF(SideW + (LW - SideW - w) / 2, LH - StatusH - h - 18, w, h);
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
        Cursor = h != null && h.Hand && (popup == null || id != null) ? Cursors.Hand : Cursors.Default;
        if (id != hoverId) { hoverId = id; Invalidate(); }
        else
        {
            // repaint only when the pointer moves onto a different table row
            var row = rowRects.FirstOrDefault(r => r.Contains(mouse));
            if (row != hoverRow) { hoverRow = row; Invalidate(RowHoverRegion()); }
        }
    }
    internal readonly List<RectangleF> rowRects = new();
    RectangleF hoverRow;

    Rectangle RowHoverRegion() => new((int)(SideW * Z), (int)(TitleH * Z), (int)((LW - SideW) * Z) + 1, (int)((LH - TitleH - StatusH) * Z));

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        mouse = new PointF(-1, -1);
        if (hoverId != null) { hoverId = null; }
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var p = new PointF(e.X / Z, e.Y / Z);
        var h = HitAt(p);
        if (popup != null && (h == null || !h.Id.StartsWith("popup:")))
        {
            // click outside closes the popup; clicking its own anchor again just closes it
            var wasId = popup.Id;
            popup = null; Invalidate();
            if (h == null || h.Id == wasId) return;
        }
        if (h?.Drag != null) { dragging = h.Drag; Capture = true; h.Drag(p); return; }
        pressId = h?.Id;
        if (!idSearch.Focused && !logSearch.Focused) Focus();
        else if (h == null || !h.Id.StartsWith("search")) Focus();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragging != null) { dragging = null; Capture = false; Invalidate(); return; }
        var p = new PointF(e.X / Z, e.Y / Z);
        var h = HitAt(p);
        if (h != null && h.Id == pressId) h.Click?.Invoke();
        pressId = null;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        LastActivity = DateTime.Now;
        if (popup != null) return;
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
        if (scroll[Page] > max) scroll[Page] = max;
        if (content <= view + 0.5f) return;
        float trackX = X1 + 5;
        float th = Math.Max(40, view * view / content);
        float ty = top + (view - th) * (scroll[Page] / max);
        var thumb = new RectangleF(trackX, ty, 8, th);
        var hot = Hover("scroll") || dragging != null;
        D.Fill(g, thumb, hot ? Color.FromArgb(0x7a, 0x85, 0x91) : T.Scroll, 4);
        float grab = -1;
        AddHit(new RectangleF(trackX - 4, top, 16, view), "scroll", null, false, pt =>
        {
            if (grab < 0) grab = thumb.Contains(pt) ? pt.Y - thumb.Y : th / 2;
            var y = pt.Y - grab - top;
            scroll[Page] = Math.Clamp(y / (view - th) * max, 0, max);
            Invalidate();
        });
    }

    protected override bool IsInputKey(Keys keyData) => true;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        LastActivity = DateTime.Now;
        if (Page == Page.Auth) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == (Keys.Control | Keys.K) || keyData == (Keys.Control | Keys.F))
        {
            if (Page == Page.Identifiers) ShowInput(idSearch);
            else if (Page == Page.ChangeLog) ShowInput(logSearch);
            return true;
        }
        if (keyData == Keys.F5) { RescanRequested?.Invoke(); return true; }
        if (keyData == Keys.Escape && popup != null) { popup = null; Invalidate(); return true; }
        if (!idSearch.Focused && !logSearch.Focused)
        {
            if (keyData == Keys.PageDown) { ScrollBy(400); return true; }
            if (keyData == Keys.PageUp) { ScrollBy(-400); return true; }
            if (keyData == Keys.Down) { ScrollBy(60); return true; }
            if (keyData == Keys.Up) { ScrollBy(-60); return true; }
            if (keyData == Keys.Home) { ScrollBy(-1e6f); return true; }
            if (keyData == Keys.End) { ScrollBy(1e6f); return true; }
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
                // caption bar region without an interactive hit
                var h = HitAt(new PointF(cp.X / Z, cp.Y / Z));
                if (h == null || cp.Y < edge || cp.X < edge || cp.X >= Width - edge || cp.Y >= Height - edge) { m.Result = (IntPtr)HTTRANSPARENT; return; }
            }
        }
        base.WndProc(ref m);
    }
}
