using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HwidChecker;

public partial class Shell
{
    bool changesOnly;
    readonly HashSet<string> collapsed = new();
    string selectedKey;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    internal static string FmtTime(DateTime t) => t.ToString("h:mm tt", Inv);
    internal static string FmtDateTime(DateTime t) => t.ToString("MMM d, h:mm tt", Inv);

    string Search => idSearch.Text.Trim();
    bool Compact => S.Settings.Density == "compact";

    bool Matches(DiffRow r)
    {
        if (changesOnly && !r.IsChange) return false;
        var q = Search;
        if (q.Length == 0) return true;
        bool M(string s) => s != null && s.Contains(q, StringComparison.OrdinalIgnoreCase);
        return M(r.Item.Name) || M(r.Item.Group) || M(r.Item.Component) || ((!S.Settings.MaskOnScreen || !D.Sensitive(r.Item.Name)) && (M(r.Current) || M(r.Baseline)));
    }

    /// <summary>Rows visible on the identifiers page for the current component, filter and search.</summary>
    internal List<DiffRow> VisibleRows() =>
        S.Rows.Where(r => (Component == "All" || r.Item.Component == Component) && Matches(r)).ToList();

    enum VK { Pinned, Group, Item, Gap }
    class VRow { public VK K; public float H; public DiffRow R; public string GroupKey, Title; public Ic Icon; public int Count; }

    List<VRow> BuildRows(float rowH, float groupH)
    {
        var list = new List<VRow>();
        var rows = VisibleRows();
        var pinned = rows.Where(r => r.IsChange).ToList();
        foreach (var r in pinned) list.Add(new VRow { K = VK.Pinned, H = Compact ? 50 : 58, R = r });
        list.Add(new VRow { K = VK.Gap, H = pinned.Count > 0 ? 14 : 9 });

        var comps = Component == "All" ? Collector.Components : new[] { Component };
        bool first = true;
        foreach (var comp in comps)
        {
            var compRows = rows.Where(r => r.Item.Component == comp).ToList();
            if (compRows.Count == 0) continue;
            foreach (var grp in compRows.GroupBy(r => r.Item.Group))
            {
                if (!first) list.Add(new VRow { K = VK.Gap, H = Compact ? 8 : 12 });
                first = false;
                var key = comp + "/" + grp.Key;
                // on "All hardware" the first group of each component carries the component's name (as in the reference)
                bool lead = Component == "All" && grp.Key == compRows[0].Item.Group;
                list.Add(new VRow { K = VK.Group, H = groupH, GroupKey = key, Title = lead ? comp : grp.Key, Icon = lead ? Icons.ForComponent(comp) : Icons.ForGroup(comp, grp.Key), Count = grp.Count() });
                if (!collapsed.Contains(key))
                    foreach (var r in grp) list.Add(new VRow { K = VK.Item, H = rowH, R = r });
            }
        }
        return list;
    }

    IEnumerable<string> VisibleGroupKeys() => VisibleRows().Select(r => r.Item.Component + "/" + r.Item.Group).Distinct();

