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

    public int ChangeCount => Rows.Count(r => r.IsChange);
    public int UnchangedCount => Rows.Count(r => !r.IsChange);
    public int ChangesIn(string component) => Rows.Count(r => r.IsChange && r.Item.Component == component);

    public void Load()
    {
        Settings = Store.LoadSettings();
        History = Store.LoadHistory();
        Baseline = Store.LoadBaseline(out var legacy);
        if (legacy) Baseline = null; // v1 format: re-baselined on first scan (old file kept as baseline.previous.json)
    }

    /// <summary>Applies a fresh scan: creates a baseline if none, diffs, and records history transitions.</summary>
    public List<HistoryEvent> ApplyScan(List<HwItem> items, DateTime when)
    {
        Current = items;
        LastScan = when;
        Fingerprint = ComputeFingerprint(items);
        if (Baseline == null) SaveBaseline(when);
        ComputeDiff();
        var ev = RecordTransitions(when);
        if (ev.Count > 0 && Persist)
        {
            Store.SaveHistory(Prune());
            Store.AppendTextLog(ev);
        }
        return ev;
    }

    public void SaveBaseline(DateTime when)
    {
        Baseline = new Baseline { Saved = when };
        var seen = new HashSet<string>();
        foreach (var it in Current)
            if (seen.Add(it.Key)) Baseline.Items.Add(new BaselineItem { C = it.Component, G = it.Group, N = it.Name, V = it.Value });
        var e = new HistoryEvent { Time = when, Type = EventTypes.BaselineSaved, Component = "All hardware", Count = Baseline.Items.Count };
        History.Add(e);
        if (Persist)
        {
            Store.SaveBaseline(Baseline);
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

    /// <summary>Logs each identifier's state change once (survives restarts: compares against history since the baseline).</summary>
    List<HistoryEvent> RecordTransitions(DateTime when)
    {
        var added = new List<HistoryEvent>();
        var since = Baseline?.Saved ?? DateTime.MinValue;
        var last = new Dictionary<string, HistoryEvent>();
        foreach (var e in History)
            if (e.IsChange && e.Time >= since) last[e.Key] = e;

        foreach (var r in Rows)
        {
            last.TryGetValue(r.Item.Key, out var prev);
            if (r.IsChange)
            {
                var type = r.Status switch { RowStatus.New => EventTypes.New, RowStatus.Missing => EventTypes.Missing, _ => EventTypes.Changed };
                if (prev != null && prev.Type == type && prev.New == r.Current) continue;
                added.Add(new HistoryEvent { Time = when, Type = type, Component = r.Item.Component, Group = r.Item.Group, Name = r.Item.Name, Old = r.Baseline, New = r.Current });
            }
            else if (prev != null && prev.Type != EventTypes.Restored)
            {
                added.Add(new HistoryEvent { Time = when, Type = EventTypes.Restored, Component = r.Item.Component, Group = r.Item.Group, Name = r.Item.Name, Old = prev.New, New = r.Current });
            }
        }
        History.AddRange(added);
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
