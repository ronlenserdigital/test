using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HwidChecker;

public class Baseline
{
    public DateTime Saved { get; set; }
    public Dictionary<string, string> Items { get; set; } = new();
}

public class MainForm : Form
{
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HWIDChecker");
    static readonly string BaselinePath = Path.Combine(Dir, "baseline.json");
    static readonly string LogPath = Path.Combine(Dir, "changes.log");

    static readonly Color Bg = Color.FromArgb(18, 18, 22), Panel2 = Color.FromArgb(28, 28, 34),
        Fg = Color.FromArgb(230, 230, 235), Green = Color.FromArgb(60, 200, 110),
        Red = Color.FromArgb(235, 70, 70), Orange = Color.FromArgb(240, 160, 40), Gray = Color.FromArgb(140, 140, 150);

    readonly ListView list = new();
    readonly Label status = new(), info = new();
    readonly CheckBox monitor = new();
    readonly CheckBox onlyChanges = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 10000 };
    Baseline baseline;
    List<HwItem> current = new();
    string lastLoggedSig = "";
    bool scanning;

    public MainForm()
    {
        Text = "HWID Checker";
        Size = new Size(1200, 760);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Bg; ForeColor = Fg;
        Font = new Font("Segoe UI", 9.5f);

        status.Dock = DockStyle.Top; status.Height = 54;
        status.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
        status.TextAlign = ContentAlignment.MiddleCenter;
        status.Text = "Scanning...";

        info.Dock = DockStyle.Top; info.Height = 26;
        info.TextAlign = ContentAlignment.MiddleCenter; info.ForeColor = Gray;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, BackColor = Panel2, Padding = new Padding(6) };
        bar.Controls.Add(Btn("Rescan", async (_, _) => await Scan()));
        bar.Controls.Add(Btn("Save as Baseline", (_, _) => SaveBaseline()));
        bar.Controls.Add(Btn("Copy All", (_, _) => CopyAll()));
        bar.Controls.Add(Btn("Export .txt", (_, _) => Export()));
        bar.Controls.Add(Btn("Open Change Log", (_, _) => OpenLog()));
        monitor.Text = "Live monitor (10s)"; monitor.AutoSize = true; monitor.Checked = true;
        monitor.Margin = new Padding(14, 8, 4, 0);
        monitor.CheckedChanged += (_, _) => timer.Enabled = monitor.Checked;
        onlyChanges.Text = "Show changes only"; onlyChanges.AutoSize = true;
        onlyChanges.Margin = new Padding(14, 8, 4, 0);
        onlyChanges.CheckedChanged += (_, _) => Render();
        bar.Controls.Add(monitor); bar.Controls.Add(onlyChanges);

        list.Dock = DockStyle.Fill; list.View = View.Details; list.FullRowSelect = true;
        list.BackColor = Bg; list.ForeColor = Fg; list.BorderStyle = BorderStyle.None;
        list.Font = new Font("Consolas", 10f);
        list.Columns.Add("Category", 140); list.Columns.Add("Identifier", 280);
        list.Columns.Add("Current Value", 330); list.Columns.Add("Baseline Value", 330); list.Columns.Add("Status", 90);
        list.KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.C) CopySelected(); };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Copy selected", null, (_, _) => CopySelected());
        list.ContextMenuStrip = menu;

        Controls.Add(list); Controls.Add(bar); Controls.Add(info); Controls.Add(status);

        timer.Tick += async (_, _) => await Scan();
        Shown += async (_, _) => { await Scan(); timer.Enabled = monitor.Checked; };
    }

    Button Btn(string text, EventHandler h)
    {
        var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(45, 45, 55), ForeColor = Fg, Height = 30 };
        b.FlatAppearance.BorderColor = Color.FromArgb(70, 70, 85);
        b.Click += h;
        return b;
    }

    async Task Scan()
    {
        if (scanning) return;
        scanning = true;
        try
        {
            current = await Task.Run(Collector.Collect);
            baseline ??= LoadBaseline();
            if (baseline == null) { SaveBaseline(silent: true); }
            Render();
            LogChanges();
        }
        finally { scanning = false; }
    }

    enum St { Same, Changed, New, Missing }

    List<(string Cat, string Name, string Cur, string Base, St S)> Diff()
    {
        var rows = new List<(string, string, string, string, St)>();
        var b = baseline?.Items ?? new();
        var seen = new HashSet<string>();
        foreach (var it in current)
        {
            if (!seen.Add(it.Key)) continue;
            if (!b.TryGetValue(it.Key, out var bv)) rows.Add((it.Category, it.Name, it.Value, "-", St.New));
            else rows.Add((it.Category, it.Name, it.Value, bv, bv == it.Value ? St.Same : St.Changed));
        }
        foreach (var kv in b.Where(kv => !seen.Contains(kv.Key)))
        {
            var p = kv.Key.Split(" | ", 2);
            rows.Add((p[0], p.Length > 1 ? p[1] : "", "(missing)", kv.Value, St.Missing));
        }
        return rows;
    }

    void Render()
    {
        var rows = Diff();
        int changed = rows.Count(r => r.S != St.Same);

        list.BeginUpdate();
        list.Items.Clear();
        foreach (var r in rows.OrderBy(r => r.S == St.Same).ThenBy(r => r.Cat))
        {
            if (onlyChanges.Checked && r.S == St.Same) continue;
            var lv = new ListViewItem(new[] { r.Cat, r.Name, r.Cur, r.Base, r.S.ToString().ToUpper() });
            lv.ForeColor = r.S switch { St.Changed => Red, St.Missing => Red, St.New => Orange, _ => Fg };
            if (r.S == St.Same) lv.SubItems[4].Text = "OK";
            list.Items.Add(lv);
        }
        list.EndUpdate();

        if (changed == 0)
        {
            status.Text = "NO CHANGES - HWIDs MATCH BASELINE";
            status.BackColor = Color.FromArgb(20, 60, 35); status.ForeColor = Green;
        }
        else
        {
            status.Text = $"{changed} HWID CHANGE(S) DETECTED";
            status.BackColor = Color.FromArgb(70, 20, 20); status.ForeColor = Red;
        }
        info.Text = $"Fingerprint: {Fingerprint()}   |   {current.Count} identifiers   |   Baseline: {baseline?.Saved:yyyy-MM-dd HH:mm:ss}   |   Last scan: {DateTime.Now:HH:mm:ss}";
    }

    string Fingerprint()
    {
        var s = string.Join("\n", current.OrderBy(i => i.Key).Select(i => i.Key + "=" + i.Value));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..16];
    }

    void LogChanges()
    {
        var changes = Diff().Where(r => r.S != St.Same).ToList();
        var sig = string.Join("\n", changes.Select(c => $"{c.Cat}|{c.Name}|{c.Cur}"));
        if (sig == lastLoggedSig) return;
        lastLoggedSig = sig;
        if (changes.Count == 0) return;
        var sb = new StringBuilder($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} — {changes.Count} change(s) ===\r\n");
        foreach (var c in changes)
            sb.Append($"[{c.S}] {c.Cat} | {c.Name}\r\n    was: {c.Base}\r\n    now: {c.Cur}\r\n");
        try { Directory.CreateDirectory(Dir); File.AppendAllText(LogPath, sb + "\r\n"); } catch { }
    }

    Baseline LoadBaseline()
    {
        try { return File.Exists(BaselinePath) ? JsonSerializer.Deserialize<Baseline>(File.ReadAllText(BaselinePath)) : null; }
        catch { return null; }
    }

    void SaveBaseline(bool silent = false)
    {
        if (!silent && MessageBox.Show("Replace the baseline with the CURRENT values?\nFuture scans will compare against these.",
                "Save Baseline", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        baseline = new Baseline { Saved = DateTime.Now };
        foreach (var it in current) baseline.Items.TryAdd(it.Key, it.Value);
        Directory.CreateDirectory(Dir);
        File.WriteAllText(BaselinePath, JsonSerializer.Serialize(baseline, new JsonSerializerOptions { WriteIndented = true }));
        lastLoggedSig = "";
        Render();
    }

    string AsText() =>
        $"HWID Checker report — {DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\nFingerprint: {Fingerprint()}\r\n\r\n" +
        string.Join("\r\n", Diff().Select(r => $"[{(r.S == St.Same ? "OK" : r.S.ToString().ToUpper())}] {r.Cat} | {r.Name}: {r.Cur}" + (r.S == St.Same ? "" : $"   (baseline: {r.Base})")));

    void CopyAll() { Clipboard.SetText(AsText()); }

    void CopySelected()
    {
        var t = string.Join("\r\n", list.SelectedItems.Cast<ListViewItem>().Select(i => $"{i.SubItems[0].Text} | {i.SubItems[1].Text}: {i.SubItems[2].Text}"));
        if (t.Length > 0) Clipboard.SetText(t);
    }

    void Export()
    {
        using var d = new SaveFileDialog { FileName = $"hwid_{DateTime.Now:yyyyMMdd_HHmmss}.txt", Filter = "Text|*.txt" };
        if (d.ShowDialog() == DialogResult.OK) File.WriteAllText(d.FileName, AsText());
    }

    void OpenLog()
    {
        Directory.CreateDirectory(Dir);
        if (!File.Exists(LogPath)) File.WriteAllText(LogPath, "");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(LogPath) { UseShellExecute = true });
    }
}

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