    void PaintIdentifiers(Graphics g)
    {
        float x0 = X0, x1 = X1;
        var title = Component == "All" ? "Hardware identifiers" : Component;

        // ---------------- header
        D.Text(g, title, T.F(36.5f, FontStyle.Bold), T.Text, 317, 85, x1 - 153 - 18 - 199 - 340);
        float cy = 129;
        Icons.Draw(g, Ic.Clock, 329, cy, 21, T.Muted, 1.6f);
        float x = 351;
        var f18 = T.F(18f);
        D.Text(g, "Baseline", f18, T.Muted, x, cy); x += D.W("Baseline", f18) + 17;
        var bTxt = S.Baseline == null ? "None yet" : FmtDateTime(S.Baseline.Saved);
        D.Text(g, bTxt, f18, T.Text2, x, cy); x += D.W(bTxt, f18) + 29;
        D.VLine(g, x, cy - 10, cy + 10, T.Faint); x += 29;
        D.Text(g, "Last scan", f18, T.Muted, x, cy); x += D.W("Last scan", f18) + 15;
        D.Text(g, Scanning && S.LastScan == null ? "Scanning…" : S.LastScan.HasValue ? FmtTime(S.LastScan.Value) : "Not yet", f18, T.Text2, x, cy);

        // same width in both states; the icon turns while scanning
        Button(g, new RectangleF(x1 - 153, 75, 153, 47), "btn:rescan", Ic.Refresh, Scanning ? "Scanning" : "Rescan", () => RescanRequested?.Invoke(), true, 39, 66.5f,
            iconRotate: Scanning ? spin : 0, tooltip: "Rescan (F5)");
        Button(g, new RectangleF(x1 - 153 - 18 - 199, 75, 199, 47), "btn:baseline", Ic.Doc, "Save baseline", () => BaselineRequested?.Invoke(), tooltip: "Save baseline (Ctrl+S)");

        // ---------------- banner (machine-wide on every identifiers screen)
        var changes = S.Rows.Where(r => r.IsChange).ToList();
        var unchanged = S.Rows.Count(r => !r.IsChange);
        var br = new RectangleF(x0, 162, x1 - x0, 54);
        float bcy = br.Y + br.Height / 2;
        bool has = changes.Count > 0;
        D.Box(g, br, has ? T.AmberBg : T.GreenBg, has ? T.AmberBorder : T.GreenBorder, 8);
        var accent = has ? T.Amber : T.Green;
        Icons.Draw(g, has ? Ic.Swap : Ic.Check, 348, bcy, 26, accent, 2f);
        var bf = T.F(20.5f, FontStyle.Bold);
        var head = S.Rows.Count == 0 ? (Scanning ? "Scanning hardware…" : "No scan yet") : has ? (changes.Count == 1 ? "1 change detected" : $"{changes.Count} changes detected") : "No changes detected";
        D.Text(g, head, bf, accent, 384, bcy);
        float hx = 384 + D.W(head, bf) + 24;
        D.VLine(g, hx, bcy - 12, bcy + 12, has ? T.P.BannerDivChanged : T.P.BannerDivOk);
        var parts = new List<string>();
        int nNew = changes.Count(c => c.Status == RowStatus.New), nCh = changes.Count(c => c.Status == RowStatus.Changed), nRm = changes.Count(c => c.Status == RowStatus.Missing);
        string summary = $"{unchanged} unchanged";
        if (has && (nNew > 0 ? 1 : 0) + (nCh > 0 ? 1 : 0) + (nRm > 0 ? 1 : 0) > 1)
            summary = string.Join("  ·  ", new[] { nCh > 0 ? $"{nCh} changed" : null, nNew > 0 ? $"{nNew} new" : null, nRm > 0 ? $"{nRm} removed" : null }.Where(s => s != null)) + $"  ·  {unchanged} unchanged";
        D.Text(g, summary, T.F(19f), T.Text2, hx + 24, bcy, br.Right - hx - 240);
        if (has)
        {
            var vt = changes.Count == 1 ? "View change" : "View changes";
            var vf = T.F(19.5f);
            float vw = D.W(vt, vf);
            var vr = new RectangleF(br.Right - 21 - 22 - 10 - vw - 8, br.Y + 8, vw + 22 + 10 + 16, br.Height - 16);
            float hv = H("banner:view");
            if (hv > 0) D.Fill(g, vr, D.Alpha(T.P.BannerHover, (int)(255 * hv)), 6);
            D.Text(g, vt, vf, T.Amber, vr.X + 8, bcy);
            Icons.Draw(g, Ic.ArrowRight, br.Right - 32, bcy, 24, T.Amber, 1.9f);
            AddHit(vr, "banner:view", () =>
            {
                changesOnly = true;
                Navigate(Page.Identifiers, changes.All(c => c.Item.Component == changes[0].Item.Component) ? changes[0].Item.Component : "All");
                scroll[Page.Identifiers] = 0; Invalidate();
            }).Radius = 6;
        }

        // ---------------- toolbar
        float ty = 237, th = 45, tcy = ty + th / 2;
        var sr = new RectangleF(x0, ty, 446, th);
        bool focused = idSearch.Focused;
        D.Box(g, sr, T.InputBg, focused ? T.InputBorderFocus : D.Mix(T.InputBorder, T.P.InputBorderHover, H("search:id")), 7);
        Icons.Draw(g, Ic.Search, x0 + 27, tcy, 23, T.Text2, 1.8f);
        AddHit(sr, "search:id", () => ShowInput(idSearch), false).Focusable = true;
        var kr = new RectangleF(sr.Right - 71, ty + 8, 60, 29);
        if (idSearch.Text.Length == 0)
        {
            D.Fill(g, kr, T.Kbd, 5);
            D.Text(g, "Ctrl  K", T.F(15.5f), T.Text2, kr.X + kr.Width / 2, tcy, kr.Width, StringAlignment.Center);
            if (!idSearch.Visible) D.Text(g, "Search identifiers", T.F(18.75f), T.Muted, x0 + 54, tcy);
            idSearchRect = new RectangleF(x0 + 54, ty, kr.X - x0 - 62, th);
        }
        else
        {
            var cl = new RectangleF(sr.Right - 40, tcy - 14, 28, 28);
            if (Hover("search:clear")) D.Fill(g, cl, T.BtnBgHover, 5);
            Icons.Draw(g, Ic.WinClose, cl.X + 14, tcy, 18, T.Muted, 1.8f);
            AddHit(cl, "search:clear", () => { idSearch.Text = ""; Invalidate(); }).Tooltip = "Clear search";
            idSearchRect = new RectangleF(x0 + 54, ty, sr.Width - 100, th);
        }

        var tg = new RectangleF(785, tcy - 14, 51, 28);
        D.Toggle(g, tg, changesOnly, H("tg:changes"));
        D.Text(g, "Changes only", T.F(19f), T.Text2, 848, tcy);
        AddHit(new RectangleF(780, ty, 60 + D.W("Changes only", T.F(19f)) + 14, th), "tg:changes", () => { changesOnly = !changesOnly; scroll[Page.Identifiers] = 0; Invalidate(); });

        var er = new RectangleF(x1 - 158, ty, 158, th);
        Button(g, er, "btn:export", Ic.Download, "Export", () => OpenPopup("btn:export", er, new[] { "Text (.txt)", "CSV (.csv)", "JSON (.json)" },
            Array.IndexOf(AppSettings.Formats, S.Settings.ExportFormat), i => ExportIdentifiers(AppSettings.Formats[i]), 210, true), false, 33, 61, true, tooltip: "Export (Ctrl+E)");
        var car = new RectangleF(x1 - 158 - 17 - 141, ty, 141, th);
        Button(g, car, "btn:copyall", Ic.Copy, "Copy all", () => CopyText(ViewAsText(false), null, new PointF(car.X + car.Width / 2, car.Y - 4)), false, 31, 57);
        // expand / collapse all (compact pair, left of Copy all)
        var keys = VisibleGroupKeys().ToList();
        var ca = new RectangleF(car.X - 12 - 45, ty, 45, th);
        var ea = new RectangleF(ca.X - 8 - 45, ty, 45, th);
        if (ea.X > 848 + D.W("Changes only", T.F(19f)) + 16)
        {
            IconButton(g, ea, "btn:expand", Ic.ExpandAll, "Expand all groups", () => { foreach (var k in keys) collapsed.Remove(k); Invalidate(); });
            IconButton(g, ca, "btn:collapse", Ic.CollapseAll, "Collapse all groups", () => { foreach (var k in keys) collapsed.Add(k); Invalidate(); });
        }

        PaintIdentifierTable(g);
    }

