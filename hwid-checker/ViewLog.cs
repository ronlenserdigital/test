using System.Text;
using System.Text.Json;

namespace HwidChecker;

public partial class Shell
{
    string logComponent = "All components";
    string logEvent = "All events";
    readonly HashSet<DateTime> collapsedDays = new();
    readonly HashSet<string> expandedEvents = new();
    bool expandedInit;

    static string EventId(HistoryEvent e) => e.Time.Ticks + "|" + e.Type + "|" + e.Key;

    List<HistoryEvent> FilteredHistory()
    {
        var q = logSearch.Text.Trim();
        bool M(string s) => s != null && s.Contains(q, StringComparison.OrdinalIgnoreCase);
        return S.History
            .Where(e => logComponent == "All components" || e.Component == logComponent)
            .Where(e => logEvent == "All events" || e.Type == logEvent)
            .Where(e => q.Length == 0 || M(e.Type) || M(e.Component) || M(e.Group) || M(e.Name) || M(e.Old) || M(e.New) || M(e.Details))
            .OrderByDescending(e => e.Time).ToList();
    }

    void PaintLog(Graphics g)
    {
        float x0 = X0, x1 = X1;
        D.Text(g, "Change log", T.F(36.5f, FontStyle.Bold), T.Text, 317, 85);
        Icons.Draw(g, Ic.Clock, 329, 127, 21, T.Muted, 1.6f);
        D.Text(g, "Hardware changes and saved baselines", T.F(18f), T.Text2, 351, 127);

        var er = new RectangleF(x1 - 158, 77, 158, 44);
        Button(g, er, "btn:logexport", Ic.Download, "Export", () => OpenPopup("btn:logexport", er, new[] { "Text (.txt)", "CSV (.csv)", "JSON (.json)" },
            Array.IndexOf(AppSettings.Formats, S.Settings.ExportFormat), i => ExportLog(AppSettings.Formats[i]), 210, true), false, 33, 61, true);

        // filters
        float fy = 161, fh = 43, fcy = fy + fh / 2;
        var evr = new RectangleF(x1 - 277, fy, 277, fh);
        var cpr = new RectangleF(evr.X - 17 - 292, fy, 292, fh);
        var sr = new RectangleF(x0, fy, cpr.X - 16 - x0, fh);
        D.Box(g, sr, T.InputBg, logSearch.Focused ? T.InputBorderFocus : Hover("search:log") ? Color.FromArgb(0x63, 0x69, 0x73) : T.InputBorder, 7);
        Icons.Draw(g, Ic.Search, x0 + 27, fcy, 23, T.Text2, 1.8f);
        AddHit(sr, "search:log", () => ShowInput(logSearch), false);
        if (logSearch.Text.Length == 0)
        {
            if (!logSearch.Visible) D.Text(g, "Search history", T.F(18.75f), T.Muted, x0 + 52, fcy);
            logSearchRect = new RectangleF(x0 + 52, fy, sr.Width - 70, fh);
        }
        else
        {
            var cl = new RectangleF(sr.Right - 40, fcy - 14, 28, 28);
            if (Hover("search:logclear")) D.Fill(g, cl, T.BtnBgHover, 5);
            Icons.Draw(g, Ic.WinClose, cl.X + 14, fcy, 18, T.Muted, 1.8f);
            AddHit(cl, "search:logclear", () => { logSearch.Text = ""; Invalidate(); });
            logSearchRect = new RectangleF(x0 + 52, fy, sr.Width - 100, fh);
        }

        var compOpts = new[] { "All components", "All hardware" }.Concat(Collector.Components).ToArray();
        DrawDropdown(g, cpr, logComponent, "dd:logcomp", 18f, T.InputBg);
        AddHit(cpr, "dd:logcomp", () => OpenPopup("dd:logcomp", cpr, compOpts, Array.IndexOf(compOpts, logComponent), i => { logComponent = compOpts[i]; scroll[Page.ChangeLog] = 0; }));
        var evOpts = new[] { "All events" }.Concat(EventTypes.All).ToArray();
        DrawDropdown(g, evr, logEvent, "dd:logevent", 18f, T.InputBg);
        AddHit(evr, "dd:logevent", () => OpenPopup("dd:logevent", evr, evOpts, Array.IndexOf(evOpts, logEvent), i => { logEvent = evOpts[i]; scroll[Page.ChangeLog] = 0; }));

        PaintLogTable(g);
    }

