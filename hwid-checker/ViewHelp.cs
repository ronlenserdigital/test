using System.Runtime.InteropServices;
using System.Text;

namespace HwidChecker;

public partial class Shell
{
    readonly HashSet<int> faqOpen = new() { 0 };

    static readonly (string q, string a)[] Faq =
    {
        ("What is a baseline?",
         "A baseline is a saved snapshot of your hardware identifiers. Each scan compares your current values with that snapshot."),
        ("What do New, Changed and Removed mean?",
         "Changed — the identifier is in the baseline but its value is different now. The differing characters are highlighted.\n" +
         "New — the identifier wasn't in the baseline, for example a newly connected drive or network adapter.\n" +
         "Removed — the identifier was in the baseline but is no longer reported."),
        ("Why is an identifier unavailable?",
         "Not every PC exposes every value. Manufacturers often leave fields such as chassis or product serials blank, virtual machines hide some of them, " +
         "and TPM details need administrator rights. Unavailable values are still compared, so a value that suddenly appears is flagged."),
        ("How do I share a report safely?",
         "Use Export (Ctrl+E) with “Mask identifiers in exports” turned on in Settings › Privacy. Masked reports show only the last four characters of each value.\n" +
         "For support requests, copy the diagnostic summary below — it never includes identifiers or personal information."),
        ("How does live monitoring work?",
         "While live monitoring is on, HWID Checker re-reads every identifier at the interval you choose and compares it with the baseline. " +
         "Each change is recorded once in the Change log and, if enabled, shown as a desktop notification. Monitoring continues while the app is locked or in the system tray."),
        ("When should I save a new baseline?",
         "After you intentionally change hardware or reinstall Windows. Review the highlighted changes first, then choose Save baseline (Ctrl+S). " +
         "The previous baseline is kept as a backup file."),
        ("Where is my information stored?",
         "Everything stays on this PC in your local application data folder: the baseline, change history, settings and local accounts. " +
         "Passwords are stored only as salted PBKDF2 hashes. HWID Checker doesn't upload anything."),
    };

    static readonly string[] Troubleshooting =
    {
        "Values show as “Unavailable”: HWID Checker asks for administrator rights at launch; accept the prompt. Also make sure the Windows Management Instrumentation service is running.",
        "A scan takes a long time: choose a longer scan interval in Settings › Monitoring. TPM and graphics details are the slowest to read.",
        "Everything shows as New after an update: confirm the values look right, then save a new baseline.",
        "A network adapter keeps appearing and disappearing: VPN and virtualisation software create temporary adapters. This is expected.",
        "Forgot your password: choose “Forgot password?” on the sign-in screen and enter your recovery code.",
        "Contacting support: use “Copy summary” on this page. It excludes hardware identifiers, fingerprints and personal details.",
    };