    // ---- column geometry: identifier | current | baseline | status, with equal value columns ----
    (float tx0, float tx1, float c1, float c2, float c3) Columns()
    {
        float tx0 = 312, tx1 = X1 - 6, tw = tx1 - tx0;
        float identW = Math.Clamp(S.Settings.ColIdent * tw, 200, tw * 0.45f);
        float statusW = Math.Clamp(S.Settings.ColStatus * tw, 130, 260);
        float valW = (tw - identW - statusW) / 2;
        return (tx0, tx1, tx0 + identW, tx0 + identW + valW, tx0 + identW + valW * 2);
    }

    void PaintIdentifierTable(Graphics g)
    {
        var (tx0, tx1, c1, c2, c3) = Columns();
        float tw = tx1 - tx0;
        float top = 301, hdrH = 43;
        float bodyTop = top + hdrH + 1, bodyBottom = LH - StatusH - 8;
        float rowH = Compact ? 28 : Component == "All" ? 35 : 33;
        float groupH = Compact ? 30 : 35;

        var vrows = BuildRows(rowH, groupH);
        lastRows = vrows;
        float content = vrows.Sum(v => v.H);
        var sc = scroll[Page.Identifiers];
        float valW = c2 - c1;
        var mono = T.Mono(Compact ? 18f : 19.5f);
        var nameF = T.F(Compact ? 17.5f : 19f);

        var clip = g.Clip;
        g.SetClip(new RectangleF(tx0 - 6, bodyTop, tw + 12, bodyBottom - bodyTop));
        float y = bodyTop - sc;
        foreach (var v in vrows)
        {
            if (y > bodyBottom) break;
            if (y + v.H < bodyTop) { y += v.H; continue; }
            var rr = new RectangleF(tx0, y, tw, v.H);
            var vis = ClipRect(rr, bodyTop, bodyBottom);
            switch (v.K)
            {
                case VK.Pinned:
                {
                    var r = v.R;
                    float cy = y + v.H / 2;
                    bool sel = selectedKey == r.Item.Key;
                    var accent = T.ForStatus(r.Status);
                    D.Fill(g, new RectangleF(tx0, y, tw, v.H - 1), T.RowTint(r.Status));
                    if (sel) D.Fill(g, new RectangleF(tx0, y, tw, v.H - 1), D.Alpha(T.P.Cyan, 18));
                    D.HLine(g, tx0, tx1, y + v.H - 1, T.RowTintLine(r.Status));
                    D.Fill(g, new RectangleF(tx0 - 3, y, 4, v.H - 1), accent, 1.5f);
                    D.VLine(g, c2, y, y + v.H - 1, T.RowTintLine(r.Status));
                    Icons.Draw(g, Icons.ForComponent(r.Item.Component), tx0 + 36, cy, 26, T.Icon, 1.8f);
                    D.Text(g, r.Item.Name, T.F(Compact ? 17.5f : 18.75f, FontStyle.Bold), T.Text, tx0 + 76, cy - (Compact ? 9 : 11), c1 - tx0 - 90);
                    D.Text(g, $"{r.Item.Group}", T.F(Compact ? 15.5f : 16.75f), T.Text2, tx0 + 76, cy + (Compact ? 10 : 12), c1 - tx0 - 90);
                    ValueCell(g, r, true, mono, c1 + 15, cy, valW, true, accent);
                    ValueCell(g, r, false, mono, c2 + 21, cy, valW, HoverRect(vis), T.Text2);
                    StatusCell(g, r.Status, c3, cy);
                    if (sel && focusedTable) D.Ring(g, new RectangleF(tx0 + 2, y + 2, tw - 4, v.H - 5), T.P.Cyan, 3, 1.5f);
                    RowHits(r, vis);
                    break;
                }
                case VK.Group:
                {
                    float cy = y + v.H / 2;
                    var key = v.GroupKey;
                    float hv = H("grp:" + key);
                    D.Fill(g, new RectangleF(tx0, y, tw, v.H), D.Mix(T.GroupHeader, T.P.GroupHeaderHover, hv));
                    D.HLine(g, tx0, tx1, y + v.H - 1, T.GroupLine);
                    var isCol = collapsed.Contains(key);
                    Icons.Draw(g, Ic.ChevronDown, tx0 + 23, cy, 19, T.Icon, 1.8f, isCol ? -90 : 0);
                    Icons.Draw(g, v.Icon, tx0 + 62, cy, 24, T.Icon, 1.7f);
                    var tf = T.F(Compact ? 18f : 19.25f, FontStyle.Bold);
                    D.Text(g, v.Title, tf, T.Text, tx0 + 93, cy, c2 - tx0 - 110);
                    var gch = S.Rows.Count(r => r.IsChange && r.Item.Component + "/" + r.Item.Group == key);
                    float after = tx0 + 93 + D.W(v.Title, tf) + 14;
                    if (isCol) { D.Text(g, v.Count == 1 ? "1 identifier" : $"{v.Count} identifiers", T.F(16.5f), T.Muted, after, cy); after += D.W($"{v.Count} identifiers", T.F(16.5f)) + 12; }
                    if (gch > 0)
                    {
                        var t = gch == 1 ? "1 change" : $"{gch} changes";
                        var cf = T.F(15f, FontStyle.Bold);
                        var pr = new RectangleF(after, cy - 11, D.W(t, cf) + 16, 22);
                        D.Fill(g, pr, T.AmberBg, 11);
                        D.Text(g, t, cf, T.Amber, pr.X + 8, cy);
                    }
                    var h = AddHit(vis, "grp:" + key, () => { if (!collapsed.Remove(key)) collapsed.Add(key); Invalidate(); });
                    h.Radius = 2;
                    if (key == "System/Security")
                    {
                        var bf2 = T.F(16.5f);
                        float bw2 = D.W("Turn on or off", bf2) + 54;
                        var sbr = new RectangleF(tx1 - 12 - bw2, y + 4, bw2, v.H - 8);
                        float shv = H("sec:manage");
                        D.Box(g, sbr, D.Mix(T.BtnBg, T.BtnBgHover, shv), T.BtnBorder, 6);
                        Icons.Draw(g, Ic.Sliders, sbr.X + 19, cy, 17, T.Icon, 1.6f);
                        D.Text(g, "Turn on or off", bf2, T.Text, sbr.X + 34, cy);
                        AddHit(ClipRect(sbr, bodyTop, bodyBottom), "sec:manage", () => { Navigate(Page.Security); LoadSecurity(); }).Radius = 6;
                    }
                    h.Context = p => ContextMenu(p,
                        (isCol ? "Expand group" : "Collapse group", () => { if (!collapsed.Remove(key)) collapsed.Add(key); Invalidate(); }),
                        ("Expand all groups", () => { foreach (var k in VisibleGroupKeys()) collapsed.Remove(k); Invalidate(); }),
                        ("Collapse all groups", () => { foreach (var k in VisibleGroupKeys()) collapsed.Add(k); Invalidate(); }),
                        ("Copy group", () => CopyText(string.Join("\r\n", S.Rows.Where(r => r.Item.Component + "/" + r.Item.Group == key).Select(r => $"{r.Item.Name}: {r.Current ?? "(removed)"}")), "Group copied")));
                    break;
                }
                case VK.Item:
                {
                    var r = v.R;
                    float cy = y + v.H / 2;
                    bool rowHover = HoverRect(vis);
                    bool sel = selectedKey == r.Item.Key;
                    rowRects.Add(rr);
                    D.Fill(g, new RectangleF(tx0, y, tw, v.H), sel ? T.P.RowSelected : rowHover ? T.RowHover : T.Row);
                    D.HLine(g, tx0, tx1, y + v.H - 1, T.RowLine);
                    D.VLine(g, c2, y, y + v.H - 1, T.ColLine);
                    float nx = tx0 + 57;
                    D.Text(g, r.Item.Name, nameF, T.Text, nx, cy, c1 - nx - 12);
                    ValueCell(g, r, true, mono, c1 + 15, cy, valW, rowHover || sel, r.IsChange ? T.ForStatus(r.Status) : T.Text);
                    ValueCell(g, r, false, mono, c2 + 21, cy, valW, rowHover || sel, r.IsChange ? T.Text2 : T.Text);
                    StatusCell(g, r.Status, c3, cy, r.Current == "(empty)");
                    if (sel && focusedTable) D.Ring(g, new RectangleF(tx0 + 2, y + 1, tw - 4, v.H - 3), T.P.Cyan, 3, 1.5f);
                    RowHits(r, vis);
                    break;
                }
            }
            y += v.H;
        }
        if (vrows.All(v => v.K == VK.Gap)) EmptyState(g, tx0, tw, bodyTop);
        g.Clip = clip;

        // sticky header (drawn after rows so it sits on top)
        using (var p = D.RoundTop(new RectangleF(tx0 + 0.5f, top + 0.5f, tw - 1, hdrH), 6))
        {
            using var b = new SolidBrush(T.TableHeader); g.FillPath(b, p);
            using var pen = new Pen(T.TableBorder, 1); g.DrawPath(pen, p);
        }
        D.VLine(g, c2, top + 1, top + hdrH, T.TableBorder);
        var hf = T.F(19f, FontStyle.Bold);
        float hcy = top + hdrH / 2 + 0.5f;
        D.Text(g, "Identifier", hf, T.Text, tx0 + 16, hcy, c1 - tx0 - 24);
        D.Text(g, "Current value", hf, T.Text, c1 + 13, hcy, c2 - c1 - 20);
        D.Text(g, "Baseline value", hf, T.Text, c2 + 17, hcy, c3 - c2 - 20);
        D.Text(g, "Status", hf, T.Text, c3 + 14, hcy);

        // column resize handles (identifier|current and baseline|status); value columns stay equal
        Splitter(g, c1, top, hdrH, "split:ident", px =>
        {
            S.Settings.ColIdent = Math.Clamp((px - tx0) / tw, 200 / tw, 0.45f);
        });
        Splitter(g, c3, top, hdrH, "split:status", px =>
        {
            S.Settings.ColStatus = Math.Clamp((tx1 - px) / tw, 130 / tw, 260 / tw);
        });

        Scrollbar(g, top, bodyBottom, content + hdrH + 1);
    }
    List<VRow> lastRows = new();
    bool focusedTable => Focused && !focusVisible;

