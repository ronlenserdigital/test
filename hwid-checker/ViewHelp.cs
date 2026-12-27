using System.Runtime.InteropServices;
using System.Text;

namespace HwidChecker;

public partial class Shell
{
    readonly HashSet<int> faqOpen = new() { 0 };

    static readonly (string q, string a)[] Faq =
    {
        ("What is a baseline?",
         "A baseline is a saved snapshot of your hardware IDs. Every scan compares your PC to that snapshot, so you can see if anything changed."),
        ("What do New, Changed and Removed mean?",
         "Changed: this ID was in your snapshot, but its value is different now. The part that changed is highlighted.\n" +
         "New: this ID wasn't in your snapshot. This usually happens when you plug in a new drive or network adapter.\n" +
         "Removed: this ID was in your snapshot, but your PC doesn't report it anymore."),
        ("Why is an identifier unavailable?",
         "Some PCs don't share every ID. Many manufacturers leave some serial numbers blank, and virtual machines hide a few of them. This is normal. " +
         "If a blank ID suddenly gets a value, HWID Checker will let you know."),
        ("How do I share a report safely?",
         "Go to Settings, then Privacy, and turn on Mask identifiers in exports. Then click Export. Your report will only show the last four characters of each ID.\n" +
         "If you need help from support, send the diagnostic summary below instead. It never includes your IDs or personal info."),
        ("How does live monitoring work?",
         "While live monitoring is on, HWID Checker checks your hardware every few seconds. You choose how often at the bottom of the window. " +
         "If something changes, it's saved in the Change log and you can get a desktop notification. It keeps checking even when the app is locked or in the system tray."),
        ("When should I save a new baseline?",
         "Save a new baseline after you change hardware on purpose, like installing a new drive or reinstalling Windows. " +
         "Look over the highlighted changes first, then click Save baseline. Your old snapshot is kept as a backup."),
        ("How do I check or change TPM 2.0 and Secure Boot?",
         "Click Security in the sidebar. It shows whether TPM 2.0 and Secure Boot are on. " +
         "To change them, click Turn on or off. Windows doesn't let apps flip these switches, so HWID Checker restarts your PC into its firmware settings and shows you what to change."),
        ("What can I turn on or off on the Security page?",
         "Memory integrity, virtualization-based security, the Hyper-V hypervisor, test signing mode and Windows Firewall. " +
         "Most of these need a restart, and the page tells you when. You can also pause BitLocker for one restart and see your BitLocker recovery key."),
        ("What does the Cleaner do?",
         "It clears out games. Pick a game and click Scan to see its caches, logs and crash files, and anything left after you uninstall it. " +
         "You choose what to remove. Saves and settings are listed on their own and are never ticked for you. " +
         "Everything goes to a backup first. Click Backups to restore it, or delete the backup to free the space."),
        ("Why isn't my game in the Cleaner?",
         "The Cleaner finds games from Steam, Epic, GOG, Ubisoft, EA, Battle.net, Riot, Rockstar and similar launchers. " +
         "Games from the Microsoft Store and Xbox app aren't listed, because Windows cleans those up itself."),
        ("How do updates work?",
         "HWID Checker updates itself. When a new version comes out, it downloads in the background and installs the next time you open the app. " +
         "You can also click Restart to update at the top of the window. Every update is checked to make sure it's genuine before it installs."),
        ("Where is my information stored?",
         "Everything stays on your PC. Your snapshot, history, settings and login are saved in your Windows user folder. " +
         "Passwords are scrambled so nobody can read them. HWID Checker never uploads your hardware info."),
    };

    static readonly string[] Troubleshooting =
    {
        "Some values say Unavailable: close HWID Checker and open it again, then click Yes when Windows asks for permission. Some PCs simply don't share every value, and that's okay.",
        "Scans feel slow: go to Settings, then Monitoring, and pick a longer scan interval.",
        "Everything shows as New after an update: check that the values look right, then click Save baseline.",
        "A network adapter keeps appearing and disappearing: VPN apps and virtual machine software add and remove network adapters. This is normal.",
        "Forgot your password: on the sign in screen, click Forgot password? and enter the recovery code you saved when you signed up.",
        "Need help from support: click Copy summary on this page and paste it into your message. It doesn't include your IDs or personal info.",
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
            D.Text(g, $"No answers match \"{q}\". Try a different word.", T.F(19f), T.Muted, x0 + 25, y + 30);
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
        SupportRow("Troubleshooting guide", "Quick fixes for the most common problems.", "Open guide", Ic.Book, "help:guide", ShowTroubleshooting);
        if (AppInfo.SupportUrl.Length > 0)
        {
            SupportRow("Report a bug", "Tell us what went wrong. Include the diagnostic summary.", "Report a bug", Ic.Bug, "help:bug", () => OpenUrl(AppInfo.SupportUrl));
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
        var hf = T.F(17.5f, FontStyle.Bold);
        ShowModal("Troubleshooting guide", Ic.Book, (g, x, y, w) =>
        {
            float y0 = y;
            foreach (var t in Troubleshooting)
            {
                int i = t.IndexOf(": ");
                var problem = i > 0 ? t[..i] : t;
                var fix = i > 0 ? char.ToUpper(t[i + 2]) + t[(i + 3)..] : "";
                foreach (var l in D.Wrap(problem, hf, w)) { D.Text(g, l, hf, T.Text, x, y + 12, w); y += 25; }
                foreach (var l in D.Wrap(fix, f, w)) { D.Text(g, l, f, T.Text2, x, y + 12, w); y += 25; }
                y += 12;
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
