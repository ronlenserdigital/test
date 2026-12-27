using System.Reflection;
using System.Runtime.InteropServices;

namespace HwidChecker;

/// <summary>Product identity. Version/build come from the assembly (set in HwidChecker.csproj at build time).</summary>
public static class AppInfo
{
    public const string Name = "HWID Checker";

    /// <summary>Developer / copyright line for the About section. Left empty until provided — nothing is shown when empty.</summary>
    public const string Developer = "Ron Lenser Digital";
    /// <summary>Where "Report a bug" / "Request a feature" go (https:// or mailto:). Those rows are hidden while empty.</summary>
    public const string SupportUrl = "";
    /// <summary>Public GitHub "owner/repo" holding latest.json and release files (no source). Empty disables updates.</summary>
    public const string UpdateRepo = "ronlenserdigital/hwid-checker-releases";

    static readonly Assembly Asm = typeof(AppInfo).Assembly;
    public static string Version
    {
        get { var v = Asm.GetName().Version; return v == null ? "1.0.0" : $"{v.Major}.{v.Minor}.{v.Build}"; }
    }
    public static string Build =>
        Asm.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "BuildStamp")?.Value ?? "dev";
    public static string Arch => RuntimeInformation.ProcessArchitecture switch { Architecture.X64 => "x64", Architecture.Arm64 => "ARM64", Architecture.X86 => "x86", var a => a.ToString() };
    public static string Platform => $"Windows {Arch}";
    public static string Copyright => Developer.Length == 0 ? null : $"© {DateTime.Now.Year} {Developer}";

    public static readonly (string version, string date, string[] notes)[] ReleaseNotes =
    {
        ("1.4.1", "December 2026", new[]
        {
            "New game Cleaner: finds your Steam, Epic, GOG, Ubisoft, EA, Riot and other games.",
            "Clears shader caches, logs and crash files, and what old games leave behind after you uninstall them.",
            "Saves and settings are listed on their own and are never ticked for you.",
            "Removed items go to a backup. You can restore it, or delete it to free the space.",
            "Security: updates and startup now use a protected folder that other programs can't change.",
            "The same change is no longer announced again after you clear your history or it gets old.",
            "Fewer false alarms when Windows is slow to answer, and lighter live scanning.",
            "Opening the app twice brings the open window forward.",
        }),
        ("1.3.0", "December 2026", new[]
        {
            "New Security page in the sidebar.",
            "Turn Memory integrity, virtualization-based security, the Hyper-V hypervisor and test signing mode on or off.",
            "Turn Windows Firewall on or off for domain, private and public networks.",
            "BitLocker: see if it's on, pause it for one restart, and show your recovery key.",
            "See Credential Guard, Smart App Control and DMA protection at a glance.",
        }),
        ("1.2.0", "December 2026", new[]
        {
            "See if TPM 2.0 and Secure Boot are on or off. Open System in the sidebar and look at the Security section.",
            "New Turn on or off button with simple steps, and a button that restarts your PC straight into its firmware settings.",
            "If TPM or Secure Boot changes, it's flagged and saved in your Change log like any other change.",
        }),
        ("1.1.1", "December 2026", new[]
        {
            "Help & support is rewritten in plain, simple language.",
            "Cleaner wording across the app.",
            "New help answer: How do updates work?",
        }),
        ("1.1.0", "December 2026", new[]
        {
            "Automatic updates: HWID Checker checks for new versions, downloads them in the background and installs them when you restart.",
            "Every update is verified with a SHA-256 checksum before it's installed; anything that doesn't match is discarded.",
            "Patch notes are shown before you update and once after an update.",
            "In Settings, under General, you can check for updates and turn automatic downloads on or off.",
            "Developer attribution in About and in the file properties.",
        }),
        ("1.0.0", "December 2026", new[]
        {
            "A new logo and Windows app icon.",
            "Distinct icons for every hardware component.",
            "A new Help & support page with answers you can search, a diagnostic summary that keeps your info private, and a troubleshooting guide.",
            "Reorganised Settings: Account & security, General, Monitoring, Appearance and Privacy.",
            "Light, dark and system themes; compact table density; interface scaling; reduced motion.",
            "Comparison table: equal value columns, adjustable widths, highlighted character differences, expand/collapse all.",
            "Keyboard shortcuts, context menus, confirmation dialogs and focus indicators.",
            "Local accounts with recovery codes, remember me, and automatic locking.",
            "Desktop notifications, system tray and launch with Windows.",
        }),
    };
}