    void Splitter(Graphics g, float x, float top, float h, string id, Action<float> set)
    {
        float hv = Math.Max(H(id), dragging != null && hoverId == id ? 1 : 0);
        if (hv > 0) D.Fill(g, new RectangleF(x - 1.5f, top + 6, 3, h - 12), D.Alpha(T.P.Cyan, (int)(200 * hv)), 1.5f);
        var hit = AddHit(new RectangleF(x - 6, top, 12, h), id, null, false, p => { set(p.X); Invalidate(); });
        hit.Cursor = Cursors.VSplit;
        hit.Focusable = false;
        hit.Tooltip = "Drag to resize. Double click to reset.";
        hit.DoubleClick = () => { var d = new AppSettings(); S.Settings.ColIdent = d.ColIdent; S.Settings.ColStatus = d.ColStatus; SettingsChanged?.Invoke(); };
        hit.Click = () => SettingsChanged?.Invoke();
    }

    void RowHits(DiffRow r, RectangleF vis)
    {
        var key = r.Item.Key;
        var h = AddHit(vis, "row:" + key, () => { selectedKey = key; Focus(); Invalidate(); }, false);
        h.Focusable = false;
        h.DoubleClick = () => ShowDetails(key);
        h.Context = p =>
        {
            selectedKey = key;
            ContextMenu(p,
                ("Copy current value", () => CopyText(r.Current ?? "", "Current value copied")),
                (r.Baseline != null ? "Copy baseline value" : null, () => CopyText(r.Baseline, "Baseline value copied")),
                ("Copy identifier name", () => CopyText($"{r.Item.Component} / {r.Item.Group} / {r.Item.Name}", "Name copied", null, false)),
                ("Copy row", () => CopyText($"{r.Item.Component} / {r.Item.Group} / {r.Item.Name}: {r.Current ?? "(removed)"}" + (r.IsChange ? $" (baseline: {r.Baseline ?? "-"})" : ""), "Row copied")),
                ("View details", () => ShowDetails(key)));
        };
        // copy icons sit on top of the row hit
        foreach (var c in pendingCopyHits) { var ch = AddHit(c.r, c.id, c.act); ch.Tooltip = c.tip; ch.Radius = 5; ch.Focusable = false; }
        pendingCopyHits.Clear();
    }
    readonly List<(RectangleF r, string id, Action act, string tip)> pendingCopyHits = new();

