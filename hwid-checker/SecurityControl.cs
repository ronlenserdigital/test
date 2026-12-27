using System.Diagnostics;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HwidChecker;

/// <summary>Windows security switches. Every setter returns an error message, or null on success.</summary>
public class SecurityStatus
{
    public bool Loaded;
    // Memory integrity (HVCI) and virtualization-based security
    public bool HvciConfigured, HvciRunning, HvciLocked;
    public bool VbsConfigured, VbsRunning, VbsLocked;
    public bool CredGuardRunning, DmaAvailable;
    // Hyper-V hypervisor
    public bool HypervisorRunning; public string HypervisorLaunch;   // "Auto" | "Off" | null
    // Test signing
    public bool TestSigningRunning; public bool? TestSigningConfigured;
    // Firewall: Domain, Private, Public
    public bool[] Firewall = new bool[3]; public bool[] FirewallManaged = new bool[3];
    // Smart App Control: 0 off, 1 on, 2 evaluation, -1 unknown
    public int SmartAppControl = -1;
    // BitLocker on the system drive: 0 off, 1 on, -1 unknown / not available
    public int BitLocker = -1; public string SystemDrive = "C:";
}

public static class SecurityControl
{
    const string DG = @"SYSTEM\CurrentControlSet\Control\DeviceGuard";
    const string HVCI = DG + @"\Scenarios\HypervisorEnforcedCodeIntegrity";
    static readonly string[] FwKeys = { "DomainProfile", "StandardProfile", "PublicProfile" };
    static readonly string[] FwPolicy = { "DomainProfile", "PrivateProfile", "PublicProfile" };
    public static readonly string[] FwNames = { "domain", "private", "public" };

