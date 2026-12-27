using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace HwidChecker;

public class InstalledProgram
{
    public string Name, Publisher, Version, InstallLocation, UninstallString, QuietUninstall;
    public string KeyPath;                 // this program's own Uninstall key (null for launcher games)
    public RegistryHive Hive;
    public RegistryView View;
    public long SizeKb;
    // games
    public string Launcher;                // "Steam", "Epic Games", "GOG", ... shown in the list
    public string AppId, SteamLibrary, ManifestPath;
    public bool Orphans;                   // the "already removed" Steam entry
    // clues read from the install folder; kept so they still work after the game is uninstalled
    public string UnityCompany, UnityProduct;
    public List<string> UnrealProjects = new(), Exes = new();
    public string Id => (Launcher + "|" + Name + "|" + Publisher + "|" + AppId).ToLowerInvariant();
}

public enum LeftoverKind { Folder, File, RegistryKey }
public enum LeftoverGroup { Cache, GameFiles, Shortcuts, Entries, Saves }

public class Leftover
{
    public LeftoverKind Kind;
    public LeftoverGroup Group;
    public string Path;                    // filesystem path
    public string Reason;                  // plain words: why it matched
    public long SizeBytes;
    public bool Checked = true;
    public bool Risky;                     // shown, never selected by default
    public RegistryHive Hive;
    public RegistryView View;
    public string RegSub;
    public string Display => Kind == LeftoverKind.RegistryKey ? CleanerControl.RegLabel(Hive) + "\\" + RegSub : Path;
}

/// <summary>Folders the cleaner looks in (replaceable in tests).</summary>
public class CleanerRoots
{
    public string Local, Roaming, LocalLow, ProgramData, Documents, SavedGames;
    public string[] ShortcutDirs = Array.Empty<string>();
    public static CleanerRoots Real()
    {
        string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var profile = F(Environment.SpecialFolder.UserProfile);
        return new CleanerRoots
        {
            Local = F(Environment.SpecialFolder.LocalApplicationData), Roaming = F(Environment.SpecialFolder.ApplicationData),
            LocalLow = Path.Combine(profile, "AppData", "LocalLow"), ProgramData = F(Environment.SpecialFolder.CommonApplicationData),
            Documents = F(Environment.SpecialFolder.MyDocuments), SavedGames = Path.Combine(profile, "Saved Games"),
            ShortcutDirs = new[] { F(Environment.SpecialFolder.CommonPrograms), F(Environment.SpecialFolder.Programs), F(Environment.SpecialFolder.DesktopDirectory), F(Environment.SpecialFolder.CommonDesktopDirectory) },
        };
    }
}

/// <summary>
/// Game cleaner: lists installed games and finds what they leave behind (caches, logs, crash files, shortcuts).
/// Saves and settings are listed separately and never selected. Anti-cheat software is shared between games and is
/// never touched. Nothing is erased: items move to a backup that can be restored, or deleted to free the space.
/// </summary>
public static class CleanerControl
{
    public static string BackupRoot => Path.Combine(Store.SafeDir, "cleaner-backups");
    static string OldBackupRoot => Path.Combine(Store.Dir, "cleaner-backups"); // where 1.4.0 kept them