    /// <summary>
    /// Value cell. Current and baseline columns get identical widths and an identical reserved copy slot, and monospace
    /// truncation is by character count, so matching values cut at exactly the same character. Changed characters are highlighted.
    /// </summary>
    void ValueCell(Graphics g, DiffRow r, bool current, Font f, float x, float cy, float colW, bool showCopy, Color c)
    {
        var raw = current ? r.Current : r.Baseline;
        const float copySlot = 36;
        float maxW = colW - 30 - copySlot;
        if (raw == null) { D.HLine(g, x + 1, x + 13, cy, c, 1.6f); return; }
        if (raw == "(empty)")
        {
            D.Text(g, "Unavailable", T.F(17.5f, FontStyle.Italic), T.P.Unavailable, x, cy);
            return;
        }
        var shown = Show(raw, r.Item.Name);
        if (r.Item.Group == "Security" && r.Item.Name != "TPM version")
        {
            // security status gets a coloured dot: green = on, red = off / missing
            bool on = raw == "Enabled" || raw == "UEFI";
            bool off = raw.StartsWith("Disabled") || raw.StartsWith("Not") || raw == "Legacy BIOS";
            using (var b = new SolidBrush(on ? T.Green : off ? T.P.Removed : T.P.Unavailable)) g.FillEllipse(b, x, cy - 5, 10, 10);
            x += 18; maxW -= 18;
        }
        var text = D.FitMono(shown, f, maxW, out bool trimmed);
        // highlight differing characters (common prefix/suffix kept plain)
        if (r.Status == RowStatus.Changed && shown == raw && r.Item.Group != "Security" && r.Current != null && r.Baseline != null)
        {
            string a = r.Current, b = r.Baseline, mine = current ? a : b;
            int pre = 0; while (pre < a.Length && pre < b.Length && a[pre] == b[pre]) pre++;
            int suf = 0; while (suf < a.Length - pre && suf < b.Length - pre && a[a.Length - 1 - suf] == b[b.Length - 1 - suf]) suf++;
            int from = pre, to = mine.Length - suf;
            int visible = trimmed ? text.Length - 1 : text.Length;
            if (trimmed && to > visible) { from = Math.Min(from, visible); to = visible + 1; } // difference continues past the cut: include the "…"
            to = Math.Min(to, text.Length);
            if (to > from)
            {
                float cw = D.CharW(f);
                D.Fill(g, new RectangleF(x + from * cw - 1, cy - 12, (to - from) * cw + 2, 24), current ? T.P.DiffHi : D.Alpha(T.P.Unavailable, 45), 3);
            }
        }
        D.Text(g, text, f, c, x, cy, maxW + 40);
        if (trimmed && popup == null && modal == null && new RectangleF(x, cy - 15, maxW, 30).Contains(mouse) && (DateTime.Now - hoverSince).TotalMilliseconds > 400)
            tip = (shown, x, cy + 20, true);
        float w = D.CharW(f) * text.Length;
        var cr = new RectangleF(x + Math.Min(w, maxW) + 6, cy - 15, 30, 30);
        if (showCopy)
        {
            var id = (current ? "copyc:" : "copyb:") + r.Item.Key;
            float hv = H(id);
            if (hv > 0) D.Fill(g, cr, D.Alpha(T.P.IsDark ? Color.White : Color.Black, (int)(30 * hv)), 5);
            Icons.Draw(g, Ic.Copy, cr.X + 15, cy, 22, current && r.IsChange ? c : T.Icon, 1.6f);
            var v = raw;
            pendingCopyHits.Add((cr, id, () => CopyText(v, null, new PointF(cr.X + 15, cr.Y - 2)), current ? "Copy current value" : "Copy baseline value"));
        }
    }

