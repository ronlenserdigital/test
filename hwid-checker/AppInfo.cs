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
        ("1.1.0", "December 2026", new[]
        {
            "Automatic updates: HWID Checker checks for new versions, downloads them in the background and installs them when you restart.",
            "Every update is verified with a SHA-256 checksum before it's installed; anything that doesn't match is discarded.",
            "Patch notes are shown before you update and once after an update.",
            "Settings › General › Updates: check now, automatic downloads and the current version.",
            "Developer attribution in About and in the file properties.",
        }),
        ("1.0.0", "December 2026", new[]
        {
            "Refined brand identity: new two-tone logo and Windows application icon.",
            "Distinct icons for every hardware component.",
            "New Help & support page with searchable answers, a privacy-safe diagnostic summary and a troubleshooting guide.",
            "Reorganised Settings: Account & security, General, Monitoring, Appearance and Privacy.",
            "Light, dark and system themes; compact table density; interface scaling; reduced motion.",
            "Comparison table: equal value columns, adjustable widths, highlighted character differences, expand/collapse all.",
            "Keyboard shortcuts, context menus, confirmation dialogs and focus indicators.",
            "Local accounts with recovery codes, remember sign-in and automatic locking.",
            "Desktop notifications, system tray and launch with Windows.",
        }),
    };
}
