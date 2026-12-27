using System.Diagnostics;

namespace HwidChecker;

/// <summary>
/// TPM 2.0 / Secure Boot guidance. Windows doesn't let apps switch these on or off: both live in the PC's
/// firmware (UEFI). The app shows the status, explains the steps, and can restart straight into UEFI settings.
/// </summary>
public partial class Shell
{
    string SecValue(string name) => S.Current.FirstOrDefault(i => i.Component == "System" && i.Group == "Security" && i.Name == name)?.Value ?? "Unknown";

    void ShowSecurityGuide()
    {
        var tpm = SecValue("TPM 2.0");
        var sb = SecValue("Secure Boot");
        bool legacy = SecValue("Boot mode") == "Legacy BIOS";
        var steps = new[]
        {
            ("Why can't the app flip the switch?", "TPM and Secure Boot are settings in your PC's firmware, not in Windows. Windows doesn't allow any app to change them, so you change them in the firmware screen."),
            ("1. Restart into firmware settings", legacy
                ? "Your PC starts in Legacy BIOS mode. Restart it and press the setup key while it starts. This is usually Delete, F2 or F10."
                : "Click Restart to UEFI settings below. Your PC restarts straight into the firmware screen. Save your work first."),
            ("2. Find the switches", "TPM is often called TPM, PTT (Intel) or fTPM (AMD), under Security or Advanced. Secure Boot is usually under Boot or Security."),
            ("3. Change, save and exit", "Set each one to Enabled or Disabled, then choose Save and Exit (often F10). Windows starts normally."),
            ("4. Check it here", "Open HWID Checker again. The Security section shows the new status, and the change is saved in your Change log."),
            ("Before you turn Secure Boot off", "Some games and apps need Secure Boot or TPM 2.0. If you use BitLocker, have your recovery key ready before changing TPM settings."),
        };
        var f = T.F(17f); var hf = T.F(17f, FontStyle.Bold);
        var buttons = new List<ModalButton>
        {
            new() { Text = "Close" },
            new() { Text = "Open Windows Security", Act = () => Launch("windowsdefender://devicesecurity") },
        };
        if (!legacy) buttons.Add(new ModalButton { Text = "Restart to UEFI settings", Primary = true, Act = ConfirmFirmwareRestart });
        ShowModal("Turn TPM 2.0 or Secure Boot on or off", Ic.Lock, (g, x, y, w) =>
        {
            float y0 = y;
            void Status(string label, string value)
            {
                bool on = value == "Enabled";
                using (var b = new SolidBrush(on ? T.Green : T.P.Removed)) g.FillEllipse(b, x, y + 7, 10, 10);
                D.Text(g, label, hf, T.Text, x + 18, y + 12);
                D.Text(g, value, f, on ? T.Green : T.P.Removed, x + 140, y + 12, w - 140);
                y += 28;
            }
            Status("TPM 2.0", tpm);
            Status("Secure Boot", sb);
            y += 12;
            foreach (var (h, t) in steps)
            {
                foreach (var l in D.Wrap(h, hf, w)) { D.Text(g, l, hf, T.Text, x, y + 12, w); y += 24; }
                foreach (var l in D.Wrap(t, f, w)) { D.Text(g, l, f, T.Text2, x, y + 12, w); y += 24; }
                y += 10;
            }
            return y - y0;
        }, 700, buttons.ToArray());
    }

    void ConfirmFirmwareRestart() =>
        Confirm("Restart into UEFI settings now?",
            "Your PC will restart right away and open the firmware settings screen. Save and close anything you're working on first.",
            "Restart now", () =>
            {
                try
                {
                    var p = Process.Start(new ProcessStartInfo(WinTool.Path("shutdown.exe"), "/r /fw /t 0") { CreateNoWindow = true, UseShellExecute = false });
                    p?.WaitForExit(5000);
                    if (p != null && p.ExitCode != 0)
                        Confirm("Couldn't open UEFI settings", "This PC doesn't support restarting straight into firmware settings. Restart it and press the setup key while it starts. This is usually Delete, F2 or F10.", "OK", null);
                }
                catch { Confirm("Couldn't restart", "Restart your PC and press the setup key while it starts. This is usually Delete, F2 or F10.", "OK", null); }
            }, true, Ic.Refresh);