    void StatusCell(Graphics g, RowStatus st, float c3, float cy, bool unavailable = false)
    {
        var f = T.F(Compact ? 18f : 19.5f, FontStyle.Bold);
        switch (st)
        {
            case RowStatus.Same:
                if (unavailable)
                {
                    Icons.Draw(g, Ic.Minus, c3 + 26, cy, 20, T.P.Unavailable, 1.8f);
                    D.Text(g, "Unavailable", T.F(Compact ? 17.5f : 18.5f), T.P.Unavailable, c3 + 52, cy, 140);
                    break;
                }
                Icons.Draw(g, Ic.Check, c3 + 26, cy, 21, T.Text, 1.8f);
                D.Text(g, "Same", T.F(Compact ? 18f : 19f), T.Text2, c3 + 52, cy);
                break;
            case RowStatus.New:
                Icons.Draw(g, Ic.Plus, c3 + 23, cy, 24, T.P.New, 2.2f);
                D.Text(g, "New", f, T.P.New, c3 + 43, cy);
                break;
            case RowStatus.Changed:
                Icons.Draw(g, Ic.Swap, c3 + 23, cy, 22, T.P.Changed, 2f);
                D.Text(g, "Changed", f, T.P.Changed, c3 + 43, cy);
                break;
            case RowStatus.Missing:
                Icons.Draw(g, Ic.Minus, c3 + 23, cy, 24, T.P.Removed, 2.2f);
                D.Text(g, "Removed", f, T.P.Removed, c3 + 43, cy);
                break;
        }
    }