    void PaintLogTable(Graphics g)
    {
        float tx0 = 312, tx1 = X1 - 6, tw = tx1 - tx0;
        float cEvent = tx0 + tw * 0.1875f, cComp = tx0 + tw * 0.4022f, cDet = tx0 + tw * 0.6058f;
        float top = 223, hdrH = 43;
        float bodyTop = top + hdrH, bodyBottom = LH - StatusH - 8;

        var events = FilteredHistory();
        if (!expandedInit && S.History.Count > 0)
        {
            var latest = S.History.Where(e => e.IsChange).OrderByDescending(e => e.Time).FirstOrDefault();
            if (latest != null) expandedEvents.Add(EventId(latest));
            expandedInit = true;
        }

        // layout pass
        var days = events.GroupBy(e => e.Time.Date).ToList();
        const float dayH = 38, rowH = 37, expH = 131, dayGap = 10;
        float content = 0;
        for (int i = 0; i < days.Count; i++)
        {
            if (i > 0) content += dayGap;
            content += dayH;
            if (!collapsedDays.Contains(days[i].Key))
                foreach (var e in days[i]) content += expandedEvents.Contains(EventId(e)) && e.IsChange ? expH : rowH;
        }

        var clip = g.Clip;
        g.SetClip(new RectangleF(tx0 - 6, bodyTop, tw + 12, bodyBottom - bodyTop));
        float y = bodyTop - scroll[Page.ChangeLog];
        var f19 = T.F(19f);
        for (int di = 0; di < days.Count; di++)
        {
            var day = days[di];
            if (di > 0) y += dayGap;
            // date header
            {
                var dr = new RectangleF(tx0, y, tw, dayH);
                float cy = y + dayH / 2;
                var id = "day:" + day.Key.Ticks;
                if (y + dayH > bodyTop && y < bodyBottom)
                {
                    D.Fill(g, dr, Hover(id) ? Color.FromArgb(0x26, 0x2c, 0x34) : T.GroupHeader);
                    D.HLine(g, tx0, tx1, y + dayH - 1, T.GroupLine);
                    var col = collapsedDays.Contains(day.Key);
                    Icons.Draw(g, col ? Ic.ChevronRight : Ic.ChevronDown, tx0 + 23, cy, 19, T.Icon, 1.8f);
                    D.Text(g, day.Key.ToString("MMMM d, yyyy", Inv), T.F(19f, FontStyle.Bold), T.Text, tx0 + 53, cy);
                    if (col) D.Text(g, day.Count() == 1 ? "1 event" : $"{day.Count()} events", T.F(17f), T.Muted, tx0 + 53 + D.W(day.Key.ToString("MMMM d, yyyy", Inv), T.F(19f, FontStyle.Bold)) + 14, cy);
                    var k = day.Key;
                    AddHit(ClipRect(dr, bodyTop, bodyBottom), id, () => { if (!collapsedDays.Remove(k)) collapsedDays.Add(k); Invalidate(); });
                }
                y += dayH;
            }
            if (collapsedDays.Contains(day.Key)) continue;

            foreach (var e in day)
            {
                var eid = EventId(e);
                bool exp = e.IsChange && expandedEvents.Contains(eid);
                float h = exp ? expH : rowH;
                if (y > bodyBottom) { y += h; continue; }
                if (y + h < bodyTop) { y += h; continue; }
                var rr = new RectangleF(tx0, y, tw, h);
                rowRects.Add(rr);
                float cy = y + rowH / 2;
                bool amber = e.Type is EventTypes.New or EventTypes.Missing or EventTypes.Changed;
                var rowId = "ev:" + eid;
                bool hov = Hover(rowId) || (exp && HoverRect(new RectangleF(tx0, y, tw, rowH)) && hoverId == rowId);
                if (exp)
                {
                    D.Fill(g, rr, T.AmberRow);
                    D.Fill(g, new RectangleF(tx0 - 4, y, 4, h - 1), T.Amber, 1.5f);
                }
                else D.Fill(g, rr, hov ? T.RowHover : T.Row);
                D.HLine(g, tx0, tx1, y + h - 1, exp ? T.AmberRowLine : T.RowLine);

                if (e.IsChange && (exp || hov)) Icons.Draw(g, exp ? Ic.ChevronDown : Ic.ChevronRight, tx0 + 29, cy, 19, T.Icon, 1.8f);
                D.Text(g, FmtTime(e.Time), f19, T.Text, tx0 + 72, cy);

                Ic icon; Color ic, tc; bool bold = false;
                switch (e.Type)
                {
                    case EventTypes.New: icon = Ic.Plus; ic = tc = T.Amber; bold = true; break;
                    case EventTypes.Missing: icon = Ic.Minus; ic = tc = T.Amber; bold = true; break;
                    case EventTypes.Changed: icon = Ic.Swap; ic = T.Icon; tc = T.Text; break;
                    case EventTypes.Restored: icon = Ic.Undo; ic = T.Green; tc = T.Text; break;
                    default: icon = Ic.Bookmark; ic = T.Blue; tc = T.Text; break;
                }
                Icons.Draw(g, icon, cEvent + 12, cy, e.Type == EventTypes.New || e.Type == EventTypes.Missing ? 23 : 22, ic, e.Type == EventTypes.New ? 2.2f : 1.8f);
                D.Text(g, e.Type, T.F(19f, bold ? FontStyle.Bold : FontStyle.Regular), tc, cEvent + 34, cy, cComp - cEvent - 40);
                D.Text(g, e.Component, f19, T.Text, cComp + 3, cy, cDet - cComp - 12);
                var det = e.Type == EventTypes.Changed ? (e.Old != null && e.Old.Length + (e.New?.Length ?? 0) <= 16 ? $"{e.Name} {e.Old} → {e.New}" : e.Name) : e.Details;
                D.Text(g, det, f19, T.Text, cDet + 2, cy, tx1 - cDet - 14);

                if (e.IsChange)
                    AddHit(ClipRect(new RectangleF(tx0, y, tw, rowH), bodyTop, bodyBottom), rowId, () => { if (!expandedEvents.Remove(eid)) expandedEvents.Add(eid); Invalidate(); });

                if (exp)
                {
                    var card = new RectangleF(tx0 + 94, y + 41, tx1 - tx0 - 97, 80);
                    D.Box(g, card, T.AmberCard, T.AmberCardBorder, 6);
                    float vx = cEvent + 154;
                    var lf = T.F(17.5f, FontStyle.Bold);
                    var mono = T.Mono(18.5f);
                    float r1 = card.Y + 23, r2 = card.Y + 57;
                    D.Text(g, "Baseline value", lf, T.Text, card.X + 21, r1);
                    D.Text(g, "Current value", lf, T.Text, card.X + 21, r2);
                    if (e.Old == null) D.HLine(g, vx + 1, vx + 13, r1, T.Text, 1.6f); else D.Text(g, e.Old, mono, T.Text2, vx, r1, card.Right - vx - 60);
                    if (e.New == null) D.HLine(g, vx + 1, vx + 13, r2, T.Amber, 1.6f);
                    else
                    {
                        D.Text(g, e.New, mono, T.Amber, vx, r2, card.Right - vx - 60);
                        var w = Math.Min(D.W(e.New, mono), card.Right - vx - 60);
                        var cr = new RectangleF(vx + w + 6, r2 - 15, 30, 30);
                        var cid = "copy:" + eid;
                        if (Hover(cid)) D.Fill(g, cr, Color.FromArgb(40, 255, 255, 255), 5);
                        Icons.Draw(g, Ic.Copy, cr.X + 15, r2, 21, T.Icon, 1.6f);
                        var val = e.New;
                        AddHit(ClipRect(cr, bodyTop, bodyBottom), cid, () => CopyText(val));
                    }
                }
                y += h;
            }
        }
        if (events.Count == 0)
            D.Text(g, S.History.Count == 0 ? "No history yet — changes and saved baselines will appear here" : "No events match these filters", T.F(19f), T.Muted, tx0 + tw / 2, bodyTop + 60, tw, StringAlignment.Center);
        g.Clip = clip;

        // sticky header
        using (var p = D.RoundTop(new RectangleF(tx0 + 0.5f, top + 0.5f, tw - 1, hdrH), 6))
        {
            using var b = new SolidBrush(T.TableHeader); g.FillPath(b, p);
            using var pen = new Pen(T.TableBorder, 1); g.DrawPath(pen, p);
        }
        var hf = T.F(19f, FontStyle.Bold);
        float hcy = top + hdrH / 2 + 0.5f;
        D.Text(g, "Time", hf, T.Text, tx0 + 42, hcy);
        D.Text(g, "Event", hf, T.Text, cEvent, hcy);
        D.Text(g, "Component", hf, T.Text, cComp, hcy);
        D.Text(g, "Details", hf, T.Text, cDet, hcy);

        Scrollbar(g, top, bodyBottom, content + hdrH);
    }

