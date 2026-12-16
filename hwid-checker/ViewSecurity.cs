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
                    var p = Process.Start(new ProcessStartInfo("shutdown.exe", "/r /fw /t 0") { CreateNoWindow = true, UseShellExecute = false });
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