    // ---------------------------------------------------------------- games
    public static List<InstalledProgram> ListGames()
    {
        var games = new List<InstalledProgram>();
        foreach (var root in SteamRoots())
            games.AddRange(SteamGames(root));
        try { games.AddRange(EpicGames(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests"))); } catch { }
        games.AddRange(GogGames());

        // everything else comes from the installed apps list, if it can be recognised as a game
        var known = games.Where(g => !string.IsNullOrWhiteSpace(g.InstallLocation)).Select(g => Norm(g.InstallLocation)).ToHashSet();
        var played = PlayedExes();
        foreach (var p in ListPrograms())
        {
            var leaf = p.KeyPath[(p.KeyPath.LastIndexOf('\\') + 1)..];
            if (leaf.StartsWith("Steam App ", StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(p.InstallLocation) && known.Contains(Norm(p.InstallLocation))) continue;
            var why = GameLauncher(p.Name, p.Publisher, leaf);
            if (why == null && !NotAGame.IsMatch(p.Name) && !string.IsNullOrWhiteSpace(p.InstallLocation))
            {
                var loc = Norm(p.InstallLocation) + "\\";
                if (!IsProtected(p.InstallLocation) && (played.Any(e => e.StartsWith(loc)) || HasGameEngine(p.InstallLocation))) why = "Other";
            }
            if (why == null) continue;
            p.Launcher = why;
            games.Add(p);
        }
        return games.GroupBy(g => g.Id).Select(g => g.First()).OrderBy(g => g.Orphans).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static IEnumerable<string> SteamRoots()
    {
        var r = new[] { Reg(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath"), Reg(RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "SteamPath") };
        return r.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Replace('/', '\\')).Distinct(StringComparer.OrdinalIgnoreCase).Take(1);
    }

    internal static List<InstalledProgram> SteamGames(string steam)
    {
        var games = new List<InstalledProgram>();
        var libs = new List<string> { steam };
        try
        {
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        catch { return games; } // without the full library list, "orphans" can't be trusted either
        libs = libs.GroupBy(Norm).Select(g => g.First()).ToList();
        var ids = new HashSet<string>(); bool allRead = true;
        foreach (var lib in libs)
        {
            var apps = Path.Combine(lib, "steamapps");
            string[] files;
            try { if (!Directory.Exists(apps)) { allRead = false; continue; } files = Directory.GetFiles(apps, "appmanifest_*.acf"); } catch { allRead = false; continue; }
            foreach (var f in files)
            {
                try
                {
                    var t = File.ReadAllText(f);
                    string V(string k) => Regex.Match(t, $"\"{k}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase).Groups[1].Value;
                    var id = V("appid");
                    if (!Regex.IsMatch(id, "^[0-9]+$")) { allRead = false; continue; }
                    ids.Add(id);
                    var name = V("name"); var dir = V("installdir");
                    if (id == "228980" || Regex.IsMatch(name, "^(Steamworks|Proton|Steam Linux Runtime|SteamVR)", RegexOptions.IgnoreCase)) continue;
                    if (string.IsNullOrWhiteSpace(name)) name = dir;
                    games.Add(new InstalledProgram
                    {
                        Name = name, Launcher = "Steam", AppId = id, SteamLibrary = lib, ManifestPath = f,
                        InstallLocation = IsPlainName(dir) ? Path.Combine(apps, "common", dir) : null,
                        SizeKb = long.TryParse(V("SizeOnDisk"), out var b) ? b / 1024 : 0,
                    });
                }
                catch { allRead = false; }
            }
        }
        // leftovers of games that are already gone: only when every library could be read (an unplugged drive must not look like removed games)
        if (allRead)
        {
            var o = new InstalledProgram { Name = "Games already removed from Steam", Launcher = "Steam", Orphans = true, SteamLibrary = string.Join("|", libs) };
            if (SteamOrphans(o, ids).Any()) games.Add(o);
        }
        return games;
    }

    static IEnumerable<(string path, string what)> SteamOrphans(InstalledProgram o, HashSet<string> installed)
    {
        foreach (var lib in o.SteamLibrary.Split('|'))
            foreach (var (sub, what) in new[] { ("shadercache", "Shader cache of a removed game"), (Path.Combine("workshop", "content"), "Workshop mods of a removed game"), ("downloading", "Unfinished download of a removed game") })
            {
                string[] dirs;
                try { var d = Path.Combine(lib, "steamapps", sub); if (!Directory.Exists(d)) continue; dirs = Directory.GetDirectories(d); } catch { continue; }
                foreach (var d in dirs)
                {
                    var id = Path.GetFileName(d);
                    if (id != "0" && Regex.IsMatch(id, "^[0-9]+$") && !installed.Contains(id)) yield return (d, what);
                }
            }
    }

    internal static List<InstalledProgram> EpicGames(string manifests)
    {
        var games = new List<InstalledProgram>();
        if (!Directory.Exists(manifests)) return games;
        foreach (var f in Directory.GetFiles(manifests, "*.item"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                var r = doc.RootElement;
                string V(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                // Unreal Engine itself and add-ons also have manifests
                if (r.TryGetProperty("AppCategories", out var c) && c.ValueKind == JsonValueKind.Array && c.GetArrayLength() > 0
                    && !c.EnumerateArray().Any(x => x.GetString()?.Equals("games", StringComparison.OrdinalIgnoreCase) == true)) continue;
                var name = V("DisplayName"); var loc = V("InstallLocation");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(loc)) continue;
                games.Add(new InstalledProgram
                {
                    Name = name, Launcher = "Epic Games", AppId = V("AppName"), InstallLocation = loc, ManifestPath = f, Version = V("AppVersionString"),
                    SizeKb = r.TryGetProperty("InstallSize", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() / 1024 : 0,
                });
            }
            catch { }
        }
        return games;
    }

    static List<InstalledProgram> GogGames()
    {
        var games = new List<InstalledProgram>();
        const string sub = @"SOFTWARE\GOG.com\Games";
        try
        {
            using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var root = b.OpenSubKey(sub);
            foreach (var id in root?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var k = root.OpenSubKey(id);
                var name = k?.GetValue("gameName") as string; var path = k?.GetValue("path") as string;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path) || !string.IsNullOrEmpty(k.GetValue("dependsOn") as string)) continue; // DLC
                games.Add(new InstalledProgram { Name = name, Launcher = "GOG", AppId = id, InstallLocation = path, UninstallString = k.GetValue("uninstallCommand") as string,
                    KeyPath = sub + "\\" + id, Hive = RegistryHive.LocalMachine, View = RegistryView.Registry32 });
            }
        }
        catch { }
        return games;
    }

    static readonly Regex NotAGame = new(@"launcher|\bconnect\b|battle\.net|redistributable|runtime|\bsdk\b|driver|anti.?cheat|battleye|vanguard|faceit|^ea app|^origin$|galaxy|service|studio|social club|^steam$|overwolf|benchmark|editor|\bunity hub\b", RegexOptions.IgnoreCase);
    static readonly (string pub, string launcher)[] GamePublishers =
    {
        ("Electronic Arts", "EA"), ("Ubisoft", "Ubisoft"), ("Blizzard Entertainment", "Battle.net"), ("Activision", "Battle.net"), ("Rockstar Games", "Rockstar"),
        ("Riot Games", "Riot"), ("Roblox", "Roblox"), ("Mojang", "Minecraft"), ("Bethesda", "Bethesda"), ("CAPCOM", "Other"), ("SEGA", "Other"), ("Square Enix", "Other"),
        ("Bandai Namco", "Other"), ("miHoYo", "HoYoverse"), ("COGNOSPHERE", "HoYoverse"), ("HoYoverse", "HoYoverse"), ("Wargaming", "Other"), ("Gaijin", "Other"),
        ("NEXON", "Other"), ("KRAFTON", "Other"), ("Grinding Gear Games", "Other"), ("Digital Extremes", "Other"), ("Jagex", "Other"), ("NCSOFT", "Other"),
    };

    /// <summary>Launcher or store name if the entry is recognised as a game by its publisher or key; otherwise null.</summary>
    internal static string GameLauncher(string name, string publisher, string key)
    {
        if (key?.StartsWith("Riot Game ", StringComparison.OrdinalIgnoreCase) == true) return "Riot";
        if (key?.StartsWith("Uplay Install ", StringComparison.OrdinalIgnoreCase) == true) return "Ubisoft";
        if (string.IsNullOrWhiteSpace(publisher) || NotAGame.IsMatch(name ?? "")) return null;
        foreach (var (pub, launcher) in GamePublishers)
            if (publisher.StartsWith(pub, StringComparison.OrdinalIgnoreCase)) return launcher;
        return null;
    }

    /// <summary>Executables Windows itself recorded as games (Game Bar's list).</summary>
    static List<string> PlayedExes()
    {
        var l = new List<string>();
        try
        {
            using var b = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var root = b.OpenSubKey(@"System\GameConfigStore\Children");
            foreach (var n in root?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var k = root.OpenSubKey(n);
                if (k?.GetValue("MatchedExeFullPath") is string p && p.Length > 0) l.Add(Norm(p));
            }
        }
        catch { }
        return l;
    }

    static bool HasGameEngine(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;
            if (File.Exists(Path.Combine(dir, "steam_api64.dll")) || File.Exists(Path.Combine(dir, "steam_api.dll"))) return true;
            if (Directory.GetDirectories(dir).Any(d => Directory.Exists(Path.Combine(d, "Binaries", "Win64")) && Directory.Exists(Path.Combine(d, "Content", "Paks")))) return true;
            return File.Exists(Path.Combine(dir, "UnityPlayer.dll"));
        }
        catch { return false; }
    }

    static readonly string[] UninstallPaths = { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };

    /// <summary>Everything in Windows' installed apps list (used to recognise games and to spot shared folders).</summary>
    public static List<InstalledProgram> ListPrograms()
    {
        var list = new List<InstalledProgram>();
        foreach (var sub in UninstallPaths)
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                    using var root = baseKey.OpenSubKey(sub);
                    foreach (var name in root?.GetSubKeyNames() ?? Array.Empty<string>())
                    {
                        using var k = root.OpenSubKey(name);
                        var disp = k?.GetValue("DisplayName") as string;
                        if (string.IsNullOrWhiteSpace(disp) || k.GetValue("SystemComponent") as int? == 1 || k.GetValue("ParentKeyName") != null) continue;
                        list.Add(new InstalledProgram
                        {
                            Name = disp.Trim(), Publisher = (k.GetValue("Publisher") as string)?.Trim(), Version = (k.GetValue("DisplayVersion") as string)?.Trim(),
                            InstallLocation = (k.GetValue("InstallLocation") as string)?.Trim(' ', '"').TrimEnd('\\'),
                            UninstallString = k.GetValue("UninstallString") as string, QuietUninstall = k.GetValue("QuietUninstallString") as string,
                            KeyPath = sub + "\\" + name, Hive = hive, View = RegistryView.Registry64, SizeKb = k.GetValue("EstimatedSize") is int kb ? kb : 0,
                        });
                    }
                }
                catch { }
        return list.GroupBy(p => p.Id).Select(g => g.OrderByDescending(p => !string.IsNullOrWhiteSpace(p.InstallLocation)).First()).ToList();
    }

    // ---------------------------------------------------------------- uninstall
    /// <summary>True while the launcher or Windows still lists the game.</summary>
    public static bool StillInstalled(InstalledProgram g)
    {
        if (g.Orphans) return false;
        if (g.ManifestPath != null) return File.Exists(g.ManifestPath);
        if (g.KeyPath == null) return false;
        try { using var b = RegistryKey.OpenBaseKey(g.Hive, g.View); using var k = b.OpenSubKey(g.KeyPath); return k != null; } catch { return true; }
    }

    /// <summary>Starts the uninstall. Steam and Epic games are removed inside their launcher, so those return at once (inLauncher).</summary>
    public static (string error, bool inLauncher) Uninstall(InstalledProgram g)
    {
        ReadClues(g);
        try
        {
            // explorer.exe opens the link as the normal user, so the launcher doesn't start as administrator
            if (g.Launcher == "Steam" && g.AppId != null) { Process.Start(new ProcessStartInfo(WinTool.Path("explorer.exe"), $"\"steam://uninstall/{g.AppId}\"") { UseShellExecute = false }); return (null, true); }
            if (g.Launcher == "Epic Games") { Process.Start(new ProcessStartInfo(WinTool.Path("explorer.exe"), "\"com.epicgames.launcher://\"") { UseShellExecute = false }); return (null, true); }
            var (file, args) = SplitCommand(g.UninstallString ?? g.QuietUninstall);
            if (file == null) return ("This game didn't register an uninstaller. Remove it in its launcher or in Windows Settings.", false);
            using var p = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
            p?.WaitForExit();
            return (null, false);
        }
        catch (Exception e) { return ("The uninstaller didn't start: " + e.GetType().Name, false); }
    }

    internal static (string file, string args) SplitCommand(string cmd)
    {
        cmd = cmd?.Trim();
        if (string.IsNullOrEmpty(cmd)) return (null, null);
        if (cmd[0] == '"') { int end = cmd.IndexOf('"', 1); return end < 0 ? (null, null) : (cmd[1..end], cmd[(end + 1)..].Trim()); }
        var exe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); // unquoted paths can contain spaces
        if (exe > 0) return (cmd[..(exe + 4)], cmd[(exe + 4)..].Trim());
        var sp = cmd.IndexOf(' ');
        return sp < 0 ? (cmd, "") : (cmd[..sp], cmd[sp..].Trim());
    }

    // ---------------------------------------------------------------- clues
    /// <summary>Reads engine clues from the install folder: Unity's app.info (company, product) and Unreal project names.</summary>
    internal static void ReadClues(InstalledProgram g)
    {
        var dir = g.InstallLocation;
        if (g.Orphans || string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
        try
        {
            var exes = Directory.GetFiles(dir, "*.exe").Select(Path.GetFileNameWithoutExtension).ToList();
            foreach (var sub in Directory.GetDirectories(dir))
            {
                var info = Path.Combine(sub, "app.info");
                if (sub.EndsWith("_Data", StringComparison.OrdinalIgnoreCase) && File.Exists(info))
                {
                    var l = File.ReadAllLines(info);
                    if (l.Length >= 2 && IsPlainName(l[0]) && IsPlainName(l[1])) { g.UnityCompany = l[0].Trim(); g.UnityProduct = l[1].Trim(); }
                }
                var bin = Path.Combine(sub, "Binaries", "Win64");
                var project = Path.GetFileName(sub);
                if (!project.Equals("Engine", StringComparison.OrdinalIgnoreCase) && Directory.Exists(bin))
                {
                    if (IsPlainName(project) && !g.UnrealProjects.Contains(project)) g.UnrealProjects.Add(project);
                    exes.AddRange(Directory.GetFiles(bin, "*.exe").Select(Path.GetFileNameWithoutExtension));
                }
            }
            g.Exes = g.Exes.Concat(exes.Where(e => !Regex.IsMatch(e, "^(unins|setup|install|redist|vc_?redist|dxsetup|crash_?(report|handler|pad|sender)|unitycrash|eac|easyanticheat|battleye|be(service|client))", RegexOptions.IgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch { }
    }

    // ---------------------------------------------------------------- find leftovers
    static readonly HashSet<string> CacheNames = new(StringComparer.OrdinalIgnoreCase)
    { "cache", "caches", "shadercache", "shader cache", "shader_cache", "shadercaches", "gpucache", "code cache", "dxcache", "webcache", "logs", "log", "crashes", "crashreports", "crash reports", "crashreport", "crashdumps", "crashpad", "temp", "tmp" };

    public static List<Leftover> FindLeftovers(InstalledProgram g) => FindLeftovers(g, CleanerRoots.Real(), ListPrograms());

    internal static List<Leftover> FindLeftovers(InstalledProgram g, CleanerRoots roots, List<InstalledProgram> all)
    {
        var items = new List<Leftover>();
        var seen = new HashSet<string>();
        void Add(string path, LeftoverGroup group, string reason, bool risky = false)
        {
            try
            {
                bool dir = Directory.Exists(path);
                if (!dir && !File.Exists(path) || !seen.Add(Norm(path)) || IsProtected(path)) return;
                items.Add(new Leftover { Kind = dir ? LeftoverKind.Folder : LeftoverKind.File, Group = group, Path = path, Reason = reason, SizeBytes = dir ? DirSize(path) : new FileInfo(path).Length, Risky = risky, Checked = !risky });
            }
            catch { }
        }
        // a game's data folder can hold progress in any file, so the folder itself is never selected; only its known cache and log folders are
        void AddData(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var parent in new[] { dir, Path.Combine(dir, "Saved") })
                try
                {
                    if (Directory.Exists(parent))
                        foreach (var d in Directory.GetDirectories(parent))
                            if (CacheNames.Contains(Path.GetFileName(d)) || Path.GetFileName(d).StartsWith("webcache_", StringComparison.OrdinalIgnoreCase))
                                Add(d, LeftoverGroup.Cache, "Temporary files the game can make again");
                }
                catch { }
            Add(dir, LeftoverGroup.Saves, "May hold your saves and settings", true);
        }

        if (g.Orphans)
        {
            foreach (var steam in SteamRoots().DefaultIfEmpty(g.SteamLibrary.Split('|')[0]).Take(1))
            {
                var now = SteamGames(steam);
                var o = now.FirstOrDefault(x => x.Orphans);
                if (o == null) break;
                var ids = new HashSet<string>();
                foreach (var lib in o.SteamLibrary.Split('|'))
                    try { foreach (var f in Directory.GetFiles(Path.Combine(lib, "steamapps"), "appmanifest_*.acf")) ids.Add(Path.GetFileNameWithoutExtension(f)["appmanifest_".Length..]); } catch { return items; }
                foreach (var (path, what) in SteamOrphans(o, ids)) Add(path, LeftoverGroup.Cache, what);
            }
            return items;
        }

        ReadClues(g);
        bool installed = StillInstalled(g);
        var name = Clean(g.Name);
        var names = new[] { name, g.InstallLocation == null ? null : Path.GetFileName(g.InstallLocation.Replace('\\', Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar)), g.UnityProduct }
            .Where(IsPlainName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var makers = new[] { g.Publisher, g.UnityCompany }.Where(IsPlainName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // 1) files left in the install folder, only once the game is really gone
        if (!installed && !string.IsNullOrWhiteSpace(g.InstallLocation))
        {
            var shared = SharedWith(g.InstallLocation, g, all);
            bool saves = HasSaves(g.InstallLocation);
            Add(g.InstallLocation, LeftoverGroup.GameFiles, shared != null ? $"Old install folder, but {shared} is in here too" : saves ? "Old install folder. It may hold saves" : "Old install folder, left after uninstalling", shared != null || saves);
        }
        // 2) Steam's own per game folders, named by the game's number
        if (g.Launcher == "Steam" && g.AppId != null)
        {
            var apps = Path.Combine(g.SteamLibrary, "steamapps");
            Add(Path.Combine(apps, "shadercache", g.AppId), LeftoverGroup.Cache, "Shader cache. Steam makes it again if you play");
            if (!installed)
            {
                Add(Path.Combine(apps, "workshop", "content", g.AppId), LeftoverGroup.GameFiles, "Workshop mods for this game");
                Add(Path.Combine(apps, "downloading", g.AppId), LeftoverGroup.GameFiles, "Unfinished download");
            }
            foreach (var steam in SteamRoots().DefaultIfEmpty(g.SteamLibrary))
                try { var ud = Path.Combine(steam, "userdata"); if (Directory.Exists(ud)) foreach (var u in Directory.GetDirectories(ud)) Add(Path.Combine(u, g.AppId), LeftoverGroup.Saves, "Steam saves and settings", true); } catch { }
        }
        // 3) data folders with the game's exact name
        foreach (var root in new[] { roots.Local, roots.Roaming, roots.LocalLow, roots.ProgramData })
        {
            if (string.IsNullOrEmpty(root)) continue;
            foreach (var n in names) { AddData(Path.Combine(root, n)); foreach (var m in makers) AddData(Path.Combine(root, m, n)); }
        }
        if (!string.IsNullOrEmpty(roots.Local)) foreach (var u in g.UnrealProjects) AddData(Path.Combine(roots.Local, u));
        foreach (var n in names)
        {
            if (!string.IsNullOrEmpty(roots.Documents)) { AddData(Path.Combine(roots.Documents, "My Games", n)); AddData(Path.Combine(roots.Documents, n)); }
            if (!string.IsNullOrEmpty(roots.SavedGames)) AddData(Path.Combine(roots.SavedGames, n));
        }
        // 4) Windows crash dumps made by this game's own exe
        try
        {
            var dumps = Path.Combine(roots.Local ?? "", "CrashDumps");
            if (Directory.Exists(dumps))
                foreach (var f in Directory.GetFiles(dumps, "*.dmp"))
                    if (g.Exes.Any(e => Path.GetFileName(f).StartsWith(e + ".exe.", StringComparison.OrdinalIgnoreCase))) Add(f, LeftoverGroup.Cache, "Crash report from this game");
        }
        catch { }
        // 5) shortcuts that no longer lead anywhere
        if (!installed)
            foreach (var d in roots.ShortcutDirs.Where(x => !string.IsNullOrEmpty(x) && Directory.Exists(x)))
                try
                {
                    foreach (var f in Directory.EnumerateFiles(d, "*.*", new EnumerationOptions { RecurseSubdirectories = !d.Contains("Desktop"), MaxRecursionDepth = 3, IgnoreInaccessible = true }))
                    {
                        var ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext == ".url" && g.Launcher == "Steam" && Regex.IsMatch(File.ReadAllText(f), $@"steam://rungameid/{g.AppId}\b") ||
                            ext is ".lnk" or ".url" && names.Contains(Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase))
                            Add(f, LeftoverGroup.Shortcuts, "Shortcut to the removed game");
                    }
                }
                catch { }
        // 6) registry: settings are treated like saves; a dead entry in the apps list can go
        void AddReg(RegistryHive hive, RegistryView view, string sub, LeftoverGroup group, string reason, bool risky)
        {
            try
            {
                using var b = RegistryKey.OpenBaseKey(hive, view); using var k = b.OpenSubKey(sub);
                if (k != null && seen.Add($"{hive}{view}{sub}".ToLowerInvariant())) items.Add(new Leftover { Kind = LeftoverKind.RegistryKey, Group = group, Hive = hive, View = view, RegSub = sub, Reason = reason, Risky = risky, Checked = !risky });
            }
            catch { }
        }
        foreach (var m in makers) foreach (var n in names) AddReg(RegistryHive.CurrentUser, RegistryView.Registry64, $@"SOFTWARE\{m}\{n}", LeftoverGroup.Saves, "Game settings, sometimes progress too", true);
        return items.OrderBy(i => i.Group).ThenByDescending(i => i.SizeBytes).ToList();
    }

    /// <summary>Name without trademark signs, so it matches folder names.</summary>
    internal static string Clean(string n) => Regex.Replace((n ?? "").Replace("™", "").Replace("®", "").Replace("©", "").Replace(":", ""), @"\s+", " ").Trim();

    static bool HasSaves(string dir)
    {
        try
        {
            var o = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
            return Directory.EnumerateDirectories(dir, "*", o).Any(d => Regex.IsMatch(Path.GetFileName(d), "^(saves?|save ?games?|saved ?games?|savedata|profiles?|userdata|worlds?)$", RegexOptions.IgnoreCase))
                || Directory.EnumerateFiles(dir, "*.sav", o).Any();
        }
        catch { return true; }
    }

    // ---------------------------------------------------------------- remove (with backup) + undo
    public class CleanupResult { public int Removed, Failed; public string BackupDir, Error; }

    public static CleanupResult Remove(InstalledProgram g, IEnumerable<Leftover> selected, out List<string> failures)
    {
        failures = new List<string>();
        var res = new CleanupResult();
        var items = selected.Where(i => i.Checked).ToList();
        if (items.Count == 0) { res.Error = "Nothing was selected."; return res; }
        if (g.Exes.Any(IsRunning)) { res.Error = $"{g.Name} is still running. Close it first, then try again."; return res; }
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + SafeToken(g.Name);
        var dir = Path.Combine(BackupRoot, stamp);
        var manifest = new List<object>();
        try { Directory.CreateDirectory(dir); } catch { res.Error = "Couldn't create the backup folder, so nothing was removed."; return res; }
        res.BackupDir = dir;
        void Record(object entry) // written before anything is touched, so a crash can always be undone
        {
            manifest.Add(entry);
            File.WriteAllText(Path.Combine(dir, "manifest.json"), JsonSerializer.Serialize(new { program = g.Name, when = DateTime.Now, items = manifest }, new JsonSerializerOptions { WriteIndented = true }));
        }
        int idx = 0;
        // caches sit inside data folders, so they go first (list order)
        foreach (var it in items)
        {
            idx++;
            try
            {
                if (it.Kind == LeftoverKind.RegistryKey)
                {
                    var reg = Path.Combine(dir, $"reg-{idx}.reg");
                    if (RunReg($"export \"{it.Display}\" \"{reg}\" /y {ViewFlag(it.View)}") != 0 || !File.Exists(reg)) throw new IOException("export failed");
                    Record(new { kind = "RegistryKey", reg, view = ViewFlag(it.View) });
                    DeleteRegKey(it);
                }
                else
                {
                    if (!Directory.Exists(it.Path) && !File.Exists(it.Path)) continue;
                    if (IsProtected(it.Path)) throw new IOException("protected folder");
                    // keep the backup on the same drive: moving is instant and doesn't fill up C:
                    var dest = Path.Combine(SameDriveBackup(it.Path, dir, stamp), $"files-{idx}" + (it.Kind == LeftoverKind.File ? Path.GetExtension(it.Path) : ""));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    Record(new { kind = it.Kind.ToString(), from = it.Path, backup = dest });
                    if (it.Kind == LeftoverKind.Folder) MoveDir(it.Path, dest); else File.Move(it.Path, dest);
                }
                res.Removed++;
            }
            catch (Exception ex) { res.Failed++; failures.Add($"{it.Display} ({(ex is UnauthorizedAccessException or IOException ? "in use or blocked" : ex.GetType().Name)})"); }
        }
        return res;
    }

    static string SameDriveBackup(string path, string dir, string stamp)
    {
        string a = Path.GetPathRoot(path), b = Path.GetPathRoot(dir);
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(a) ? dir : Path.Combine(a, "HWID Checker Backup", stamp);
    }

    static bool IsRunning(string exe) { try { var p = Process.GetProcessesByName(exe); foreach (var x in p) x.Dispose(); return p.Length > 0; } catch { return false; } }

    public static List<(string dir, string program, DateTime when, int count, long size)> ListBackups()
    {
        var list = new List<(string, string, DateTime, int, long)>();
        foreach (var root in new[] { BackupRoot, OldBackupRoot }.Distinct())
            try
            {
                if (Directory.Exists(root))
                    foreach (var d in Directory.GetDirectories(root))
                        try
                        {
                            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(d, "manifest.json")));
                            var r = doc.RootElement;
                            list.Add((d, r.GetProperty("program").GetString(), r.GetProperty("when").GetDateTime(), r.GetProperty("items").GetArrayLength(), BackupPaths(d).Sum(p => Directory.Exists(p) ? DirSize(p) : File.Exists(p) ? new FileInfo(p).Length : 0)));
                        }
                        catch { }
            }
            catch { }
        return list.OrderByDescending(x => x.Item3).ToList();
    }

    /// <summary>Backed up files named in a manifest, limited to folders this cleaner creates for that same cleanup.</summary>
    static List<string> BackupPaths(string backupDir)
    {
        var stamp = Path.GetFileName(backupDir);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(backupDir, "manifest.json")));
        return doc.RootElement.GetProperty("items").EnumerateArray().Select(i => i.TryGetProperty("backup", out var b) ? b.GetString() : null)
            .Where(b => b != null && Path.GetFileName(b).StartsWith("files-") && Path.GetFileName(Path.GetDirectoryName(b)) == stamp && !b.Contains("..")).ToList();
    }

    /// <summary>Deletes a backup for good, which is what actually frees the disk space.</summary>
    public static string DeleteBackup(string backupDir)
    {
        try
        {
            var parent = Path.GetDirectoryName(backupDir);
            if (parent != BackupRoot && parent != OldBackupRoot) return "That isn't a cleaner backup.";
            foreach (var p in BackupPaths(backupDir))
            {
                if (Directory.Exists(p)) Directory.Delete(p, true); else if (File.Exists(p)) File.Delete(p);
                var holder = Path.GetDirectoryName(p);
                if (holder != backupDir && Directory.Exists(holder) && !Directory.EnumerateFileSystemEntries(holder).Any()) Directory.Delete(holder);
            }
            Directory.Delete(backupDir, true);
            return null;
        }
        catch { return "Some backup files are in use. Close other programs and try again."; }
    }

    public static string Undo(string backupDir)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(backupDir, "manifest.json")));
            int restored = 0, failed = 0;
            // reverse order: a data folder comes back before the cache folders that were inside it
            foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray().Reverse())
                try
                {
                    if (it.TryGetProperty("reg", out var reg))
                    {
                        var view = it.TryGetProperty("view", out var v) ? v.GetString() : "/reg:64";
                        if (File.Exists(reg.GetString()) && RunReg($"import \"{reg.GetString()}\" {view}") == 0) restored++; else failed++;
                        continue;
                    }
                    string from = it.GetProperty("from").GetString(), backup = it.GetProperty("backup").GetString();
                    // copies, so the backup stays; files that exist again are left alone
                    if (Directory.Exists(backup)) { CopyDir(backup, from, false); restored++; }
                    else if (File.Exists(backup)) { if (!File.Exists(from)) { Directory.CreateDirectory(Path.GetDirectoryName(from)); File.Copy(backup, from); } restored++; }
                    else if (Directory.Exists(from) || File.Exists(from)) restored++; // it was never moved
                    else failed++;
                }
                catch { failed++; }
            return failed == 0 ? null : $"{restored} came back, {failed} couldn't be restored.";
        }
        catch { return "That backup can't be read."; }
    }