    void EmptyState(Graphics g, float tx0, float tw, float top)
    {
        float cx = tx0 + tw / 2, y = top + 70;
        Ic icon; Color ic; string title, hint, action = null; Action act = null;
        if (S.Rows.Count == 0)
        {
            icon = Ic.Refresh; ic = T.P.Cyan;
            title = Scanning ? "Reading hardware identifiers…" : "No identifiers collected yet";
            hint = Scanning ? "This usually takes a few seconds." : "Run a scan to read this PC's hardware identifiers.";
            if (!Scanning) { action = "Scan now"; act = () => RescanRequested?.Invoke(); }
        }
        else if (Search.Length > 0)
        {
            icon = Ic.Search; ic = T.Muted;
            title = $"No identifiers match “{Search}”";
            hint = S.Settings.MaskOnScreen ? "Values are masked, so search covers identifier names only." : "Try a different name or value.";
            action = "Clear search"; act = () => { idSearch.Text = ""; Invalidate(); };
        }
        else
        {
            icon = Ic.Check; ic = T.Green;
            title = "No changes since the baseline";
            hint = S.Baseline == null ? "" : $"Every identifier matches the baseline saved {FmtDateTime(S.Baseline.Saved)}.";
            action = "Show all identifiers"; act = () => { changesOnly = false; Invalidate(); };
        }
        Icons.Draw(g, icon, cx, y, 34, ic, 2f);
        D.Text(g, title, T.F(20f, FontStyle.Bold), T.Text, cx, y + 44, tw, StringAlignment.Center);
        D.Text(g, hint, T.F(17.5f), T.Muted, cx, y + 74, tw, StringAlignment.Center);
        if (action != null)
        {
            var bf = T.F(17.5f);
            float bw = D.W(action, bf) + 40;
            var r = new RectangleF(cx - bw / 2, y + 100, bw, 40);
            float hv = H("empty:act");
            D.Box(g, r, D.Mix(T.BtnBg, T.BtnBgHover, hv), T.BtnBorder, 7);
            D.Text(g, action, bf, T.Text, cx, r.Y + 20, bw, StringAlignment.Center);
            AddHit(r, "empty:act", act);
        }
    }

    // ---------------- selection, details ----------------
    void MoveSelection(int dir)
    {
        var items = lastRows.Where(v => v.K is VK.Item or VK.Pinned).ToList();
        if (items.Count == 0) return;
        int i = items.FindIndex(v => v.R.Item.Key == selectedKey && (v.K == VK.Item || items.All(o => o.R.Item.Key != selectedKey || o.K == VK.Pinned)));
        i = i < 0 ? (dir > 0 ? 0 : items.Count - 1) : Math.Clamp(i + dir, 0, items.Count - 1);
        selectedKey = items[i].R.Item.Key;
        // keep it in view
        float y = 0;
        foreach (var v in lastRows) { if (v == items[i]) break; y += v.H; }
        EnsureVisible(y, y + items[i].H);
        Invalidate();
    }

    void CopySelected()
    {
        var r = S.Rows.FirstOrDefault(x => x.Item.Key == selectedKey);
        if (r != null) CopyText(r.Current ?? "", "Current value copied");
    }

    void ShowDetails(string key)
    {
        var r = S.Rows.FirstOrDefault(x => x.Item.Key == key);
        if (r == null) return;
        var mono = T.Mono(18f);
        ShowModal(r.Item.Name, Icons.ForComponent(r.Item.Component), (g, x, y, w) =>
        {
            float y0 = y;
            D.Text(g, $"{r.Item.Component}  ·  {r.Item.Group}", T.F(16.5f), T.Muted, x, y + 10, w); y += 34;
            void Block(string label, string val, Color c, string copyId)
            {
                D.Text(g, label, T.F(16f, FontStyle.Bold), T.Text2, x, y + 10); y += 26;
                var shown = val == null ? "None" : val == "(empty)" ? "Unavailable" : Show(val, r.Item.Name);
                var lines = D.WrapMono(shown, mono, w - 60);
                var box = new RectangleF(x, y, w, lines.Count * 26 + 18);
                D.Box(g, box, T.InputBg, T.InputBorder, 7);
                float ly = y + 9 + 13;
                foreach (var l in lines) { D.Text(g, l, mono, c, x + 14, ly, w - 60); ly += 26; }
                if (val != null && val != "(empty)")
                {
                    var cr = new RectangleF(box.Right - 40, box.Y + 6, 32, 32);
                    float hv = H(copyId);
                    if (hv > 0) D.Fill(g, cr, D.Alpha(T.P.IsDark ? Color.White : Color.Black, (int)(30 * hv)), 5);
                    Icons.Draw(g, Ic.Copy, cr.X + 16, cr.Y + 16, 21, T.Icon, 1.6f);
                    AddHit(cr, copyId, () => CopyText(val, null, new PointF(cr.X + 16, cr.Y - 2))).Focusable = false;
                }
                y += box.Height + 14;
            }
            Block("Current value", r.Current, r.IsChange ? T.ForStatus(r.Status) : T.Text, "modal:copyc");
            Block("Baseline value", r.Baseline, T.Text2, "modal:copyb");
            var stTxt = r.Status switch { RowStatus.New => "New. This wasn't in your baseline.", RowStatus.Changed => "Changed since your baseline.", RowStatus.Missing => "Removed. Your PC no longer reports this.", _ => r.Current == "(empty)" ? "Unavailable on this PC" : "Same as the baseline" };
            D.Text(g, "Status", T.F(16f, FontStyle.Bold), T.Text2, x, y + 10);
            D.Text(g, stTxt, T.F(17f), r.IsChange ? T.ForStatus(r.Status) : T.Text, x + 70, y + 10, w - 70);
            y += 26;
            return y - y0;
        }, 640, new ModalButton { Text = "Close", Primary = true });
    }