    void PaintHelp(Graphics g)
    {
        float x0 = X0 + 2, x1 = X1;
        D.Text(g, "Help & support", T.F(36.5f, FontStyle.Bold), T.Text, 317, 85);
        D.Text(g, "Learn how comparisons work and troubleshoot scans.", T.F(19f), T.Text2, 318, 127, x1 - 318);

        // search
        var sr = new RectangleF(x0, 162, x1 - x0, 44);
        float scy = sr.Y + sr.Height / 2;
        D.Box(g, sr, T.InputBg, helpSearch.Focused ? T.InputBorderFocus : D.Mix(T.InputBorder, T.P.InputBorderHover, H("search:help")), 7);
        Icons.Draw(g, Ic.Search, x0 + 27, scy, 23, T.Text2, 1.8f);
        AddHit(sr, "search:help", () => ShowInput(helpSearch), false).Focusable = true;
        if (helpSearch.Text.Length == 0 && !helpSearch.Visible) D.Text(g, "Search help", T.F(19f), T.Muted, x0 + 53, scy);
        helpSearchRect = new RectangleF(x0 + 53, sr.Y, sr.Width - 70, sr.Height);
        var q = helpSearch.Text.Trim();

        float top = 222, bottom = LH - StatusH - 8;
        var clip = g.Clip;
        g.SetClip(new RectangleF(x0 - 4, top, x1 - x0 + 8, bottom - top));
        float y = top + 15 - scroll[Page.Help];

        void Section(Ic icon, string title)
        {
            var r = new RectangleF(x0, y, x1 - x0, 47);
            D.Fill(g, r, T.P.HelpHeader, 6);
            Icons.Draw(g, icon, x0 + 39, y + 23.5f, 27, T.Icon, 1.7f);
            D.Text(g, title, T.F(23.75f, FontStyle.Bold), T.Text, x0 + 75, y + 23.5f);
            y += 47;
        }

        // ---------------- common questions
        Section(Ic.Book, "Common questions");
        var qf = T.F(21.25f, FontStyle.Bold);
        var af = T.F(19.5f);
        float ansW = Math.Min(820, x1 - x0 - 140);
        int shown = 0;
        for (int i = 0; i < Faq.Length; i++)
        {
            var (question, answer) = Faq[i];
            bool match = q.Length == 0 || question.Contains(q, StringComparison.OrdinalIgnoreCase) || answer.Contains(q, StringComparison.OrdinalIgnoreCase);
            if (!match) continue;
            shown++;
            bool open = faqOpen.Contains(i) || q.Length > 0;
            var lines = open ? D.Wrap(answer, af, ansW) : new List<string>();
            float h = open ? 59 + lines.Count * 26 + 4 : 49;
            var r = new RectangleF(x0, y, x1 - x0, h);
            var id = "faq:" + i;
            float hv = H(id);
            if (hv > 0) D.Fill(g, new RectangleF(x0, y, x1 - x0, open ? 49 : h - 1), D.Alpha(T.RowHover, (int)(255 * hv)));
            float qcy = open ? y + 30 : y + h / 2;
            D.Text(g, question, qf, T.Text, x0 + 25, qcy, x1 - x0 - 100);
            Icons.Draw(g, Ic.ChevronDown, x1 - 32, qcy, 22, T.Icon, 1.8f, open ? 180 : 0);
            float ly = y + 59;
            foreach (var l in lines) { D.Text(g, l, af, T.Text2, x0 + 25, ly); ly += 26; }
            D.HLine(g, x0, x1, y + h - 1, T.RowLine);
            int idx = i;
            if (q.Length == 0) AddHit(ClipRect(new RectangleF(x0, y, x1 - x0, open ? 49 : h), top, bottom), id, () => { if (!faqOpen.Remove(idx)) faqOpen.Add(idx); Invalidate(); }).Radius = 2;
            y += h;
        }
        if (shown == 0)
        {
            D.Text(g, $"No answers match “{q}”.", T.F(19f), T.Muted, x0 + 25, y + 30);
            y += 60;
        }

        // ---------------- support
        y += 35;
        Section(Ic.Lifebuoy, "Support");
        void SupportRow(string title, string desc, string btnText, Ic btnIcon, string id, Action act)
        {
            float h = 86;
            D.Text(g, title, T.F(21f, FontStyle.Bold), T.Text, x0 + 25, y + 31, x1 - x0 - 260);
            D.Text(g, desc, T.F(18.5f), T.Text2, x0 + 25, y + 57, x1 - x0 - 280);
            float bw = Math.Max(170, D.W(btnText, T.F(19f)) + 72);
            var br = new RectangleF(x1 - 11 - bw, y + 21, bw, 41);
            Button(g, ClipRect(br, top, bottom).Height < 41 ? br : br, id, btnIcon, btnText, act, false, 30, 56, false, 19f);
            D.HLine(g, x0, x1, y + h - 1, T.RowLine);
            y += h;
        }
        SupportRow("Diagnostic summary", "Includes the app version and scan errors. Excludes hardware identifiers.", "Copy summary", Ic.Copy, "help:diag",
            () => CopyText(DiagnosticSummary(), "Diagnostic summary copied", null, false));
        SupportRow("Troubleshooting guide", "Fixes for unavailable values, slow scans and sign-in problems.", "Open guide", Ic.Book, "help:guide", ShowTroubleshooting);
        if (AppInfo.SupportUrl.Length > 0)
        {
            SupportRow("Report a bug", "Tell us what went wrong. Attach the diagnostic summary.", "Report a bug", Ic.Bug, "help:bug", () => OpenUrl(AppInfo.SupportUrl));
            SupportRow("Request a feature", "Suggest an improvement for a future version.", "Request a feature", Ic.Bulb, "help:feature", () => OpenUrl(AppInfo.SupportUrl));
        }

        // ---------------- about
        y += 35;
        D.HLine(g, x0, x1, y, T.RowLine);
        float ay = y + 56;
        Icons.Logo(g, x0 + 42, ay, 64, 2.6f);
        D.Text(g, AppInfo.Name, T.F(26.5f, FontStyle.Bold), T.Text, x0 + 102, ay - 13);
        var meta = $"Version {AppInfo.Version}   ·   Build {AppInfo.Build}   ·   {AppInfo.Platform}";
        D.Text(g, meta, T.F(19.25f), T.Text2, x0 + 102, ay + 19, x1 - x0 - 330);
        float aboutH = 112;
        if (AppInfo.Copyright != null) { D.Text(g, AppInfo.Copyright, T.F(17f), T.Muted, x0 + 102, ay + 47); aboutH += 22; }
        var rnf = T.F(19.75f);
        float rnw = D.W("Release notes", rnf);
        var rr = new RectangleF(x1 - 20 - 26 - rnw - 10, ay - 20, rnw + 46, 40);
        float rh = H("help:notes");
        if (rh > 0) D.Fill(g, rr, D.Alpha(T.BtnBgHover, (int)(255 * rh)), 6);
        D.Text(g, "Release notes", rnf, T.Text, rr.X + 10, ay);
        Icons.Draw(g, Ic.ChevronRight, x1 - 20, ay, 20, T.Icon, 1.8f);
        AddHit(ClipRect(rr, top, bottom), "help:notes", ShowReleaseNotes).Radius = 6;
        y += aboutH;

        float content = y + scroll[Page.Help] - top + 10;
        g.Clip = clip;
        Scrollbar(g, top, bottom, content);
    }

