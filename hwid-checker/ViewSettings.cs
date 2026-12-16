namespace HwidChecker;

public partial class Shell
{
    public Action ClearHistoryRequested;

    void PaintSettings(Graphics g)
    {
        float x0 = X0, x1 = X1;
        D.Text(g, "Settings", T.F(36.5f, FontStyle.Bold), T.Text, 317, 85);
        D.Text(g, "Manage scans, baselines and exports.", T.F(18.5f), T.Text2, 317, 125);
        Button(g, new RectangleF(x1 - 226, 81, 226, 46), "btn:defaults", Ic.Restore, "Restore defaults", () =>
        {
            var d = new AppSettings();
            S.Settings.LiveMonitoring = d.LiveMonitoring; S.Settings.IntervalSeconds = d.IntervalSeconds; S.Settings.ScanOnLaunch = d.ScanOnLaunch;
            S.Settings.HistoryDays = d.HistoryDays; S.Settings.ExportFormat = d.ExportFormat; S.Settings.MaskExports = d.MaskExports;
            S.Settings.AutoLockMinutes = d.AutoLockMinutes;
            SettingsChanged?.Invoke();
            Toast("Defaults restored");
        }, false, 35, 67);

        float top = 173, bottom = LH - StatusH - 8;
        var clip = g.Clip;
        g.SetClip(new RectangleF(x0 - 4, top, x1 - x0 + 8, bottom - top));
        float y = top - scroll[Page.Settings];
        var f19 = T.F(19f);

        void Section(Ic icon, string title)
        {
            var r = new RectangleF(x0, y, x1 - x0, 43);
            D.Fill(g, r, T.SectionHeader, 6);
            Icons.Draw(g, icon, x0 + 35, y + 21.5f, 25, T.Icon, 1.7f);
            D.Text(g, title, T.F(19.5f, FontStyle.Bold), T.Text, x0 + 73, y + 21.5f);
            y += 43;
        }
        float rowH = 56;
        float RowStart(string label, float h = 0, string desc = null)
        {
            if (h <= 0) h = rowH;
            float cy = y + h / 2;
            if (desc == null) D.Text(g, label, f19, T.Text, x0 + 26, cy);
            else
            {
                D.Text(g, label, f19, T.Text, x0 + 26, y + 22);
                D.Text(g, desc, T.F(16.5f), T.Muted, x0 + 26, y + 48);
            }
            D.HLine(g, x0, x1, y + h - 1, T.RowLine);
            y += h;
            return cy;
        }
        void ToggleRow(string label, string id, bool value, Action<bool> set, string desc = null, float h = 0)
        {
            float cy = RowStart(label, h, desc);
            var r = new RectangleF(x1 - 29 - 54, cy - 14, 54, 28);
            D.Toggle(g, r, value, Hover(id));
            AddHit(ClipRect(new RectangleF(r.X - 6, r.Y - 6, r.Width + 12, r.Height + 12), top, bottom), id, () => { set(!value); SettingsChanged?.Invoke(); });
        }
        void DropRow(string label, string id, string text, string[] options, int sel, Action<int> pick)
        {
            float cy = RowStart(label);
            var r = new RectangleF(x1 - 25 - 180, cy - 18, 180, 36);
            DrawDropdown(g, r, text, id, 18.5f, T.InputBg);
            AddHit(ClipRect(r, top, bottom), id, () => OpenPopup(id, r, options, sel, i => { pick(i); SettingsChanged?.Invoke(); }, 0));
        }

        var st = S.Settings;
        Section(Ic.Pulse, "Monitoring");
        ToggleRow("Live monitoring", "set:live", st.LiveMonitoring, v => st.LiveMonitoring = v);
        DropRow("Scan interval", "set:interval", AppSettings.IntervalLong(st.IntervalSeconds), AppSettings.Intervals.Select(AppSettings.IntervalLong).ToArray(),
            Array.IndexOf(AppSettings.Intervals, st.IntervalSeconds), i => st.IntervalSeconds = AppSettings.Intervals[i]);
        ToggleRow("Scan on launch", "set:launch", st.ScanOnLaunch, v => st.ScanOnLaunch = v);

        y += 37;
        rowH = 58;
        Section(Ic.Database, "Baseline & history");
        {
            float cy = RowStart("Current baseline");
            var mr = new RectangleF(x1 - 25 - 106, cy - 18, 106, 36);
            var bt = S.Baseline == null ? "No baseline yet" : S.Baseline.Saved.ToString("MMM d, yyyy, h:mm tt", Inv);
            D.Text(g, bt, f19, T.Text, mr.X - 47, cy, 500, StringAlignment.Far);
            var hov = Hover("set:manage") || popup?.Id == "set:manage";
            D.Box(g, mr, hov ? T.BtnBgHover : T.BtnBg, T.BtnBorder, 6);
            D.Text(g, "Manage", T.F(18.5f), T.Text, mr.X + mr.Width / 2, cy, mr.Width, StringAlignment.Center);
            var opts = new[] { "Save current scan as baseline", "Open data folder", "Clear change history" };
            AddHit(ClipRect(mr, top, bottom), "set:manage", () => OpenPopup("set:manage", mr, opts, -1, i =>
            {
                if (i == 0) BaselineRequested?.Invoke();
                else if (i == 1) OpenDataFolder();
                else ClearHistoryRequested?.Invoke();
            }, 300, true));
        }
        DropRow("Keep change history", "set:history", AppSettings.HistoryLabel(st.HistoryDays), AppSettings.HistoryOptions.Select(AppSettings.HistoryLabel).ToArray(),
            Array.IndexOf(AppSettings.HistoryOptions, st.HistoryDays), i => st.HistoryDays = AppSettings.HistoryOptions[i]);

        y += 35;
        rowH = 57;
        Section(Ic.Upload, "Export");
        DropRow("Default format", "set:format", AppSettings.FormatLabel(st.ExportFormat), AppSettings.Formats.Select(AppSettings.FormatLabel).ToArray(),
            Array.IndexOf(AppSettings.Formats, st.ExportFormat), i => st.ExportFormat = AppSettings.Formats[i]);
        ToggleRow("Mask identifiers in exports", "set:mask", st.MaskExports, v => st.MaskExports = v, "Show only the last four characters of sensitive values.", 70);

        y += 35;
        rowH = 57;
        Section(Ic.Shield, "Account & security");
        {
            float cy = RowStart("Signed in as");
            var br = new RectangleF(x1 - 25 - 120, cy - 18, 120, 36);
            D.Text(g, Auth.Current?.Username ?? "—", T.F(19f, FontStyle.Bold), T.Text, br.X - 22, cy, 500, StringAlignment.Far);
            SmallButton(g, br, "set:signout", "Sign out", () => { Auth.SignOut(); SignedOut?.Invoke(); ShowAuth(AuthMode.Login, null, "You've been signed out."); });
        }
        {
            float cy = RowStart("Password", 0, null);
            var br = new RectangleF(x1 - 25 - 190, cy - 18, 190, 36);
            SmallButton(g, br, "set:changepw", "Change password", () => ShowAuth(AuthMode.Change));
        }
        ToggleRow("Keep me signed in on this PC", "set:remember", Auth.IsRemembered, v => { if (v) Auth.Remember(); else Auth.Forget(); },
            "Encrypted for your Windows user. Turn off to sign in every launch.", 70);
        DropRow("Lock when idle", "set:autolock", AppSettings.AutoLockLabel(st.AutoLockMinutes), AppSettings.AutoLockOptions.Select(AppSettings.AutoLockLabel).ToArray(),
            Array.IndexOf(AppSettings.AutoLockOptions, st.AutoLockMinutes), i => st.AutoLockMinutes = AppSettings.AutoLockOptions[i]);
        {
            float cy = RowStart("Lock now");
            var br = new RectangleF(x1 - 25 - 120, cy - 18, 120, 36);
            SmallButton(g, br, "set:lock", "Lock", () => Lock());
        }

        float content = y + scroll[Page.Settings] - top;
        g.Clip = clip;
        Scrollbar(g, top, bottom, content);

        // footer status (only when it doesn't overlap the scrolled content)
        if (content > bottom - top - 60) return;
        float fy = LH - 110;
        var ft = "Changes saved";
        var ff = T.F(18f);
        float fw = D.W(ft, ff);
        D.Text(g, ft, ff, T.Muted, x1 - 9 - fw, fy);
        Icons.Draw(g, Ic.Check, x1 - 9 - fw - 22, fy, 19, T.Muted, 1.8f);
    }

    void SmallButton(Graphics g, RectangleF r, string id, string text, Action click)
    {
        var hov = Hover(id);
        D.Box(g, r, hov ? T.BtnBgHover : T.BtnBg, T.BtnBorder, 6);
        D.Text(g, text, T.F(18.5f), T.Text, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width, StringAlignment.Center);
        AddHit(ClipRect(r, 173, LH - StatusH - 8), id, click);
    }

    void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(Store.Dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Store.Dir) { UseShellExecute = true });
        }
        catch { Toast("Could not open folder"); }
    }
}