    // ---------------- copy / export ----------------
    static string StatusWord(RowStatus s) => s switch { RowStatus.Same => "Same", RowStatus.Missing => "Removed", _ => s.ToString() };

    internal string ViewAsText(bool mask)
    {
        var sb = new StringBuilder();
        sb.Append($"{AppInfo.Name}: {(Component == "All" ? "All hardware" : Component)}\r\n");
        sb.Append($"Scanned: {(S.LastScan.HasValue ? S.LastScan.Value.ToString("yyyy-MM-dd HH:mm:ss", Inv) : "-")}   Baseline: {(S.Baseline == null ? "-" : S.Baseline.Saved.ToString("yyyy-MM-dd HH:mm:ss", Inv))}\r\n");
        sb.Append($"Fingerprint: {(mask ? D.Mask(S.Fingerprint) : S.Fingerprint)}\r\n\r\n");
        string lastHead = null;
        foreach (var r in VisibleRows().OrderBy(r => Array.IndexOf(Collector.Components, r.Item.Component)))
        {
            var head = $"{r.Item.Component} / {r.Item.Group}";
            if (head != lastHead) { sb.Append($"[{head}]\r\n"); lastHead = head; }
            string M(string v) => mask && D.Sensitive(r.Item.Name) ? D.Mask(v) : v;
            sb.Append($"  {r.Item.Name}: {(r.Current == "(empty)" ? "(unavailable)" : M(r.Current)) ?? "(removed)"}");
            if (r.IsChange) sb.Append($"   [{StatusWord(r.Status).ToUpperInvariant()}, baseline: {M(r.Baseline) ?? "-"}]");
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    void ExportIdentifiers(string format)
    {
        var mask = S.Settings.MaskExports;
        string M(DiffRow r, string v) => mask && D.Sensitive(r.Item.Name) ? D.Mask(v) : v;
        string content = format switch
        {
            "csv" => "Component,Group,Identifier,Current value,Baseline value,Status\r\n" + string.Join("\r\n", VisibleRows().Select(r =>
                string.Join(",", new[] { r.Item.Component, r.Item.Group, r.Item.Name, M(r, r.Current) ?? "", M(r, r.Baseline) ?? "", StatusWord(r.Status) }.Select(Csv)))),
            "json" => JsonSerializer.Serialize(new
            {
                exported = DateTime.Now, app = $"{AppInfo.Name} {AppInfo.Version}", fingerprint = mask ? D.Mask(S.Fingerprint) : S.Fingerprint, baselineSaved = S.Baseline?.Saved,
                identifiers = VisibleRows().Select(r => new { component = r.Item.Component, group = r.Item.Group, name = r.Item.Name, current = M(r, r.Current), baseline = M(r, r.Baseline), status = StatusWord(r.Status) })
            }, new JsonSerializerOptions { WriteIndented = true }),
            _ => ViewAsText(mask)
        };
        SaveExport($"hwid_{(Component == "All" ? "all" : Component.ToLowerInvariant())}_{DateTime.Now:yyyyMMdd_HHmmss}", format, content);
    }

    internal static string Csv(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    internal void SaveExport(string baseName, string format, string content)
    {
        using var d = new SaveFileDialog
        {
            FileName = baseName + "." + format,
            Filter = format switch { "csv" => "CSV file|*.csv", "json" => "JSON file|*.json", _ => "Text file|*.txt" },
        };
        if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
        try { File.WriteAllText(d.FileName, content); Toast("Exported " + Path.GetFileName(d.FileName)); }
        catch (Exception ex) { Confirm("Export failed", ex.Message, "OK", null, false, Ic.Info); }
    }
}
