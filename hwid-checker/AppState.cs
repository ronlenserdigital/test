using System.Security.Cryptography;
using System.Text;

namespace HwidChecker;

/// <summary>Scan results, baseline comparison and change history. UI-independent.</summary>
public class AppState
{
    public List<HwItem> Current = new();
    public Baseline Baseline;
    public List<DiffRow> Rows = new();
    public List<HistoryEvent> History = new();
    public AppSettings Settings = new();
    public DateTime? LastScan;
    public string Fingerprint = "----";
    public bool Persist = true;   // false in QC preview mode (never touches disk)
    public long LastScanMs;
    public List<string> ScanErrors = new();
    /// <summary>Changes already logged and announced, by identifier. Separate from History, so clearing or trimming that doesn't announce them again.</summary>
    public Dictionary<string, HistoryEvent> Reported = new();
    int failedScans;
    /// <summary>Raise when an update adds identifiers, and list them in <see cref="AdoptNewRows"/>.</summary>
    const int BaselineVersion = 3;

    public int ChangeCount => Rows.Count(r => r.IsChange);
    public int UnchangedCount => Rows.Count(r => !r.IsChange);
    public int ChangesIn(string component) => Rows.Count(r => r.IsChange && r.Item.Component == component);

    public void Load()
    {
        Settings = Store.LoadSettings();
        History = Store.LoadHistory();
        Baseline = Store.LoadBaseline(out var legacy);
        if (legacy) Baseline = null; // v1 format: re-baselined on first scan (old file kept as baseline.previous.json)
        Reported = Store.LoadReported();
        if (Reported == null) // first run of a version that has this file
        {
            Reported = new();
            foreach (var e in History) if (e.IsChange && Baseline != null && e.Time >= Baseline.Saved) { if (e.Type == EventTypes.Restored) Reported.Remove(e.Key); else Reported[e.Key] = e; }
        }
    }

    /// <summary>Applies a fresh scan: creates a baseline if none, diffs, and records history transitions.</summary>
    public List<HistoryEvent> ApplyScan(List<HwItem> items, DateTime when)
    {
        // Windows sometimes fails to answer once. Keep the last values for a couple of scans instead of reporting them as removed.
        failedScans = ScanErrors.Count > 0 ? failedScans + 1 : 0;
        if (failedScans is 1 or 2 && Current.Count > 0)
        {
            var have = items.Select(i => i.Key).ToHashSet();
            items = items.Concat(Current.Where(i => !have.Contains(i.Key))).ToList();
        }
        Current = items;
        LastScan = when;
        Fingerprint = ComputeFingerprint(items);
        if (Baseline == null) SaveBaseline(when);
        else AdoptNewRows();
        ComputeDiff();
        var ev = RecordTransitions(when);
        if (ev.Count > 0 && Persist)
        {
            Store.SaveHistory(Prune());
            Store.AppendTextLog(ev);
        }
        return ev;
    }

    /// <summary>Identifiers added by an app update aren't hardware changes: they join an older baseline quietly.</summary>
    void AdoptNewRows()
    {
        if (Baseline.Version >= BaselineVersion) return;
        var have = Baseline.Map();
        foreach (var i in Current.Where(i => i.Component == "System" && i.Group == "Security" && !have.ContainsKey(i.Key)))
        {
            Baseline.Items.Add(new BaselineItem { C = i.Component, G = i.Group, N = i.Name, V = i.Value });
            Reported.Remove(i.Key);
        }
        Baseline.Version = BaselineVersion;
        if (Persist) { Store.SaveBaseline(Baseline); Store.SaveReported(Reported); }
    }

    public void SaveBaseline(DateTime when)
    {
        Baseline = new Baseline { Saved = when, Version = BaselineVersion };
        Reported.Clear();
        var seen = new HashSet<string>();
        foreach (var it in Current)
            if (seen.Add(it.Key)) Baseline.Items.Add(new BaselineItem { C = it.Component, G = it.Group, N = it.Name, V = it.Value });
        var e = new HistoryEvent { Time = when, Type = EventTypes.BaselineSaved, Component = "All hardware", Count = Baseline.Items.Count };
        History.Add(e);
        if (Persist)
        {
            Store.SaveBaseline(Baseline);
            Store.SaveReported(Reported);
            Store.SaveHistory(Prune());
            Store.AppendTextLog(new[] { e });
        }
        ComputeDiff();
    }

    public void ComputeDiff()
    {
        var rows = new List<DiffRow>();
        var b = Baseline?.Map() ?? new();
        var seen = new HashSet<string>();
        foreach (var it in Current)
        {
            if (!seen.Add(it.Key)) continue;
            if (!b.TryGetValue(it.Key, out var bv)) rows.Add(new DiffRow { Item = it, Current = it.Value, Baseline = null, Status = RowStatus.New });
            else rows.Add(new DiffRow { Item = it, Current = it.Value, Baseline = bv.V, Status = bv.V == it.Value ? RowStatus.Same : RowStatus.Changed });
        }
        foreach (var kv in b)
            if (!seen.Contains(kv.Key))
            {
                var bi = kv.Value;
                rows.Add(new DiffRow { Item = new HwItem(bi.C, bi.G, bi.N, bi.V), Current = null, Baseline = bi.V, Status = RowStatus.Missing });
            }
        Rows = rows;
    }

    /// <summary>Logs each identifier's state change once (survives restarts).</summary>
    List<HistoryEvent> RecordTransitions(DateTime when)
    {
        var added = new List<HistoryEvent>();
        foreach (var r in Rows)
        {
            Reported.TryGetValue(r.Item.Key, out var prev);
            if (r.IsChange)
            {
                var type = r.Status switch { RowStatus.New => EventTypes.New, RowStatus.Missing => EventTypes.Missing, _ => EventTypes.Changed };
                if (prev != null && prev.Type == type && prev.New == r.Current) continue;
                added.Add(Reported[r.Item.Key] = new HistoryEvent { Time = when, Type = type, Component = r.Item.Component, Group = r.Item.Group, Name = r.Item.Name, Old = r.Baseline, New = r.Current });
            }
            else if (prev != null)
            {
                Reported.Remove(r.Item.Key);
                added.Add(new HistoryEvent { Time = when, Type = EventTypes.Restored, Component = r.Item.Component, Group = r.Item.Group, Name = r.Item.Name, Old = prev.New, New = r.Current });
            }
        }
        History.AddRange(added);
        if (added.Count > 0 && Persist) Store.SaveReported(Reported);
        return added;
    }

    public List<HistoryEvent> Prune()
    {
        if (Settings.HistoryDays > 0)
        {
            var cutoff = DateTime.Now.AddDays(-Settings.HistoryDays);
            History.RemoveAll(e => e.Time < cutoff);
        }
        return History;
    }

    public void ClearHistory()
    {
        History.Clear();
        if (Persist) Store.SaveHistory(History);
    }

    public static string ComputeFingerprint(List<HwItem> items)
    {
        var s = string.Join("\n", items.OrderBy(i => i.Key, StringComparer.Ordinal).Select(i => i.Key + "=" + i.Value));
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..16];
        return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }
}