    void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch { Toast("Couldn't open Windows Security"); }
    }
}

/// <summary>The Security page: firmware status, Windows protection switches, firewall and BitLocker.</summary>
public partial class Shell
{
    public SecurityStatus Sec;
    bool secLoading, restartNeeded;
    string secBusy;

    public async void LoadSecurity()
    {
        if (secLoading) return;
        secLoading = true; Invalidate();
        try { Sec = await Task.Run(SecurityControl.Read); }
        catch { }
        secLoading = false; Invalidate();
    }

    /// <summary>Runs a change off the UI thread, refreshes the status, and remembers if a restart is needed.</summary>
    async void Apply(string what, Func<string> change, bool needsRestart)
    {
        secBusy = what; Invalidate();
        string err = null;
        try { err = await Task.Run(change); } catch { err = "Something went wrong."; }
        secBusy = null;
        if (err != null) Confirm("Change not applied", err, "OK", null, false, Ic.Info);
        else { if (needsRestart) restartNeeded = true; Toast(needsRestart ? $"{what} will change after you restart" : $"{what} updated"); }
        LoadSecurity();
    }

    void ConfirmOff(string name, string risk, Action go) =>
        Confirm($"Turn off {name}?", risk, "Turn off", go, true, Ic.Shield);

    void PaintSecurity(Graphics g)
    {
        float x0 = X0, x1 = X1;
        D.Text(g, "Security", T.F(36.5f, FontStyle.Bold), T.Text, 317, 85);
        D.Text(g, "See and change your PC's security settings. Some changes need a restart.", T.F(18.5f), T.Text2, 317, 125, x1 - 560);
        Button(g, new RectangleF(x1 - 150, 81, 150, 46), "sec:refresh", Ic.Refresh, secLoading ? "Checking" : "Refresh", LoadSecurity, false, 33, 60, iconRotate: secLoading ? spin : 0);
        if (Sec == null && !secLoading) LoadSecurity();

        float top = 160, bottom = LH - StatusH - 8;
        var clip = g.Clip;
        g.SetClip(new RectangleF(x0 - 4, top, x1 - x0 + 8, bottom - top));
        float y = top + 13 - scroll[Page.Security];
        var s = Sec ?? new SecurityStatus();
        var f19 = T.F(18.5f);

        if (restartNeeded)
        {
            var br = new RectangleF(x0, y, x1 - x0, 54);
            D.Box(g, br, T.AmberBg, T.AmberBorder, 8);
            Icons.Draw(g, Ic.Refresh, x0 + 30, y + 27, 22, T.Amber, 1.9f);
            D.Text(g, "Restart your PC to finish applying your changes.", T.F(19f, FontStyle.Bold), T.Amber, x0 + 58, y + 27, x1 - x0 - 260);
            var rb = new RectangleF(x1 - 14 - 150, y + 9, 150, 36);
            SmallButton(g, rb, "sec:restart", "Restart now", () =>
                Confirm("Restart now?", "Save and close anything you're working on first. Your PC restarts right away.", "Restart now", () =>
                {
                    var e = SecurityControl.RestartNow();
                    if (e != null) Confirm("Couldn't restart", e, "OK", null);
                }, false, Ic.Refresh));
            y += 54 + 22;
        }

        void Section(Ic icon, string title)
        {
            D.Fill(g, new RectangleF(x0, y, x1 - x0, 43), T.SectionHeader, 6);
            Icons.Draw(g, icon, x0 + 35, y + 21.5f, 24, T.Icon, 1.7f);
            D.Text(g, title, T.F(19.5f, FontStyle.Bold), T.Text, x0 + 73, y + 21.5f);
            y += 43;
        }
        float Row(string label, string desc)
        {
            float h = desc == null ? 52 : 66;
            float cy = y + h / 2;
            if (desc == null) D.Text(g, label, f19, T.Text, x0 + 26, cy, x1 - x0 - 520);
            else
            {
                D.Text(g, label, f19, T.Text, x0 + 26, y + 21, x1 - x0 - 520);
                D.Text(g, desc, T.F(16f), T.Muted, x0 + 26, y + 45, x1 - x0 - 520);
            }
            D.HLine(g, x0, x1, y + h - 1, T.RowLine);
            y += h;
            return cy;
        }
        void Pill(float right, float cy, string text, Color c)
        {
            var pf = T.F(15.5f, FontStyle.Bold);
            float w = D.W(text, pf) + 30;
            var r = new RectangleF(right - w, cy - 13, w, 26);
            D.Fill(g, r, D.Alpha(c, T.P.IsDark ? 38 : 30), 13);
            using (var b = new SolidBrush(c)) g.FillEllipse(b, r.X + 10, cy - 4, 8, 8);
            D.Text(g, text, pf, c, r.X + 22, cy);
        }
        // toggle row: configured state drives the switch; the pill says what's actually running
        void Switch(string label, string desc, string id, bool configured, bool running, bool locked, bool restart, Action<bool> set)
        {
            float cy = Row(label, desc);
            var tr = new RectangleF(x1 - 29 - 54, cy - 14, 54, 28);
            string state = !s.Loaded ? "Checking" : locked ? "Locked" : configured == running ? (running ? "On" : "Off") : configured ? "On after restart" : "Off after restart";
            var col = !s.Loaded ? T.P.Unavailable : locked ? T.P.Unavailable : configured != running ? T.Amber : running ? T.Green : T.P.Removed;
            Pill(tr.X - 18, cy, state, col);
            if (locked || !s.Loaded || secBusy != null) { D.Toggle(g, tr, configured, 0); return; }
            D.Toggle(g, tr, configured, H(id));
            AddHit(ClipRect(new RectangleF(tr.X - 6, tr.Y - 6, tr.Width + 12, tr.Height + 12), top, bottom), id, () => set(!configured)).Radius = 18;
        }

        // ---------------- firmware
        Section(Ic.Rom, "Firmware (BIOS)");
        {
            string tpm = SecValue("TPM 2.0"), sb = SecValue("Secure Boot"), boot = SecValue("Boot mode");
            float cy = Row("TPM 2.0", "A security chip Windows 11 and some games need.");
            Pill(x1 - 29, cy, tpm, tpm == "Enabled" ? T.Green : tpm == "Unknown" ? T.P.Unavailable : T.P.Removed);
            cy = Row("Secure Boot", "Only lets trusted software start your PC.");
            Pill(x1 - 29, cy, sb, sb == "Enabled" ? T.Green : sb == "Unknown" ? T.P.Unavailable : T.P.Removed);
            cy = Row("Boot mode", null);
            Pill(x1 - 29, cy, boot, boot == "UEFI" ? T.Green : T.P.Unavailable);
            cy = Row("Change TPM or Secure Boot", "These switches are in your PC's firmware. HWID Checker can restart you straight into it.");
            SmallButton(g, new RectangleF(x1 - 25 - 190, cy - 18, 190, 36), "sec:firmware", "Turn on or off", ShowSecurityGuide);
        }

        // ---------------- Windows protection
        y += 30;
        Section(Ic.Shield, "Windows protection");
        Switch("Memory integrity", "Stops harmful code from getting into the core of Windows. Needs a restart.", "sec:hvci",
            s.HvciConfigured, s.HvciRunning, s.HvciLocked, true, on =>
            {
                if (on) Apply("Memory integrity", () => SecurityControl.SetMemoryIntegrity(true), true);
                else ConfirmOff("Memory integrity", "Your PC will be less protected against harmful drivers. Only turn this off if a game or app needs it.", () => Apply("Memory integrity", () => SecurityControl.SetMemoryIntegrity(false), true));
            });
        Switch("Virtualization-based security", "Uses your processor to keep key security features isolated. Needs a restart.", "sec:vbs",
            s.VbsConfigured, s.VbsRunning, s.VbsLocked, true, on =>
            {
                if (on) Apply("Virtualization-based security", () => SecurityControl.SetVbs(true), true);
                else ConfirmOff("virtualization-based security", "Memory integrity and Credential Guard also stop working while this is off.", () => Apply("Virtualization-based security", () => SecurityControl.SetVbs(false), true));
            });
        bool hvConfigured = s.HypervisorLaunch == null ? s.HypervisorRunning : !s.HypervisorLaunch.Equals("Off", StringComparison.OrdinalIgnoreCase);
        Switch("Hyper-V hypervisor", "Runs the Windows virtualization layer. Some games and emulators need it off. Needs a restart.", "sec:hv",
            hvConfigured, s.HypervisorRunning, false, true, on => Apply("Hyper-V hypervisor", () => SecurityControl.SetHypervisor(on), true));
        bool tsConfigured = s.TestSigningConfigured ?? s.TestSigningRunning;
        Switch("Test signing mode", "Lets Windows load drivers that Microsoft hasn't signed. Only works with Secure Boot off. Needs a restart.", "sec:ts",
            tsConfigured, s.TestSigningRunning, false, true, on =>
            {
                if (on) Confirm("Turn on test signing?", "Windows will load drivers that Microsoft hasn't checked, and shows \"Test Mode\" on your desktop. Some games won't run while it's on.",
                    "Turn on", () => Apply("Test signing", () => SecurityControl.SetTestSigning(true), true), true, Ic.Shield);
                else Apply("Test signing", () => SecurityControl.SetTestSigning(false), true);
            });

        // ---------------- firewall
        y += 30;
        Section(Ic.Wifi, "Windows Firewall");
        string[] nets = { "Domain network", "Private network", "Public network" };
        string[] netDesc = { "Work networks managed by an organization.", "Home and trusted networks.", "Cafes, airports and other public Wi-Fi." };
        for (int i = 0; i < 3; i++)
        {
            int p = i;
            Switch(nets[i], netDesc[i], "sec:fw" + i, s.Firewall[i], s.Firewall[i], s.FirewallManaged[i], false, on =>
            {
                if (on) Apply($"Firewall ({FwShort(p)})", () => SecurityControl.SetFirewall(p, true), false);
                else ConfirmOff($"the firewall for {nets[p].ToLowerInvariant()}s", "Other devices on this network could reach your PC. Only do this if you know you need to.", () => Apply($"Firewall ({FwShort(p)})", () => SecurityControl.SetFirewall(p, false), false));
            });
        }

        // ---------------- BitLocker
        y += 30;
        Section(Ic.Lock, "BitLocker");
        {
            float cy = Row($"Drive {s.SystemDrive}", "Pause BitLocker before you change TPM or Secure Boot, or you may be asked for your recovery key.");
            string bl = !s.Loaded ? "Checking" : s.BitLocker == 1 ? "On" : s.BitLocker == 0 ? "Off" : "Not available";
            Pill(x1 - 29, cy, bl, s.BitLocker == 1 ? T.Green : s.BitLocker == 0 ? T.P.Removed : T.P.Unavailable);
            if (s.BitLocker == 1)
            {
                cy = Row("Before a firmware change", null);
                var b1 = new RectangleF(x1 - 25 - 220, cy - 18, 220, 36);
                SmallButton(g, b1, "sec:blpause", "Pause for one restart", () =>
                    Confirm("Pause BitLocker for one restart?", "Your drive stays encrypted. BitLocker turns itself back on after the next restart.", "Pause",
                        () => Apply("BitLocker", () => SecurityControl.PauseBitLocker(s.SystemDrive), false), false, Ic.Lock));
                SmallButton(g, new RectangleF(b1.X - 12 - 200, cy - 18, 200, 36), "sec:blkey", "Show recovery key", () => ShowRecoveryKey(s.SystemDrive));
            }
        }

        // ---------------- read only
        y += 30;
        Section(Ic.Info, "Other protection (read only)");
        {
            float cy = Row("Credential Guard", "Protects the passwords Windows saves for you.");
            Pill(x1 - 29, cy, !s.Loaded ? "Checking" : s.CredGuardRunning ? "Running" : "Not running", s.CredGuardRunning ? T.Green : T.P.Unavailable);
            cy = Row("Smart App Control", "Blocks untrusted apps. Windows only lets you change this in Windows Security.");
            var sac = s.SmartAppControl switch { 1 => "On", 2 => "Evaluation", 0 => "Off", _ => "Not available" };
            Pill(x1 - 29, cy, !s.Loaded ? "Checking" : sac, s.SmartAppControl == 1 ? T.Green : s.SmartAppControl == 2 ? T.Amber : T.P.Unavailable);
            cy = Row("DMA protection", "Hardware protection against attacks through ports like Thunderbolt.");
            Pill(x1 - 29, cy, !s.Loaded ? "Checking" : s.DmaAvailable ? "Available" : "Not available", s.DmaAvailable ? T.Green : T.P.Unavailable);
            cy = Row("Windows Security", null);
            SmallButton(g, new RectangleF(x1 - 25 - 200, cy - 18, 200, 36), "sec:wsec", "Open Windows Security", () => Launch("windowsdefender://devicesecurity"));
        }

        if (secBusy != null)
        {
            var bf = T.F(16.5f, FontStyle.Bold);
            var t = $"Applying {secBusy}…";
            float w = D.W(t, bf) + 50;
            var r = new RectangleF(SideW + (LW - SideW - w) / 2, top + 8, w, 36);
            D.Box(g, r, T.MenuBg, T.MenuBorder, 18);
            Icons.Draw(g, Ic.Refresh, r.X + 22, r.Y + 18, 17, T.P.Cyan, 1.9f, spin);
            D.Text(g, t, bf, T.Text, r.X + 38, r.Y + 18);
            Kick();
        }

        float content = y + scroll[Page.Security] - top + 16;
        g.Clip = clip;
        Scrollbar(g, top, bottom, content);
    }