    static RectangleF ClipRect(RectangleF r, float top, float bottom)
    {
        var y0 = Math.Max(r.Y, top); var y1 = Math.Min(r.Bottom, bottom);
        return new RectangleF(r.X, y0, r.Width, Math.Max(0, y1 - y0));
    }

    void ExportLog(string format)
    {
        var mask = S.Settings.MaskExports;
        string M(string v) => mask ? D.Mask(v) : v;
        var ev = FilteredHistory();
        string content = format switch
        {
            "csv" => "Time,Event,Component,Group,Identifier,Baseline value,Current value,Count\r\n" + string.Join("\r\n", ev.Select(e =>
                string.Join(",", new[] { e.Time.ToString("yyyy-MM-dd HH:mm:ss", Inv), e.Type, e.Component, e.Group ?? "", e.Name ?? "", M(e.Old) ?? "", M(e.New) ?? "", e.Type == EventTypes.BaselineSaved ? e.Count.ToString() : "" }.Select(Csv)))),
            "json" => JsonSerializer.Serialize(ev.Select(e => new { time = e.Time, @event = e.Type, component = e.Component, group = e.Group, name = e.Name, baseline = M(e.Old), current = M(e.New), count = e.Count }), new JsonSerializerOptions { WriteIndented = true }),
            _ => LogText(ev, mask)
        };
        SaveExport($"hwid_changelog_{DateTime.Now:yyyyMMdd_HHmmss}", format, content);
    }

    static string LogText(List<HistoryEvent> ev, bool mask)
    {
        string M(string v) => mask ? D.Mask(v) : v;
        var sb = new StringBuilder("HWID Checker — change log\r\n\r\n");
        foreach (var e in ev)
        {
            sb.Append($"{e.Time:yyyy-MM-dd HH:mm:ss}  {e.Type,-15} {e.Component,-12} {e.Details}\r\n");
            if (e.IsChange) sb.Append($"      baseline: {M(e.Old) ?? "-"}\r\n      current:  {M(e.New) ?? "-"}\r\n");
        }
        return sb.ToString();
    }
}