    void ShowTroubleshooting()
    {
        var f = T.F(17.5f);
        ShowModal("Troubleshooting guide", Ic.Book, (g, x, y, w) =>
        {
            float y0 = y;
            foreach (var t in Troubleshooting)
            {
                var lines = D.Wrap(t, f, w - 22);
                using (var b = new SolidBrush(T.P.Cyan)) g.FillEllipse(b, x + 2, y + 9, 6, 6);
                foreach (var l in lines) { D.Text(g, l, f, T.Text2, x + 20, y + 12, w - 22); y += 25; }
                y += 10;
            }
            return y - y0;
        }, 680, new ModalButton { Text = "Done", Primary = true });
    }

    void ShowReleaseNotes()
    {
        var f = T.F(17.5f);
        ShowModal("Release notes", Ic.Info, (g, x, y, w) =>
        {
            float y0 = y;
            foreach (var (version, date, notes) in AppInfo.ReleaseNotes)
            {
                D.Text(g, $"Version {version}", T.F(18.5f, FontStyle.Bold), T.Text, x, y + 12);
                D.Text(g, date, T.F(16.5f), T.Muted, x + D.W($"Version {version}", T.F(18.5f, FontStyle.Bold)) + 12, y + 12);
                y += 34;
                foreach (var n in notes)
                {
                    var lines = D.Wrap(n, f, w - 22);
                    using (var b = new SolidBrush(T.Muted)) g.FillEllipse(b, x + 3, y + 10, 5, 5);
                    foreach (var l in lines) { D.Text(g, l, f, T.Text2, x + 20, y + 12, w - 22); y += 25; }
                    y += 4;
                }
                y += 10;
            }
            return y - y0;
        }, 680, new ModalButton { Text = "Close", Primary = true });
    }

    void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { Toast("Couldn't open the link"); }
    }

    /// <summary>
    /// Privacy-safe support summary: app/OS/runtime versions, settings and scan health.
    /// Never includes identifiers, fingerprints, account names, machine names or file paths.
    /// </summary>
    internal string DiagnosticSummary()
    {
        var s = S.Settings;
        var sb = new StringBuilder();
        sb.AppendLine($"{AppInfo.Name} {AppInfo.Version} (build {AppInfo.Build}, {AppInfo.Arch})");
        sb.AppendLine($"OS: Windows {Environment.OSVersion.Version}  ·  {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Display scale: {Math.Round(DeviceDpi / 96f * 100)}%  ·  UI zoom: {Math.Round(Z * 100)}%  ·  Theme: {s.Theme}  ·  Density: {s.Density}");
        sb.AppendLine($"Monitoring: {(s.LiveMonitoring ? $"on, every {s.IntervalSeconds}s" : "off")}  ·  Notifications: {(s.Notifications ? "on" : "off")}  ·  Tray: {(s.MinimizeToTray ? "on" : "off")}");
        sb.AppendLine($"Identifiers: {S.Rows.Count} ({S.ChangeCount} changed vs baseline, {S.Rows.Count(r => r.Current == "(empty)")} unavailable)");
        sb.AppendLine($"Baseline: {(S.Baseline == null ? "none" : "saved")}  ·  History entries: {S.History.Count}");
        sb.AppendLine($"Last scan: {(S.LastScanMs > 0 ? $"{S.LastScanMs} ms" : "n/a")}");
        if (S.ScanErrors.Count == 0) sb.AppendLine("Scan errors: none");
        else
        {
            sb.AppendLine($"Scan errors ({S.ScanErrors.Count}):");
            foreach (var e in S.ScanErrors.Take(20)) sb.AppendLine("  - " + e);
        }
        return sb.ToString();
    }
}
