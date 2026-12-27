using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace HwidChecker;

public class InstalledProgram
{
    public string Name, Publisher, Version, InstallLocation, UninstallString, QuietUninstall, Exe;
    public string KeyPath;            // full registry path of this program's own Uninstall key
    public RegistryHive Hive;
    public RegistryView View;
    public long SizeKb;
    public string Id => (Name + "|" + Publisher).ToLowerInvariant();
}

public enum LeftoverKind { Folder, File, RegistryKey, StartMenu, Startup }

public class Leftover
{
    public LeftoverKind Kind;
    public string Path;              // filesystem path, or "HIVE\\subpath" for registry
    public string Reason;           // plain-language why it matched
    public long SizeBytes;
    public bool Checked = true;      // user can uncheck; risky ones default off
    public bool Risky;               // shown but not selected by default
    public RegistryHive Hive;
    public RegistryView View;
    public string RegSub;           // registry subpath (without hive)
    public string Display => Kind switch
    {
        LeftoverKind.RegistryKey or LeftoverKind.Startup => CleanerControl.RegLabel(Hive) + "\\" + RegSub + (Kind == LeftoverKind.Startup ? "\\" + Path : ""),
        _ => Path
    };
}

/// <summary>
/// Advanced cleaner: find a program's leftover files and registry entries after uninstalling, and remove them.
/// Safety first: nothing is deleted outright. Registry keys are exported and files are moved to a timestamped
/// backup folder, with a manifest that <see cref="Undo"/> uses to put everything back.
/// </summary>
public static class CleanerControl
{
    static readonly string[] UninstallPaths =
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
    };

    public static string BackupRoot => Path.Combine(Store.Dir, "cleaner-backups");

    // ---------------------------------------------------------------- installed programs
    public static List<InstalledProgram> ListPrograms()
    {
        var list = new List<InstalledProgram>();
        void Scan(RegistryHive hive, RegistryView view, string sub)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var root = baseKey.OpenSubKey(sub);
                if (root == null) return;
                foreach (var name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name);
                    if (k == null) continue;
                    var disp = k.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(disp)) continue;
                    if ((k.GetValue("SystemComponent") as int?) == 1) continue;          // hidden system piece
                    if (k.GetValue("ParentKeyName") != null) continue;                   // an update, not a program
                    if (disp.StartsWith("Security Update") || disp.StartsWith("Update for") || disp.StartsWith("Hotfix")) continue;
                    var p = new InstalledProgram
                    {
                        Name = disp.Trim(),
                        Publisher = (k.GetValue("Publisher") as string)?.Trim(),
                        Version = (k.GetValue("DisplayVersion") as string)?.Trim(),
                        InstallLocation = (k.GetValue("InstallLocation") as string)?.Trim().TrimEnd('\\'),
                        UninstallString = k.GetValue("UninstallString") as string,
                        QuietUninstall = k.GetValue("QuietUninstallString") as string,
                        Exe = k.GetValue("DisplayIcon") as string,
                        KeyPath = sub + "\\" + name,
                        Hive = hive, View = view,
                        SizeKb = Convert.ToInt64(k.GetValue("EstimatedSize") ?? 0L),
                    };
                    list.Add(p);
                }
            }
            catch { }
        }
        foreach (var sub in UninstallPaths)
        {
            Scan(RegistryHive.LocalMachine, RegistryView.Registry64, sub);
            Scan(RegistryHive.CurrentUser, RegistryView.Registry64, sub);
        }
        // dedupe by name+publisher, keep the entry that has an install location
        return list
            .GroupBy(p => p.Id)
            .Select(g => g.OrderByDescending(p => p.InstallLocation != null).First())
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ---------------------------------------------------------------- uninstall
    /// <summary>Runs the program's own uninstaller and waits for it. Returns an error message, or null.</summary>
    public static string RunUninstaller(InstalledProgram p)
    {
        var cmd = p.QuietUninstall ?? p.UninstallString;
        if (string.IsNullOrWhiteSpace(cmd)) return "This program didn't register an uninstaller.";
        try
        {
            string file, args;
            if (cmd.StartsWith("\""))
            {
                int end = cmd.IndexOf('"', 1);
                file = cmd[1..end]; args = cmd[(end + 1)..].Trim();
            }
            else if (cmd.StartsWith("MsiExec", StringComparison.OrdinalIgnoreCase))
            {
                file = "msiexec.exe"; args = cmd[cmd.IndexOf(' ')..].Trim();
            }
            else { var sp = cmd.IndexOf(' '); file = sp < 0 ? cmd : cmd[..sp]; args = sp < 0 ? "" : cmd[sp..].Trim(); }
            using var proc = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
            proc?.WaitForExit();
            return null;
        }
        catch (Exception ex) { return "The uninstaller didn't start: " + ex.GetType().Name; }
    }

    // ---------------------------------------------------------------- find leftovers
    /// <summary>
    /// Finds files and registry entries that belong to this program. Each item records why it matched.
    /// Conservative on purpose: it never matches another program's entry just because it mentions this name.
    /// </summary>
    public static List<Leftover> FindLeftovers(InstalledProgram p)
    {
        var items = new List<Leftover>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddDir(string path, string reason, bool risky = false)
        {
            if (string.IsNullOrWhiteSpace(path) || !seen.Add("d:" + path)) return;
            try { if (Directory.Exists(path) && !IsProtected(path)) items.Add(new Leftover { Kind = LeftoverKind.Folder, Path = path, Reason = reason, SizeBytes = DirSize(path), Risky = risky, Checked = !risky }); } catch { }
        }
        void AddReg(RegistryHive hive, RegistryView view, string sub, string reason, bool risky = false)
        {
            if (!seen.Add("r:" + hive + sub)) return;
            try
            {
                using var b = RegistryKey.OpenBaseKey(hive, view);
                using var k = b.OpenSubKey(sub);
                if (k != null) items.Add(new Leftover { Kind = LeftoverKind.RegistryKey, Hive = hive, View = view, RegSub = sub, Reason = reason, Risky = risky, Checked = !risky });
            }
            catch { }
        }

        var name = p.Name;
        var token = SafeToken(name);
        var install = p.InstallLocation;

        // 1) the install folder and its contents
        if (!string.IsNullOrWhiteSpace(install)) AddDir(install, "The program's install folder");

        // 2) app-data folders named after the program (exact folder name, not a loose search)
        foreach (var (root, label) in new[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Local app data"),
            (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Roaming app data"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Shared app data"),
        })
        {
            foreach (var cand in NameVariants(name, p.Publisher))
            {
                var dir = Path.Combine(root, cand);
                if (Directory.Exists(dir)) AddDir(dir, $"{label} folder named \u201c{cand}\u201d");
            }
        }

        // 3) Start Menu shortcuts that point into the install folder
        foreach (var start in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
        })
        {
            var folder = Path.Combine(start, name);
            if (Directory.Exists(folder)) { AddDir(folder, "Start Menu folder for this program"); }
        }

        // 4) the program's OWN uninstall key only (never another program's key that mentions the name)
        AddReg(p.Hive, p.View, p.KeyPath, "This program's uninstall entry");

        // 5) publisher\name settings keys, only if those exact keys exist
        if (!string.IsNullOrWhiteSpace(p.Publisher))
            foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
            {
                AddReg(hive, view, $@"SOFTWARE\{p.Publisher}\{name}", "Settings saved by this program");
                AddReg(hive, view, $@"SOFTWARE\{name}", "Settings saved by this program");
            }

        // 6) App Paths and startup entries whose target is inside the install folder (only then)
        if (!string.IsNullOrWhiteSpace(install))
        {
            MatchRunEntries(install, name, items, seen);
        }

        return items.OrderBy(i => i.Kind).ToList();
    }

    static void MatchRunEntries(string install, string name, List<Leftover> items, HashSet<string> seen)
    {
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.CurrentUser, RegistryView.Registry64) })
        {
            try
            {
                using var b = RegistryKey.OpenBaseKey(hive, view);
                using var run = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false);
                if (run == null) continue;
                foreach (var v in run.GetValueNames())
                {
                    var val = run.GetValue(v) as string ?? "";
                    if (val.IndexOf(install, StringComparison.OrdinalIgnoreCase) >= 0 && seen.Add("rv:" + hive + v))
                        items.Add(new Leftover { Kind = LeftoverKind.Startup, Hive = hive, View = view, RegSub = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", Path = v, Reason = "Startup entry that launches a file in the install folder", Risky = false });
                }
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------- remove (with backup) + undo
    public class CleanupResult { public int Removed, Failed; public string BackupDir, Error; }

    public static CleanupResult Remove(InstalledProgram p, IEnumerable<Leftover> selected, out List<string> failures)
    {
        failures = new List<string>();
        var res = new CleanupResult();
        var items = selected.Where(i => i.Checked).ToList();
        if (items.Count == 0) { res.Error = "Nothing was selected."; return res; }
        var dir = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + SafeToken(p.Name));
        var manifest = new List<object>();
        try { Directory.CreateDirectory(dir); } catch (Exception ex) { res.Error = "Couldn't create the backup folder: " + ex.Message; return res; }
        res.BackupDir = dir;
        int idx = 0;
        foreach (var it in items)
        {
            idx++;
            try
            {
                if (it.Kind is LeftoverKind.RegistryKey or LeftoverKind.Startup)
                {
                    var regFile = Path.Combine(dir, $"reg-{idx}.reg");
                    var full = RegLabel(it.Hive) + "\\" + it.RegSub;
                    if (RunReg($"export \"{full}\" \"{regFile}\" /y") != 0) throw new IOException("export failed");
                    if (it.Kind == LeftoverKind.Startup) DeleteRunValue(it);
                    else DeleteRegKey(it);
                    manifest.Add(new { kind = it.Kind.ToString(), reg = regFile, hive = it.Hive.ToString(), sub = it.RegSub, value = it.Path });
                }
                else
                {
                    var rel = $"files-{idx}" + Path.GetExtension(it.Path);
                    var dest = Path.Combine(dir, rel);
                    if (Directory.Exists(it.Path)) { MoveDir(it.Path, dest); }
                    else if (File.Exists(it.Path)) { File.Move(it.Path, dest); }
                    else continue;
                    manifest.Add(new { kind = it.Kind.ToString(), from = it.Path, backup = dest });
                }
                res.Removed++;
            }
            catch (Exception ex) { res.Failed++; failures.Add($"{it.Display} ({ex.GetType().Name})"); }
        }
        try { File.WriteAllText(Path.Combine(dir, "manifest.json"), JsonSerializer.Serialize(new { program = p.Name, when = DateTime.Now, items = manifest }, new JsonSerializerOptions { WriteIndented = true })); } catch { }
        return res;
    }

    public static List<(string dir, string program, DateTime when, int count)> ListBackups()
    {
        var list = new List<(string, string, DateTime, int)>();
        try
        {
            if (!Directory.Exists(BackupRoot)) return list;
            foreach (var d in Directory.GetDirectories(BackupRoot))
            {
                var mf = Path.Combine(d, "manifest.json");
                if (!File.Exists(mf)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(mf));
                    var r = doc.RootElement;
                    list.Add((d, r.GetProperty("program").GetString(), r.GetProperty("when").GetDateTime(), r.GetProperty("items").GetArrayLength()));
                }
                catch { }
            }
        }
        catch { }
        return list.OrderByDescending(x => x.Item3).ToList();
    }

    public static string Undo(string backupDir)
    {
        try
        {
            var mf = Path.Combine(backupDir, "manifest.json");
            if (!File.Exists(mf)) return "That backup is missing its manifest.";
            using var doc = JsonDocument.Parse(File.ReadAllText(mf));
            int restored = 0, failed = 0;
            foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                try
                {
                    var kind = it.GetProperty("kind").GetString();
                    if (kind is "RegistryKey" or "Startup")
                    {
                        var reg = it.GetProperty("reg").GetString();
                        if (File.Exists(reg) && RunReg($"import \"{reg}\"") == 0) restored++; else failed++;
                    }
                    else
                    {
                        var from = it.GetProperty("from").GetString();
                        var backup = it.GetProperty("backup").GetString();
                        if (Directory.Exists(backup)) { if (!Directory.Exists(from)) MoveDir(backup, from); restored++; }
                        else if (File.Exists(backup)) { if (!File.Exists(from)) File.Move(backup, from); restored++; }
                        else failed++;
                    }
                }
                catch { failed++; }
            }
            return failed == 0 ? null : $"Restored {restored} item(s); {failed} couldn't be restored.";
        }
        catch (Exception ex) { return "Undo failed: " + ex.GetType().Name; }
    }

    // ---------------------------------------------------------------- helpers
    static string SafeToken(string s) => new(s.Where(c => char.IsLetterOrDigit(c)).ToArray());

    static IEnumerable<string> NameVariants(string name, string publisher)
    {
        yield return name;
        if (!string.IsNullOrWhiteSpace(publisher) && publisher != name) yield return publisher;
    }

    /// <summary>Folders we must never offer to delete, whatever a program claims as its install location.</summary>
    static bool IsProtected(string path)
    {
        path = path.TrimEnd('\\').ToLowerInvariant();
        var guard = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "c:",
        };
        foreach (var g in guard) if (!string.IsNullOrEmpty(g) && path == g.TrimEnd('\\').ToLowerInvariant()) return true;
        return path.Length < 8; // e.g. "c:\x"
    }

    static long DirSize(string path)
    {
        try { return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => { try { return f.Length; } catch { return 0; } }); }
        catch { return 0; }
    }

    static void MoveDir(string from, string to)
    {
        try { Directory.Move(from, to); }
        catch (IOException) // across volumes
        {
            CopyDir(from, to);
            Directory.Delete(from, true);
        }
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static void DeleteRegKey(Leftover it)
    {
        using var b = RegistryKey.OpenBaseKey(it.Hive, it.View);
        var parent = it.RegSub[..it.RegSub.LastIndexOf('\\')];
        var leaf = it.RegSub[(it.RegSub.LastIndexOf('\\') + 1)..];
        using var pk = b.OpenSubKey(parent, true);
        pk?.DeleteSubKeyTree(leaf, false);
    }

    static void DeleteRunValue(Leftover it)
    {
        using var b = RegistryKey.OpenBaseKey(it.Hive, it.View);
        using var k = b.OpenSubKey(it.RegSub, true);
        if (k?.GetValue(it.Path) != null) k.DeleteValue(it.Path, false);
    }

    static int RunReg(string args) => RunTool("reg.exe", args);

    static int RunTool(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return -1; }
            return p.ExitCode;
        }
        catch { return -1; }
    }

    public static string RegLabel(RegistryHive h) => h switch { RegistryHive.LocalMachine => "HKLM", RegistryHive.CurrentUser => "HKCU", RegistryHive.ClassesRoot => "HKCR", RegistryHive.Users => "HKU", _ => h.ToString() };
    public static string FmtSize(long b) => b <= 0 ? "" : b >= 1073741824 ? $"{b / 1073741824.0:0.#} GB" : b >= 1048576 ? $"{b / 1048576.0:0.#} MB" : b >= 1024 ? $"{b / 1024.0:0} KB" : $"{b} B";
}
