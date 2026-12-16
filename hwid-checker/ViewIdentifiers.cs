using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HwidChecker;

public partial class Shell
{
    bool changesOnly;
    readonly HashSet<string> collapsed = new();

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    internal static string FmtTime(DateTime t) => t.ToString("h:mm tt", Inv);
    internal static string FmtDateTime(DateTime t) => t.ToString("MMM d, h:mm tt", Inv);

    string Search => idSearch.Text.Trim();

    bool Matches(DiffRow r)
    {
        if (changesOnly && !r.IsChange) return false;
        var q = Search;
        if (q.Length == 0) return true;
        bool M(string s) => s != null && s.Contains(q, StringComparison.OrdinalIgnoreCase);
        return M(r.Item.Name) || M(r.Item.Group) || M(r.Item.Component) || M(r.Current) || M(r.Baseline);
    }

    /// <summary>Rows visible on the identifiers page for the current component, filter and search.</summary>
    internal List<DiffRow> VisibleRows() =>
        S.Rows.Where(r => (Component == "All" || r.Item.Component == Component) && Matches(r)).ToList();

    enum VK { Pinned, Group, Item, Gap }
    class VRow { public VK K; public float H; public DiffRow R; public string GroupKey, Title; public Ic Icon; }

    List<VRow> BuildRows(float rowH)
    {
        var list = new List<VRow>();
        var rows = VisibleRows();
        var pinned = rows.Where(r => r.IsChange).ToList();
        foreach (var r in pinned) list.Add(new VRow { K = VK.Pinned, H = 58, R = r });
        list.Add(new VRow { K = VK.Gap, H = pinned.Count > 0 ? 14 : 9 });

        // ordering: component order, then group order of first appearance
        var comps = Component == "All" ? Collector.Components : new[] { Component };
        bool first = true;
        foreach (var comp in comps)
        {
            var compRows = rows.Where(r => r.Item.Component == comp).ToList();
            if (compRows.Count == 0) continue;
            foreach (var grp in compRows.GroupBy(r => r.Item.Group))
            {
                if (!first) list.Add(new VRow { K = VK.Gap, H = 12 });
                first = false;
                var key = comp + "/" + grp.Key;
                // on "All hardware" the first group of each component carries the component's name (as in the reference)
                bool lead = Component == "All" && grp.Key == compRows[0].Item.Group;
                list.Add(new VRow { K = VK.Group, H = 35, GroupKey = key, Title = lead ? comp : grp.Key, Icon = lead ? Icons.ForComponent(comp) : Icons.ForGroup(comp, grp.Key) });
                if (!collapsed.Contains(key))
                    foreach (var r in grp) list.Add(new VRow { K = VK.Item, H = rowH, R = r });
            }
        }
        return list;
    }