    public static SecurityStatus Read()
    {
        var s = new SecurityStatus { SystemDrive = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:" };
        s.HvciConfigured = Dword(HVCI, "Enabled") == 1;
        s.HvciLocked = Dword(HVCI, "Locked") == 1;
        s.VbsConfigured = Dword(DG, "EnableVirtualizationBasedSecurity") == 1;
        s.VbsLocked = Dword(DG, "Locked") == 1;
        foreach (var o in Query(@"root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning, VirtualizationBasedSecurityStatus, AvailableSecurityProperties FROM Win32_DeviceGuard"))
        {
            var running = o["SecurityServicesRunning"] as uint[] ?? Array.Empty<uint>();
            s.HvciRunning = running.Contains(2u);
            s.CredGuardRunning = running.Contains(1u);
            s.VbsRunning = Convert.ToInt32(o["VirtualizationBasedSecurityStatus"] ?? 0) == 2;
            s.DmaAvailable = (o["AvailableSecurityProperties"] as uint[] ?? Array.Empty<uint>()).Contains(3u);
        }
        // not set in the registry means Windows decided by itself, so what's running is the real setting
        if (Dword(HVCI, "Enabled") == null) s.HvciConfigured = s.HvciRunning;
        if (Dword(DG, "EnableVirtualizationBasedSecurity") == null) s.VbsConfigured = s.VbsRunning;
        foreach (var o in Query(@"root\CIMV2", "SELECT HypervisorPresent FROM Win32_ComputerSystem"))
            s.HypervisorRunning = o["HypervisorPresent"] is true;
        var bcd = Run("bcdedit.exe", "/enum {current}");
        var m = Regex.Match(bcd ?? "", @"hypervisorlaunchtype\s+(\w+)", RegexOptions.IgnoreCase);
        s.HypervisorLaunch = m.Success ? m.Groups[1].Value : null;
        var startOpts = Reg(@"SYSTEM\CurrentControlSet\Control", "SystemStartOptions") as string ?? "";
        s.TestSigningRunning = startOpts.Contains("TESTSIGNING", StringComparison.OrdinalIgnoreCase);
        var ts = Regex.Match(bcd ?? "", @"testsigning\s+(\S+)", RegexOptions.IgnoreCase);
        s.TestSigningConfigured = ts.Success ? !Regex.IsMatch(ts.Groups[1].Value, "^(no|nein|non|nej|nei|nee|nie|ne|não|nem|ei|нет|off)$", RegexOptions.IgnoreCase) : null;
        for (int i = 0; i < 3; i++)
        {
            s.Firewall[i] = Dword(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + FwKeys[i], "EnableFirewall") == 1;
            s.FirewallManaged[i] = Dword(@"SOFTWARE\Policies\Microsoft\WindowsFirewall\" + FwPolicy[i], "EnableFirewall") is int;
        }
        s.SmartAppControl = Dword(@"SYSTEM\CurrentControlSet\Control\CI\Policy", "VerifiedAndReputablePolicyState") ?? -1;
        foreach (var o in Query(@"root\CIMV2\Security\MicrosoftVolumeEncryption", $"SELECT ProtectionStatus FROM Win32_EncryptableVolume WHERE DriveLetter='{s.SystemDrive}'"))
            s.BitLocker = Convert.ToInt32(o["ProtectionStatus"] ?? 2) switch { 0 => 0, 1 => 1, _ => -1 };
        s.Loaded = true;
        return s;
    }

    // ---------------- setters (need administrator; the app always runs elevated) ----------------
    public static string SetMemoryIntegrity(bool on)
    {
        if (Dword(HVCI, "Locked") == 1) return "Memory integrity is locked by your organization's policy.";
        if (!on) return SetDword(HVCI, "Enabled", 0);
        // memory integrity can't start without virtualization-based security (Microsoft's recommended set)
        if (Dword(DG, "Locked") != 1) { var e = SetVbs(true); if (e != null) return e; }
        return SetDword(HVCI, "Enabled", 1) ?? SetDword(HVCI, "WasEnabledBy", 2);
    }

    public static string SetVbs(bool on)
    {
        if (Dword(DG, "Locked") == 1) return "Virtualization-based security is locked by your organization's policy.";
        var e = SetDword(DG, "EnableVirtualizationBasedSecurity", on ? 1 : 0);
        if (e == null && on) e = SetDword(DG, "RequirePlatformSecurityFeatures", 1);
        // memory integrity would start it again, and it can't run without it anyway
        if (e == null && !on && Dword(HVCI, "Locked") != 1 && Dword(HVCI, "Enabled") == 1) e = SetDword(HVCI, "Enabled", 0);
        return e;
    }

    public static string SetHypervisor(bool on) => Bcd($"/set {{current}} hypervisorlaunchtype {(on ? "auto" : "off")}");

    public static string SetTestSigning(bool on)
    {
        var e = Bcd($"/set {{current}} testsigning {(on ? "on" : "off")}");
        if (e != null && on) return "Windows blocked this. Test signing can only be turned on when Secure Boot is off.";
        return e;
    }

    public static string SetFirewall(int profile, bool on)
    {
        var (code, _) = RunCode("netsh.exe", $"advfirewall set {FwNames[profile]}profile state {(on ? "on" : "off")}");
        return code == 0 ? null : "Windows Firewall didn't accept the change.";
    }

    /// <summary>Suspends BitLocker on the system drive for one restart (safe before firmware changes).</summary>
    public static string PauseBitLocker(string drive)
    {
        var (code, _) = RunCode("manage-bde.exe", $"-protectors -disable {drive} -RebootCount 1");
        return code == 0 ? null : "BitLocker couldn't be paused.";
    }

    /// <summary>Returns the system drive's BitLocker recovery password(s); null if none.</summary>
    public static List<string> RecoveryPasswords(string drive)
    {
        var list = new List<string>();
        try
        {
            using var vol = new ManagementObjectSearcher(@"root\CIMV2\Security\MicrosoftVolumeEncryption", $"SELECT * FROM Win32_EncryptableVolume WHERE DriveLetter='{drive}'")
                .Get().Cast<ManagementObject>().FirstOrDefault();
            if (vol == null) return list;
            var inP = vol.GetMethodParameters("GetKeyProtectors"); inP["KeyProtectorType"] = 3; // numerical password
            var ids = vol.InvokeMethod("GetKeyProtectors", inP, null)?["VolumeKeyProtectorID"] as string[] ?? Array.Empty<string>();
            foreach (var id in ids)
            {
                var p = vol.GetMethodParameters("GetKeyProtectorNumericalPassword"); p["VolumeKeyProtectorID"] = id;
                var pw = vol.InvokeMethod("GetKeyProtectorNumericalPassword", p, null)?["NumericalPassword"] as string;
                if (!string.IsNullOrEmpty(pw)) list.Add(pw);
            }
        }
        catch { }
        return list;
    }

    public static string RestartNow()
    {
        var (code, _) = RunCode("shutdown.exe", "/r /t 0");
        return code == 0 ? null : "Windows didn't allow the restart.";
    }

    // ---------------- helpers ----------------
    static string Bcd(string args)
    {
        var (code, _) = RunCode("bcdedit.exe", args);
        return code == 0 ? null : "Windows didn't accept the change.";
    }

    static int? Dword(string path, string name)
    {
        try { using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(path); return k?.GetValue(name) as int?; }
        catch { return null; }
    }

    static object Reg(string path, string name)
    {
        try { using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(path); return k?.GetValue(name); }
        catch { return null; }
    }

    static string SetDword(string path, string name, int value)
    {
        try
        {
            using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).CreateSubKey(path, true);
            k.SetValue(name, value, RegistryValueKind.DWord);
            return null;
        }
        catch (UnauthorizedAccessException) { return "Windows blocked this change. Make sure HWID Checker is running as administrator."; }
        catch { return "The setting couldn't be changed."; }
    }

    static List<ManagementBaseObject> Query(string scope, string wql)
    {
        var l = new List<ManagementBaseObject>();
        try { using var s = new ManagementObjectSearcher(scope, wql); foreach (var o in s.Get()) l.Add(o); } catch { }
        return l;
    }

    static string Run(string exe, string args) => RunCode(exe, args).output;

    static (int code, string output) RunCode(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(WinTool.Path(exe), args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            var o = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } return (-1, null); }
            return (p.ExitCode, o.Result);
        }
        catch { return (-1, null); }
    }
}
