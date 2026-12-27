using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HwidChecker;

/// <summary>One collected identifier. Component = sidebar screen, Group = sub-heading inside it.</summary>
public record HwItem(string Component, string Group, string Name, string Value)
{
    public string Key => Component + "\u001f" + Group + "\u001f" + Name;
}

public enum RowStatus { Same, Changed, New, Missing }

public class DiffRow
{
    public HwItem Item;          // identity (current item, or baseline item if missing)
    public string Current;       // "(missing)" style handled by status
    public string Baseline;      // null when New
    public RowStatus Status;
    public bool IsChange => Status != RowStatus.Same;
}

public class BaselineItem
{
    public string C { get; set; }
    public string G { get; set; }
    public string N { get; set; }
    public string V { get; set; }
}

public class Baseline
{
    public int Version { get; set; } = 2;
    public DateTime Saved { get; set; }
    public List<BaselineItem> Items { get; set; } = new();

    public Dictionary<string, BaselineItem> Map()
    {
        var d = new Dictionary<string, BaselineItem>();
        foreach (var i in Items) d.TryAdd(i.C + "\u001f" + i.G + "\u001f" + i.N, i);
        return d;
    }
}

public static class EventTypes
{
    public const string New = "New", Changed = "Changed", Missing = "Removed", Restored = "Restored", BaselineSaved = "Baseline saved";
    public static readonly string[] All = { New, Changed, Missing, Restored, BaselineSaved };
}

public class HistoryEvent
{
    public DateTime Time { get; set; }
    public string Type { get; set; }
    public string Component { get; set; }
    public string Group { get; set; }
    public string Name { get; set; }
    public string Old { get; set; }
    public string New { get; set; }
    public int Count { get; set; }

    public string Key => Component + "\u001f" + Group + "\u001f" + Name;
    public bool IsChange => Type != EventTypes.BaselineSaved;
    public string Details => Type == EventTypes.BaselineSaved ? $"{Count} identifiers" : $"{Group} · {Name}";
}

public class AppSettings
{
    public bool LiveMonitoring { get; set; } = true;
    public int IntervalSeconds { get; set; } = 10;
    public bool ScanOnLaunch { get; set; } = true;
    public int HistoryDays { get; set; } = 30;      // 0 = forever
    public string ExportFormat { get; set; } = "txt"; // txt | csv | json
    public bool MaskExports { get; set; } = true;
    public int AutoLockMinutes { get; set; } = 15;   // 0 = never
    // general
    public bool LaunchWithWindows { get; set; }
    public bool MinimizeToTray { get; set; }
    public bool RememberWindow { get; set; } = true;
    public int WindowX { get; set; }
    public int WindowY { get; set; }
    public int WindowW { get; set; }
    public int WindowH { get; set; }
    public bool WindowMaximized { get; set; }
    // monitoring
    public bool Notifications { get; set; } = true;
    // updates
    public bool AutoUpdate { get; set; } = true;          // check + download automatically
    public string LastSeenVersion { get; set; }           // for the one-time "What's new" after an update
    // appearance
    public string Theme { get; set; } = "dark";          // dark | light | system
    public string Density { get; set; } = "comfortable"; // comfortable | compact
    public int Scale { get; set; }                       // percent; 0 = automatic
    public bool ReducedMotion { get; set; }
    // privacy
    public bool MaskOnScreen { get; set; }
    public int ClipboardClearSeconds { get; set; }       // 0 = never
    // table layout (fractions of table width)
    public float ColIdent { get; set; } = 0.2748f;
    public float ColStatus { get; set; } = 0.1378f;

    public static readonly int[] Intervals = { 2, 5, 10, 30, 60 };
    public static readonly int[] HistoryOptions = { 7, 30, 90, 365, 0 };
    public static readonly string[] Formats = { "txt", "csv", "json" };
    public static readonly int[] AutoLockOptions = { 0, 5, 15, 30, 60 };
    public static readonly string[] Themes = { "dark", "light", "system" };
    public static string ThemeLabel(string t) => t switch { "light" => "Light", "system" => "Use system setting", _ => "Dark" };
    public static readonly string[] Densities = { "comfortable", "compact" };
    public static string DensityLabel(string d) => d == "compact" ? "Compact" : "Comfortable";
    public static readonly int[] Scales = { 0, 90, 100, 110, 125, 150 };
    public static string ScaleLabel(int s) => s == 0 ? "Automatic" : $"{s}%";
    public static readonly int[] ClipboardOptions = { 0, 30, 60, 120 };
    public static string ClipboardLabel(int s) => s == 0 ? "Never" : s < 60 ? $"After {s} seconds" : s == 60 ? "After 1 minute" : $"After {s / 60} minutes";
    public static string AutoLockLabel(int m) => m == 0 ? "Never" : m == 60 ? "1 hour" : $"{m} minutes";