    void PaintIdentifiers(Graphics g)
    {
        float x0 = X0, x1 = X1;
        var title = Component == "All" ? "Hardware identifiers" : Component;

        // ---------------- header
        D.Text(g, title, T.F(36.5f, FontStyle.Bold), T.Text, 317, 85, 760);
        float cy = 129;
        Icons.Draw(g, Ic.Clock, 329, cy, 21, T.Muted, 1.6f);
        float x = 351;
        var f18 = T.F(18f);
        D.Text(g, "Baseline", f18, T.Muted, x, cy); x += D.W("Baseline", f18) + 17;
        var bTxt = S.Baseline == null ? "—" : FmtDateTime(S.Baseline.Saved);
        D.Text(g, bTxt, f18, T.Text2, x, cy); x += D.W(bTxt, f18) + 29;
        D.VLine(g, x, cy - 10, cy + 10, T.Faint); x += 29;
        D.Text(g, "Last scan", f18, T.Muted, x, cy); x += D.W("Last scan", f18) + 15;
        D.Text(g, Scanning && S.LastScan == null ? "Scanning…" : S.LastScan.HasValue ? FmtTime(S.LastScan.Value) : "—", f18, T.Text2, x, cy);

        Button(g, new RectangleF(x1 - 153, 75, 153, 47), "btn:rescan", Ic.Refresh, Scanning ? "Scanning" : "Rescan", () => RescanRequested?.Invoke(), true, 39, 66.5f);
        Button(g, new RectangleF(x1 - 153 - 18 - 199, 75, 199, 47), "btn:baseline", Ic.Doc, "Save baseline", () => BaselineRequested?.Invoke());

        // ---------------- banner
        // banner is machine-wide on every identifiers screen (as in the reference)
        var changes = S.Rows.Where(r => r.IsChange).ToList();
        var unchanged = S.Rows.Count(r => !r.IsChange);
        var br = new RectangleF(x0, 162, x1 - x0, 54);
        float bcy = br.Y + br.Height / 2;
        bool has = changes.Count > 0;
        D.Box(g, br, has ? T.AmberBg : T.GreenBg, has ? T.AmberBorder : T.GreenBorder, 8);
        var accent = has ? T.Amber : T.Green;
        Icons.Draw(g, has ? Ic.Swap : Ic.Check, 348, bcy, 26, accent, 2f);
        var bf = T.F(20.5f, FontStyle.Bold);
        var head = S.Rows.Count == 0 ? "Scanning hardware…" : has ? (changes.Count == 1 ? "1 change detected" : $"{changes.Count} changes detected") : "No changes detected";
        D.Text(g, head, bf, accent, 384, bcy);
        float hx = 384 + D.W(head, bf) + 24;
        D.VLine(g, hx, bcy - 12, bcy + 12, has ? Color.FromArgb(0x6e, 0x5c, 0x3c) : Color.FromArgb(0x3c, 0x6e, 0x52));
        D.Text(g, $"{unchanged} unchanged", T.F(19f), T.Text2, hx + 24, bcy);
        if (has)
        {
            var vt = changes.Count == 1 ? "View change" : "View changes";
            var vf = T.F(19.5f);
            float vw = D.W(vt, vf);
            var vr = new RectangleF(br.Right - 21 - 22 - 10 - vw - 8, br.Y + 8, vw + 22 + 10 + 16, br.Height - 16);
            var hov = Hover("banner:view");
            if (hov) D.Fill(g, vr, Color.FromArgb(0x3a, 0x2d, 0x18), 6);
            D.Text(g, vt, vf, T.Amber, vr.X + 8, bcy);
            Icons.Draw(g, Ic.ArrowRight, br.Right - 32, bcy, 24, T.Amber, 1.9f);
            AddHit(vr, "banner:view", () => { changesOnly = true; Navigate(Page.Identifiers, changes.Count > 0 && changes.All(c => c.Item.Component == changes[0].Item.Component) ? changes[0].Item.Component : "All"); scroll[Page.Identifiers] = 0; Invalidate(); });
        }

        // ---------------- toolbar
        float ty = 237, th = 45, tcy = ty + th / 2;
        var sr = new RectangleF(x0, ty, 446, th);
        bool focused = idSearch.Focused;
        D.Box(g, sr, T.InputBg, focused ? T.InputBorderFocus : Hover("search:id") ? Color.FromArgb(0x63, 0x69, 0x73) : T.InputBorder, 7);
        Icons.Draw(g, Ic.Search, x0 + 27, tcy, 23, T.Text2, 1.8f);
        AddHit(sr, "search:id", () => ShowInput(idSearch), false);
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
            AddHit(cl, "search:clear", () => { idSearch.Text = ""; Invalidate(); });
            idSearchRect = new RectangleF(x0 + 54, ty, sr.Width - 100, th);
        }

        var tg = new RectangleF(785, tcy - 14, 51, 28);
        D.Toggle(g, tg, changesOnly, Hover("tg:changes"));
        D.Text(g, "Changes only", T.F(19f), T.Text2, 848, tcy);
        AddHit(new RectangleF(780, ty, 60 + D.W("Changes only", T.F(19f)) + 14, th), "tg:changes", () => { changesOnly = !changesOnly; scroll[Page.Identifiers] = 0; Invalidate(); });