    static string FwShort(int p) => p == 0 ? "domain" : p == 1 ? "private" : "public";

    void ShowRecoveryKey(string drive)
    {
        Confirm("Show your BitLocker recovery key?", "Anyone who sees this key can unlock your drive. Make sure nobody is watching your screen.", "Show key", async () =>
        {
            var keys = await Task.Run(() => SecurityControl.RecoveryPasswords(drive));
            if (keys.Count == 0) { Confirm("No recovery key found", "This drive doesn't have a recovery password. You can add one in Windows Settings under BitLocker.", "OK", null); return; }
            var mono = T.Mono(19f);
            ShowModal($"Recovery key for drive {drive}", Ic.Key, (g, x, y, w) =>
            {
                float y0 = y;
                D.Text(g, "Write this down or save it somewhere safe, away from this PC.", T.F(16.5f), T.Text2, x, y + 10, w); y += 34;
                for (int i = 0; i < keys.Count; i++)
                {
                    var k = keys[i];
                    var box = new RectangleF(x, y, w, 48);
                    D.Box(g, box, T.InputBg, T.InputBorder, 7);
                    D.Text(g, k, mono, T.Text, x + 14, y + 24, w - 70);
                    var cr = new RectangleF(box.Right - 42, y + 8, 32, 32);
                    float hv = H("modal:key" + i);
                    if (hv > 0) D.Fill(g, cr, D.Alpha(T.P.IsDark ? Color.White : Color.Black, (int)(30 * hv)), 5);
                    Icons.Draw(g, Ic.Copy, cr.X + 16, cr.Y + 16, 21, T.Icon, 1.6f);
                    AddHit(cr, "modal:key" + i, () => CopyText(k, null, new PointF(cr.X + 16, cr.Y - 2))).Focusable = false;
                    y += 58;
                }
                return y - y0;
            }, 640, new ModalButton { Text = "Done", Primary = true });
        }, false, Ic.Key);
    }
}