    public static string IntervalShort(int s) => s < 60 ? $"Every {s}s" : $"Every {s / 60}m";
    public static string IntervalLong(int s) => s < 60 ? $"{s} seconds" : s == 60 ? "1 minute" : $"{s / 60} minutes";
    public static string HistoryLabel(int d) => d == 0 ? "Forever" : d == 365 ? "1 year" : $"{d} days";
    public static string FormatLabel(string f) => f switch { "csv" => "CSV (.csv)", "json" => "JSON (.json)", _ => "Text (.txt)" };
}

/// <summary>All persisted state in %LOCALAPPDATA%\HWIDChecker.</summary>
public static class Store
{
    public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HWIDChecker");

    /// <summary>
    /// Admin-only folder for files the elevated app later runs or imports (updates, registry backups). Anything in the
    /// user's own AppData could be swapped by a normal program and would then run with administrator rights.
    /// </summary>
    public static string SafeDir = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) is { Length: > 0 } pf ? Path.Combine(pf, "HWID Checker") : Dir;

    /// <summary>Writes through a temporary file, so a crash or power cut can't leave a half written file behind.</summary>
    public static void WriteSafe(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, true);
    }

    static string BaselinePath => Path.Combine(Dir, "baseline.json");
    static string HistoryPath => Path.Combine(Dir, "history.json");
    static string SettingsPath => Path.Combine(Dir, "settings.json");
    static string LogPath => Path.Combine(Dir, "changes.log");
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    /// <summary>Loads the baseline. Returns legacy=true for the v1 format (flat "Category | Name" dictionary).</summary>
    public static Baseline LoadBaseline(out bool legacy)
    {
        legacy = false;
        try
        {
            if (!File.Exists(BaselinePath)) return null;
            var json = File.ReadAllText(BaselinePath);
            var node = JsonNode.Parse(json);
            if (node?["Items"] is JsonObject) { legacy = true; return null; }
            return JsonSerializer.Deserialize<Baseline>(json);
        }
        catch { return null; }
    }

    public static void SaveBaseline(Baseline b)
    {
        Directory.CreateDirectory(Dir);
        if (File.Exists(BaselinePath))
        {
            // keep the previous baseline file next to it, so nothing is ever silently lost
            try { File.Copy(BaselinePath, Path.Combine(Dir, "baseline.previous.json"), true); } catch { }
        }
        WriteSafe(BaselinePath, JsonSerializer.Serialize(b, Opt));
    }

    public static List<HistoryEvent> LoadHistory()
    {
        try
        {
            var list = File.Exists(HistoryPath) ? JsonSerializer.Deserialize<List<HistoryEvent>>(File.ReadAllText(HistoryPath)) ?? new() : new();
            foreach (var e in list) if (e.Type == "Missing") e.Type = EventTypes.Missing; // v1 name
            return list;
        }
        catch { return new(); }
    }

    public static void SaveHistory(List<HistoryEvent> h)
    {
        try { Directory.CreateDirectory(Dir); WriteSafe(HistoryPath, JsonSerializer.Serialize(h, Opt)); } catch { }
    }

    static string ReportedPath => Path.Combine(Dir, "reported.json");
    public static Dictionary<string, HistoryEvent> LoadReported()
    {
        try { return File.Exists(ReportedPath) ? JsonSerializer.Deserialize<List<HistoryEvent>>(File.ReadAllText(ReportedPath)).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.Last()) : null; }
        catch { return null; }
    }
    public static void SaveReported(Dictionary<string, HistoryEvent> r)
    {
        try { Directory.CreateDirectory(Dir); WriteSafe(ReportedPath, JsonSerializer.Serialize(r.Values.ToList(), Opt)); } catch { }
    }

    public static AppSettings LoadSettings()
    {
        try { return File.Exists(SettingsPath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new() : new(); }
        catch { return new(); }
    }

    public static void SaveSettings(AppSettings s)
    {
        try { Directory.CreateDirectory(Dir); WriteSafe(SettingsPath, JsonSerializer.Serialize(s, Opt)); } catch { }
    }

    /// <summary>Plain-text log kept for compatibility with v1.</summary>
    public static void AppendTextLog(IEnumerable<HistoryEvent> events)
    {
        var sb = new StringBuilder();
        foreach (var e in events)
        {
            if (e.Type == EventTypes.BaselineSaved) sb.Append($"=== {e.Time:yyyy-MM-dd HH:mm:ss} baseline saved ({e.Count} identifiers) ===\r\n");
            else sb.Append($"[{e.Time:yyyy-MM-dd HH:mm:ss}] [{e.Type}] {e.Component} | {e.Group} | {e.Name}\r\n    was: {e.Old ?? "-"}\r\n    now: {e.New ?? "-"}\r\n");
        }
        if (sb.Length == 0) return;
        try { Directory.CreateDirectory(Dir); File.AppendAllText(LogPath, sb.ToString()); } catch { }
    }
}
