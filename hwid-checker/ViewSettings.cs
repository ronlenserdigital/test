namespace HwidChecker;

public partial class Shell
{
    void PaintSettings(Graphics g)
    {
        float x0 = X0, x1 = X1;
        D.Text(g, "Settings", T.F(36.5f, FontStyle.Bold), T.Text, 317, 85);
        D.Text(g, "Manage your account, scans, appearance and privacy.", T.F(18.5f), T.Text2, 317, 125, x1 - 560);
        Button(g, new RectangleF(x1 - 226, 81, 226, 46), "btn:defaults", Ic.Restore, "Restore defaults", () =>
            Confirm("Restore default settings?", "General, monitoring, appearance and privacy options return to their defaults. Your account, baseline and history are not affected.",
                "Restore defaults", () =>
                {
                    var d = new AppSettings();
                    var cur = S.Settings;
                    // keep window placement and column widths
                    d.WindowX = cur.WindowX; d.WindowY = cur.WindowY; d.WindowW = cur.WindowW; d.WindowH = cur.WindowH; d.WindowMaximized = cur.WindowMaximized;
                    foreach (var p in typeof(AppSettings).GetProperties()) p.SetValue(cur, p.GetValue(d));
                    SettingsChanged?.Invoke();
                    Toast("Defaults restored");
                }, false, Ic.Restore), false, 35, 67);

        float top = 160, bottom = LH - StatusH - 8;
        var clip = g.Clip;
        g.SetClip(new RectangleF(x0 - 4, top, x1 - x0 + 8, bottom - top));
        float y = top + 13 - scroll[Page.Settings];
        var f19 = T.F(18.5f);
        const float rowH = 52;

        void Section(Ic icon, string title)
        {
            var r = new RectangleF(x0, y, x1 - x0, 43);
            D.Fill(g, r, T.SectionHeader, 6);
            Icons.Draw(g, icon, x0 + 35, y + 21.5f, 24, T.Icon, 1.7f);
            D.Text(g, title, T.F(19.5f, FontStyle.Bold), T.Text, x0 + 73, y + 21.5f);
            y += 43;
        }
        float Row(string label, string desc = null)
        {
            float h = desc == null ? rowH : 66;
            float cy = y + h / 2;
            if (desc == null) D.Text(g, label, f19, T.Text, x0 + 26, cy, x1 - x0 - 460);
            else
            {
                D.Text(g, label, f19, T.Text, x0 + 26, y + 21, x1 - x0 - 460);
                D.Text(g, desc, T.F(16f), T.Muted, x0 + 26, y + 45, x1 - x0 - 460);
            }
            D.HLine(g, x0, x1, y + h - 1, T.RowLine);
            y += h;
            return cy;
        }
        void ToggleRow(string label, string id, bool value, Action<bool> set, string desc = null)
        {
            float cy = Row(label, desc);
            var r = new RectangleF(x1 - 29 - 54, cy - 14, 54, 28);
            D.Toggle(g, r, value, H(id));
            var h = AddHit(ClipRect(new RectangleF(r.X - 6, r.Y - 6, r.Width + 12, r.Height + 12), top, bottom), id, () => { set(!value); SettingsChanged?.Invoke(); });
            h.Radius = 18;
        }
        void DropRow(string label, string id, string text, string[] options, int sel, Action<int> pick, string desc = null)
        {
            float cy = Row(label, desc);
            var r = new RectangleF(x1 - 25 - 220, cy - 18, 220, 36);
            DrawDropdown(g, r, text, id, 18f, T.InputBg);
            AddHit(ClipRect(r, top, bottom), id, () => OpenPopup(id, r, options, sel, i => { pick(i); SettingsChanged?.Invoke(); }, 0)).Radius = 6;
        }
        RectangleF Right(float cy, float w) => new(x1 - 25 - w, cy - 18, w, 36);

        var st = S.Settings;
        var u = Auth.Current;

        // ---------------- Account & security
        Section(Ic.Shield, "Account & security");
        {
            float cy = y + 33;
            Icons.Draw(g, Ic.User, x0 + 40, cy, 26, T.Icon, 1.7f);
            D.Text(g, u?.Username ?? "Not signed in", T.F(19f, FontStyle.Bold), T.Text, x0 + 66, cy - 11);
            D.Text(g, u == null ? "" : "Local account" + (u.Created > DateTime.MinValue ? $" · created {u.Created.ToString("MMM d, yyyy", Inv)}" : "") + (u.LastLogin.HasValue ? $" · last sign-in {u.LastLogin.Value.ToString("MMM d, h:mm tt", Inv)}" : ""), T.F(16f), T.Muted, x0 + 66, cy + 12, x1 - x0 - 300);
            SmallButton(g, Right(cy, 120), "set:signout", "Sign out", () =>
                Confirm("Sign out?", "You'll need your password to open HWID Checker again. Monitoring continues in the background.", "Sign out", () =>
                {
                    Auth.SignOut(); SignedOut?.Invoke(); ShowAuth(AuthMode.Login, null, "You've been signed out.");
                }, false, Ic.Lock));
            D.HLine(g, x0, x1, y + 65, T.RowLine);
            y += 66;
        }
        {
            float cy = Row("Password");
            SmallButton(g, Right(cy, 190), "set:changepw", "Change password", () => ShowAuth(AuthMode.Change));
        }
        ToggleRow("Remember sign-in on this PC", "set:remember", Auth.IsRemembered, v => { if (v) Auth.Remember(); else Auth.Forget(); },
            "Encrypted for your Windows user. Turn off to sign in at every launch.");
        {
            float cy = Row("Lock automatically when idle");
            var r = Right(cy, 220);
            DrawDropdown(g, r, AppSettings.AutoLockLabel(st.AutoLockMinutes), "set:autolock", 18f, T.InputBg);
            AddHit(ClipRect(r, top, bottom), "set:autolock", () => OpenPopup("set:autolock", r, AppSettings.AutoLockOptions.Select(AppSettings.AutoLockLabel).ToArray(),
                Array.IndexOf(AppSettings.AutoLockOptions, st.AutoLockMinutes), i => { st.AutoLockMinutes = AppSettings.AutoLockOptions[i]; SettingsChanged?.Invoke(); })).Radius = 6;
            SmallButton(g, new RectangleF(r.X - 12 - 110, r.Y, 110, 36), "set:lock", "Lock now", () => Lock());
        }
        {
            float cy = Row("Account recovery", "Create a new recovery code. Your current code stops working.");
            SmallButton(g, Right(cy, 220), "set:recovery", "New recovery code", () => ShowAuth(AuthMode.NewRecovery));
        }

        // ---------------- General
        y += 30;
        Section(Ic.Sliders, "General");
        ToggleRow("Launch with Windows", "set:startup", st.LaunchWithWindows, v => st.LaunchWithWindows = v, "Starts at sign-in, minimised. Uses a scheduled task because the app needs administrator rights.");
        ToggleRow("Minimize to system tray", "set:tray", st.MinimizeToTray, v => st.MinimizeToTray = v, "Minimising hides the window; monitoring keeps running.");
        ToggleRow("Scan on launch", "set:launch", st.ScanOnLaunch, v => st.ScanOnLaunch = v);
        ToggleRow("Remember window size and position", "set:window", st.RememberWindow, v => st.RememberWindow = v);
        {
            float cy = Row($"Updates · version {AppInfo.Version}", UpdateStatusText());
            var r = Right(cy, 190);
            switch (Updater.State)
            {
                case UpdateState.Available:
                case UpdateState.Ready:
                    SmallButton(g, r, "set:upd", Updater.State == UpdateState.Ready ? "Restart to update" : "View update", ShowUpdateDialog); break;
                case UpdateState.Disabled:
                    break;
                default:
                    SmallButton(g, r, "set:upd", Updater.State is UpdateState.Checking or UpdateState.Downloading ? "Checking…" : "Check now",
                        () => { if (Updater.State is not (UpdateState.Checking or UpdateState.Downloading)) UpdateCheckRequested?.Invoke(); });
                    break;
            }
        }
        ToggleRow("Download updates automatically", "set:autoupd", st.AutoUpdate, v => st.AutoUpdate = v,
            "Updates are verified, then installed the next time HWID Checker starts.");

        // ---------------- Monitoring
        y += 30;
        Section(Ic.Pulse, "Monitoring");
        ToggleRow("Live monitoring", "set:live", st.LiveMonitoring, v => st.LiveMonitoring = v);
        DropRow("Scan interval", "set:interval", AppSettings.IntervalLong(st.IntervalSeconds), AppSettings.Intervals.Select(AppSettings.IntervalLong).ToArray(),
            Array.IndexOf(AppSettings.Intervals, st.IntervalSeconds), i => st.IntervalSeconds = AppSettings.Intervals[i]);
        ToggleRow("Desktop notifications", "set:notify", st.Notifications, v => st.Notifications = v, "Notify when an identifier changes, appears or is removed.");
        DropRow("Keep change history", "set:history", AppSettings.HistoryLabel(st.HistoryDays), AppSettings.HistoryOptions.Select(AppSettings.HistoryLabel).ToArray(),
            Array.IndexOf(AppSettings.HistoryOptions, st.HistoryDays), i => st.HistoryDays = AppSettings.HistoryOptions[i]);
        {
            float cy = Row("Baseline");
            var mr = Right(cy, 120);
            var bt = S.Baseline == null ? "No baseline yet" : "Saved " + S.Baseline.Saved.ToString("MMM d, yyyy, h:mm tt", Inv);
            D.Text(g, bt, f19, T.Text2, mr.X - 20, cy, 500, StringAlignment.Far);
            var opts = new[] { "Save current scan as baseline", "Open data folder" };
            SmallButton(g, mr, "set:manage", "Manage", () => OpenPopup("set:manage", mr, opts, -1, i =>
            {
                if (i == 0) BaselineRequested?.Invoke(); else OpenDataFolder();
            }, 300, true));
        }

        // ---------------- Appearance
        y += 30;
        Section(Ic.Palette, "Appearance");
        DropRow("Theme", "set:theme", AppSettings.ThemeLabel(st.Theme), AppSettings.Themes.Select(AppSettings.ThemeLabel).ToArray(),
            Array.IndexOf(AppSettings.Themes, st.Theme), i => st.Theme = AppSettings.Themes[i]);
        DropRow("Table density", "set:density", AppSettings.DensityLabel(st.Density), AppSettings.Densities.Select(AppSettings.DensityLabel).ToArray(),
            Array.IndexOf(AppSettings.Densities, st.Density), i => st.Density = AppSettings.Densities[i]);
        DropRow("Interface scaling", "set:scale", AppSettings.ScaleLabel(st.Scale), AppSettings.Scales.Select(AppSettings.ScaleLabel).ToArray(),
            Array.IndexOf(AppSettings.Scales, st.Scale), i => st.Scale = AppSettings.Scales[i], "Automatic follows your Windows display scaling.");
        ToggleRow("Reduce motion", "set:motion", st.ReducedMotion, v => st.ReducedMotion = v, "Turns off hover fades and the scanning animation.");

        // ---------------- Privacy
        y += 30;
        Section(Ic.Eye, "Privacy");
        ToggleRow("Mask identifiers on screen", "set:maskscreen", st.MaskOnScreen, v => st.MaskOnScreen = v, "Shows only the last four characters. Copying still copies the full value.");
        ToggleRow("Mask identifiers in exports", "set:mask", st.MaskExports, v => st.MaskExports = v, "Exported reports show only the last four characters of each value.");
        DropRow("Default export format", "set:format", AppSettings.FormatLabel(st.ExportFormat), AppSettings.Formats.Select(AppSettings.FormatLabel).ToArray(),
            Array.IndexOf(AppSettings.Formats, st.ExportFormat), i => st.ExportFormat = AppSettings.Formats[i]);
        DropRow("Clear copied identifiers", "set:clip", AppSettings.ClipboardLabel(st.ClipboardClearSeconds), AppSettings.ClipboardOptions.Select(AppSettings.ClipboardLabel).ToArray(),
            Array.IndexOf(AppSettings.ClipboardOptions, st.ClipboardClearSeconds), i => st.ClipboardClearSeconds = AppSettings.ClipboardOptions[i], "Removes an identifier from the clipboard after the chosen time.");
        {
            float cy = Row("Change history", $"{S.History.Count} entries stored on this PC.");
            var br = Right(cy, 150);
            float hv = H("set:clearhist");
            D.Box(g, br, D.Mix(T.BtnBg, T.P.ErrorBg, hv), D.Mix(T.BtnBorder, T.P.ErrorBorder, hv), 6);
            Icons.Draw(g, Ic.Trash, br.X + 24, cy, 19, T.P.Danger, 1.7f);
            D.Text(g, "Clear history", T.F(17.5f), T.P.Danger, br.X + 42, cy);
            AddHit(ClipRect(br, top, bottom), "set:clearhist", () => ClearHistoryRequested?.Invoke()).Radius = 6;
        }

        float content = y + scroll[Page.Settings] - top + 16;
        g.Clip = clip;
        Scrollbar(g, top, bottom, content);
    }

    void SmallButton(Graphics g, RectangleF r, string id, string text, Action click)
    {
        float hv = Math.Max(H(id), popup?.Id == id ? 1 : 0);
        D.Box(g, r, D.Mix(T.BtnBg, T.BtnBgHover, hv), T.BtnBorder, 6);
        D.Text(g, text, T.F(17.5f), T.Text, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width, StringAlignment.Center);
        AddHit(ClipRect(r, 160, LH - StatusH - 8), id, click).Radius = 6;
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