        var er = new RectangleF(x1 - 158, ty, 158, th);
        Button(g, er, "btn:export", Ic.Download, "Export", () => OpenPopup("btn:export", er, new[] { "Text (.txt)", "CSV (.csv)", "JSON (.json)" },
            Array.IndexOf(AppSettings.Formats, S.Settings.ExportFormat), i => ExportIdentifiers(AppSettings.Formats[i]), 210, true), false, 33, 61, true);
        Button(g, new RectangleF(x1 - 158 - 17 - 141, ty, 141, th), "btn:copyall", Ic.Copy, "Copy all", () => CopyText(ViewAsText(false), "Copied all identifiers"), false, 31, 57);

        // ---------------- table
        PaintIdentifierTable(g);
    }

    void PaintIdentifierTable(Graphics g)
    {
        float tx0 = 312, tx1 = X1 - 6, tw = tx1 - tx0;
        float c1 = tx0 + tw * 0.2748f, c2 = tx0 + tw * 0.5577f, c3 = tx0 + tw * 0.8622f;
        float top = 301, hdrH = 43;
        float bodyTop = top + hdrH + 1, bodyBottom = LH - StatusH - 8;
        float rowH = Component == "All" ? 35 : 33;

        var vrows = BuildRows(rowH);
        float content = vrows.Sum(v => v.H);
        var sc = scroll[Page.Identifiers];

        var clip = g.Clip;
        g.SetClip(new RectangleF(tx0 - 6, bodyTop, tw + 12, bodyBottom - bodyTop));
        float y = bodyTop - sc;
        var mono = T.Mono(19.5f);
        var nameF = T.F(19f);
        int hoverIndex = 0;
        foreach (var v in vrows)
        {
            if (y > bodyBottom) break;
            if (y + v.H < bodyTop) { y += v.H; continue; }
            var rr = new RectangleF(tx0, y, tw, v.H);
            switch (v.K)
            {
                case VK.Pinned:
                {
                    var r = v.R;
                    float cy = y + v.H / 2;
                    D.Fill(g, new RectangleF(tx0, y, tw, v.H - 1), T.AmberRow);
                    D.HLine(g, tx0, tx1, y + v.H - 1, T.AmberRowLine);
                    D.Fill(g, new RectangleF(tx0 - 3, y, 4, v.H - 1), T.Amber, 1.5f);
                    D.VLine(g, c2, y, y + v.H - 1, T.AmberRowLine);
                    Icons.Draw(g, Icons.ForComponent(r.Item.Component), tx0 + 36, cy, 26, T.Icon, 1.8f);
                    D.Text(g, r.Item.Name, T.F(18.75f, FontStyle.Bold), T.Text, tx0 + 76, cy - 11, c1 - tx0 - 90);
                    D.Text(g, r.Item.Group, T.F(16.75f), T.Text2, tx0 + 76, cy + 12, c1 - tx0 - 90);
                    ValueCell(g, r.Current, mono, T.Amber, c1 + 15, cy, c2 - c1 - 30, "pin:" + r.Item.Key, true);
                    ValueCell(g, r.Baseline, mono, T.Text2, c2 + 21, cy, c3 - c2 - 30, null, false);
                    StatusCell(g, r.Status, c3, cy);
                    break;
                }
                case VK.Group:
                {
                    float cy = y + v.H / 2;
                    var hov = HoverRect(rr) && Hover("grp:" + v.GroupKey);
                    D.Fill(g, new RectangleF(tx0, y, tw, v.H), hov ? Color.FromArgb(0x26, 0x2c, 0x34) : T.GroupHeader);
                    D.HLine(g, tx0, tx1, y + v.H - 1, T.GroupLine);
                    var isCol = collapsed.Contains(v.GroupKey);
                    Icons.Draw(g, isCol ? Ic.ChevronRight : Ic.ChevronDown, tx0 + 23, cy, 19, T.Icon, 1.8f);
                    Icons.Draw(g, v.Icon, tx0 + 62, cy, 24, T.Icon, 1.7f);
                    D.Text(g, v.Title, T.F(19.25f, FontStyle.Bold), T.Text, tx0 + 93, cy, c2 - tx0 - 110);
                    var key = v.GroupKey;
                    if (isCol)
                    {
                        var n = S.Rows.Count(r => r.Item.Component + "/" + r.Item.Group == key && Matches(r));
                        D.Text(g, $"{n} hidden", T.F(17f), T.Muted, tx0 + 93 + D.W(v.Title, T.F(19.25f, FontStyle.Bold)) + 14, cy);
                    }
                    AddHit(new RectangleF(tx0, Math.Max(y, bodyTop), tw, Math.Min(y + v.H, bodyBottom) - Math.Max(y, bodyTop)), "grp:" + key, () =>
                    {
                        if (!collapsed.Remove(key)) collapsed.Add(key);
                        Invalidate();
                    });
                    break;
                }
                case VK.Item:
                {
                    var r = v.R;
                    float cy = y + v.H / 2;
                    bool rowHover = HoverRect(rr) && mouse.Y >= bodyTop && mouse.Y < bodyBottom;
                    rowRects.Add(rr);
                    D.Fill(g, new RectangleF(tx0, y, tw, v.H), rowHover ? T.RowHover : T.Row);
                    D.HLine(g, tx0, tx1, y + v.H - 1, T.RowLine);
                    D.VLine(g, c2, y, y + v.H - 1, T.ColLine);
                    float nx = tx0 + 57;
                    D.Text(g, r.Item.Name, nameF, T.Text, nx, cy, c1 - nx - 12);
                    bool ch = r.IsChange;
                    ValueCell(g, r.Status == RowStatus.Missing ? null : r.Current, mono, ch ? T.Amber : T.Text, c1 + 15, cy, c2 - c1 - 30, rowHover ? "row:" + r.Item.Key : null, rowHover);
                    ValueCell(g, r.Baseline, mono, ch ? T.Text2 : T.Text, c2 + 21, cy, c3 - c2 - 30, null, false);
                    StatusCell(g, r.Status, c3, cy);
                    hoverIndex++;
                    break;
                }
            }
            y += v.H;
        }
        if (vrows.All(v => v.K == VK.Gap))
        {
            var msg = S.Rows.Count == 0 ? (Scanning ? "Reading hardware identifiers…" : "No identifiers collected yet") : changesOnly && Search.Length == 0 ? "No changes since the baseline" : "No identifiers match your search";
            D.Text(g, msg, T.F(19f), T.Muted, tx0 + tw / 2, bodyTop + 60, tw, StringAlignment.Center);
        }
        g.Clip = clip;

        // sticky header (drawn after rows so it sits on top)
        var hr = new RectangleF(tx0, top, tw, hdrH + 1);
        using (var p = D.RoundTop(new RectangleF(tx0 + 0.5f, top + 0.5f, tw - 1, hdrH), 6))
        {
            using var b = new SolidBrush(T.TableHeader); g.FillPath(b, p);
            using var pen = new Pen(T.TableBorder, 1); g.DrawPath(pen, p);
        }
        D.VLine(g, c2, top + 1, top + hdrH, T.TableBorder);
        var hf = T.F(19f, FontStyle.Bold);
        float hcy = top + hdrH / 2 + 0.5f;
        D.Text(g, "Identifier", hf, T.Text, tx0 + 16, hcy);
        D.Text(g, "Current value", hf, T.Text, c1 + 13, hcy);
        D.Text(g, "Baseline value", hf, T.Text, c2 + 17, hcy);
        D.Text(g, "Status", hf, T.Text, c3 + 14, hcy);

        Scrollbar(g, top, bodyBottom, content + hdrH + 1);
    }

    void ValueCell(Graphics g, string value, Font f, Color c, float x, float cy, float maxW, string copyId, bool showCopy)
    {
        if (value == null) { D.HLine(g, x + 1, x + 13, cy, c, 1.6f); return; }
        float full = D.W(value, f);
        float w = Math.Min(full, maxW - 34);
        D.Text(g, value, f, c, x, cy, maxW - 34);
        if (full > maxW - 34 && popup == null && new RectangleF(x, cy - 15, maxW - 34, 30).Contains(mouse)) tip = (value, x, cy + 20);
        if (copyId == null) return;
        var r = new RectangleF(x + w + 8, cy - 15, 30, 30);
        if (showCopy)
        {
            if (Hover(copyId)) D.Fill(g, r, Color.FromArgb(40, 255, 255, 255), 5);
            Icons.Draw(g, Ic.Copy, r.X + 15, cy, 22, c == T.Amber ? T.Amber : T.Icon, 1.6f);
        }
        var v = value;
        AddHit(r, copyId, () => CopyText(v));
    }

    void StatusCell(Graphics g, RowStatus st, float c3, float cy)
    {
        switch (st)
        {
            case RowStatus.Same:
                Icons.Draw(g, Ic.Check, c3 + 26, cy, 21, T.Text, 1.8f);
                D.Text(g, "Same", T.F(19f), T.Text2, c3 + 52, cy);
                break;
            case RowStatus.New:
                Icons.Draw(g, Ic.Plus, c3 + 23, cy, 24, T.Amber, 2.2f);
                D.Text(g, "New", T.F(19.5f, FontStyle.Bold), T.Amber, c3 + 43, cy);
                break;
            case RowStatus.Changed:
                Icons.Draw(g, Ic.Swap, c3 + 23, cy, 22, T.Amber, 2f);
                D.Text(g, "Changed", T.F(19.5f, FontStyle.Bold), T.Amber, c3 + 43, cy);
                break;
            case RowStatus.Missing:
                Icons.Draw(g, Ic.Minus, c3 + 23, cy, 24, T.Amber, 2.2f);
                D.Text(g, "Missing", T.F(19.5f, FontStyle.Bold), T.Amber, c3 + 43, cy);
                break;
        }
    }

    // ---------------- copy / export ----------------
    string StatusWord(RowStatus s) => s == RowStatus.Same ? "Same" : s.ToString();

    internal string ViewAsText(bool mask)
    {
        string M(string v) => mask ? D.Mask(v) : v;
        var sb = new StringBuilder();
        sb.Append($"HWID Checker — {(Component == "All" ? "All hardware" : Component)}\r\n");
        sb.Append($"Scanned: {(S.LastScan.HasValue ? S.LastScan.Value.ToString("yyyy-MM-dd HH:mm:ss", Inv) : "-")}   Baseline: {(S.Baseline == null ? "-" : S.Baseline.Saved.ToString("yyyy-MM-dd HH:mm:ss", Inv))}\r\n");
        sb.Append($"Fingerprint: {(mask ? D.Mask(S.Fingerprint) : S.Fingerprint)}\r\n\r\n");
        string lastHead = null;
        foreach (var r in VisibleRows().OrderBy(r => Array.IndexOf(Collector.Components, r.Item.Component)))
        {
            var head = $"{r.Item.Component} / {r.Item.Group}";
            if (head != lastHead) { sb.Append($"[{head}]\r\n"); lastHead = head; }
            sb.Append($"  {r.Item.Name}: {M(r.Current) ?? "(missing)"}");
            if (r.IsChange) sb.Append($"   [{StatusWord(r.Status).ToUpperInvariant()} — baseline: {M(r.Baseline) ?? "-"}]");
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    void ExportIdentifiers(string format)
    {
        var mask = S.Settings.MaskExports;
        string M(string v) => mask ? D.Mask(v) : v;
        string content = format switch
        {
            "csv" => "Component,Group,Identifier,Current value,Baseline value,Status\r\n" + string.Join("\r\n", VisibleRows().Select(r =>
                string.Join(",", new[] { r.Item.Component, r.Item.Group, r.Item.Name, M(r.Current) ?? "", M(r.Baseline) ?? "", StatusWord(r.Status) }.Select(Csv)))),
            "json" => JsonSerializer.Serialize(new
            {
                exported = DateTime.Now, fingerprint = mask ? D.Mask(S.Fingerprint) : S.Fingerprint, baselineSaved = S.Baseline?.Saved,
                identifiers = VisibleRows().Select(r => new { component = r.Item.Component, group = r.Item.Group, name = r.Item.Name, current = M(r.Current), baseline = M(r.Baseline), status = StatusWord(r.Status) })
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
        catch (Exception ex) { MessageBox.Show(FindForm(), ex.Message, "Export failed", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}