    static string Reg(RegistryHive hive, RegistryView view, string sub, string name)
    {
        try { using var b = RegistryKey.OpenBaseKey(hive, view); using var k = b.OpenSubKey(sub); return k?.GetValue(name) as string; } catch { return null; }
    }

    // ---------------------------------------------------------------- helpers
    static string SafeToken(string s) => new(s.Where(c => char.IsLetterOrDigit(c)).ToArray());

    /// <summary>A name that is safe to use as one folder or key name, and isn't a shared Windows or vendor name.</summary>
    internal static bool IsPlainName(string n)
    {
        if (string.IsNullOrWhiteSpace(n) || n.Trim().Length < 3 || n.Trim('.', ' ').Length == 0) return false;
        if (n.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return false;
        return !new[] { "microsoft", "windows", "classes", "policies", "wow6432node", "clients", "packages", "temp", "programs", "startup", "common files", "package cache" }.Contains(n.Trim().ToLowerInvariant());
    }

    /// <summary>Name of another installed program that lives in the same folder or inside it, or null.</summary>
    internal static string SharedWith(string install, InstalledProgram p, IEnumerable<InstalledProgram> all)
    {
        var me = Norm(install);
        return all.FirstOrDefault(o => o.Id != p.Id && !string.IsNullOrWhiteSpace(o.InstallLocation) && (Norm(o.InstallLocation) + "\\").StartsWith(me + "\\"))?.Name;
    }

    static string Norm(string path) => path.Trim('"', ' ').Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();

    static bool IsProtected(string path)
    {
        string F(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var profile = F(Environment.SpecialFolder.UserProfile);
        string Sub(string root, string leaf) => string.IsNullOrEmpty(root) ? "" : root + "\\" + leaf;
        var whole = new[] // nothing inside these either
        {
            F(Environment.SpecialFolder.Windows), F(Environment.SpecialFolder.CommonProgramFiles), F(Environment.SpecialFolder.CommonProgramFilesX86),
            Sub(F(Environment.SpecialFolder.CommonApplicationData), "Microsoft"), Sub(F(Environment.SpecialFolder.LocalApplicationData), "Microsoft"),
            Sub(F(Environment.SpecialFolder.ApplicationData), "Microsoft"), Sub(F(Environment.SpecialFolder.ProgramFiles), "WindowsApps"), Store.Dir, Store.SafeDir,
        };
        var exact = new[] // not these, or anything that contains them
        {
            F(Environment.SpecialFolder.ProgramFiles), F(Environment.SpecialFolder.ProgramFilesX86), F(Environment.SpecialFolder.CommonApplicationData),
            F(Environment.SpecialFolder.LocalApplicationData), F(Environment.SpecialFolder.ApplicationData), profile, F(Environment.SpecialFolder.DesktopDirectory),
            F(Environment.SpecialFolder.MyDocuments), F(Environment.SpecialFolder.MyPictures), F(Environment.SpecialFolder.MyMusic), F(Environment.SpecialFolder.MyVideos),
            Sub(profile, "Downloads"), Sub(profile, "Saved Games"), Sub(profile, "AppData\\LocalLow"), Sub(F(Environment.SpecialFolder.MyDocuments), "My Games"), Sub(F(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };
        // the Start Menu lives under ...\Microsoft\Windows, so the program's own folder there is allowed
        var start = new[] { F(Environment.SpecialFolder.CommonPrograms), F(Environment.SpecialFolder.Programs) };
        return IsProtected(path, whole, exact, start);
    }

    internal static bool IsProtected(string path, string[] whole, string[] exact, string[] allowInside)
    {
        var p = Norm(path);
        if (p.Contains("\\..") || p.Length < 5 || p.Count(c => c == '\\') < 1) return true;
        bool Any(string[] set, Func<string, bool> t) => set.Where(x => !string.IsNullOrEmpty(x)).Select(Norm).Any(t);
        if (Any(whole.Concat(exact).Concat(allowInside).ToArray(), g => p == g || (g + "\\").StartsWith(p + "\\"))) return true;
        if (Any(allowInside, g => p.StartsWith(g + "\\"))) return false;
        return Any(whole, g => p.StartsWith(g + "\\"));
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
            CopyDir(from, to, true);
            Directory.Delete(from, true);
        }
    }

    static void CopyDir(string from, string to, bool overwrite)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
        {
            var d = Path.Combine(to, Path.GetFileName(f));
            if (overwrite || !File.Exists(d)) File.Copy(f, d, overwrite);
        }
        foreach (var d in Directory.GetDirectories(from).Where(d => (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)), overwrite);
    }

    static string ViewFlag(RegistryView v) => v == RegistryView.Registry32 ? "/reg:32" : "/reg:64";

    static void DeleteRegKey(Leftover it)
    {
        using var b = RegistryKey.OpenBaseKey(it.Hive, it.View);
        var parent = it.RegSub[..it.RegSub.LastIndexOf('\\')];
        var leaf = it.RegSub[(it.RegSub.LastIndexOf('\\') + 1)..];
        using var pk = b.OpenSubKey(parent, true);
        pk?.DeleteSubKeyTree(leaf, false);
    }

    static int RunReg(string args) => RunTool("reg.exe", args);

    static int RunTool(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(WinTool.Path(exe), args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return -1; }
            return p.ExitCode;
        }
        catch { return -1; }
    }

    public static string RegLabel(RegistryHive h) => h switch { RegistryHive.LocalMachine => "HKLM", RegistryHive.CurrentUser => "HKCU", RegistryHive.ClassesRoot => "HKCR", RegistryHive.Users => "HKU", _ => h.ToString() };
    public static string FmtSize(long b) => b <= 0 ? "" : b >= 1073741824 ? $"{b / 1073741824.0:0.#} GB" : b >= 1048576 ? $"{b / 1048576.0:0.#} MB" : b >= 1024 ? $"{b / 1024.0:0} KB" : $"{b} B";
}
