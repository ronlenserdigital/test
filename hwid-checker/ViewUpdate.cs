namespace HwidChecker;

/// <summary>Update indicator in the title bar, the update dialog and the one-time "What's new" dialog.</summary>
public partial class Shell
{
    public Action UpdateCheckRequested, UpdateDownloadRequested, UpdateRestartRequested;

    internal static string UpdateStatusText() => Updater.State switch
    {
        UpdateState.Disabled => "Updates are turned off in this build",
        UpdateState.Checking => "Checking for updates…",
        UpdateState.UpToDate => "Up to date" + (Updater.LastCheck.HasValue ? $" · checked {FmtTime(Updater.LastCheck.Value)}" : ""),
        UpdateState.Available => $"Version {Updater.LatestVersion} is available",
        UpdateState.Downloading => $"Downloading version {Updater.LatestVersion}… {Updater.Percent}%",
        UpdateState.Ready => $"Version {Updater.LatestVersion} is ready. Restart to install.",
        UpdateState.Error => Updater.Error ?? "Update check failed",
        _ => "Not checked yet",
    };

    void PaintUpdatePill(Graphics g)
    {
        if (Updater.State is not (UpdateState.Available or UpdateState.Downloading or UpdateState.Ready)) return;
        string text = Updater.State switch
        {
            UpdateState.Available => $"Update {Updater.LatestVersion} available",
            UpdateState.Downloading => $"Downloading update · {Updater.Percent}%",
            _ => "Restart to update",
        };
        var f = T.F(16f, FontStyle.Bold);
        float w = D.W(text, f) + 46, h = 30;
        var r = new RectangleF(LW - 62 * 3 - 14 - w, (TitleH - h) / 2, w, h);
        float hv = H("upd:pill");
        D.Fill(g, r, D.Mix(D.Alpha(T.P.Cyan, 34), D.Alpha(T.P.Cyan, 60), hv), h / 2);
        Icons.Draw(g, Updater.State == UpdateState.Ready ? Ic.Refresh : Ic.Download, r.X + 18, r.Y + h / 2, 17, T.P.Cyan, 1.9f);
        D.Text(g, text, f, T.P.Cyan, r.X + 32, r.Y + h / 2);
        if (Updater.State == UpdateState.Downloading)
            D.Fill(g, new RectangleF(r.X + 14, r.Bottom - 4, (w - 28) * Updater.Percent / 100f, 2), T.P.Cyan, 1);
        var hit = AddHit(r, "upd:pill", ShowUpdateDialog);
        hit.Radius = h / 2; hit.Tooltip = "View patch notes";
    }

    public void ShowUpdateDialog()
    {
        var ready = Updater.State == UpdateState.Ready;
        var title = ready ? $"Version {Updater.LatestVersion} is ready to install" : $"HWID Checker {Updater.LatestVersion} is available";
        var buttons = new List<ModalButton> { new() { Text = "Later" } };
        if (ready) buttons.Add(new ModalButton { Text = "Restart and update", Primary = true, Act = () => UpdateRestartRequested?.Invoke() });
        else if (Updater.State == UpdateState.Available) buttons.Add(new ModalButton { Text = "Download update", Primary = true, Act = () => UpdateDownloadRequested?.Invoke() });
        var notes = Updater.ParseNotes(Updater.Notes);
        ShowModal(title, Ic.Download, (g, x, y, w) =>
        {
            float y0 = y;
            var sub = $"You have version {AppInfo.Version}." + (Updater.Size > 0 ? $"  Download size {Updater.Size / 1048576.0:0} MB." : "") +
                      (ready ? "  HWID Checker will close and reopen." : "  It installs the next time HWID Checker starts.");
            foreach (var l in D.Wrap(sub, T.F(16.5f), w)) { D.Text(g, l, T.F(16.5f), T.Muted, x, y + 10); y += 24; }
            y += 10;
            D.Text(g, "What's new", T.F(17.5f, FontStyle.Bold), T.Text, x, y + 10); y += 32;
            y += NotesBlock(g, x, y, w, notes.Count > 0 ? notes : new() { ("No patch notes were published for this version.", false, false) });
            return y - y0;
        }, 640, buttons.ToArray());
    }

    /// <summary>Shown once after the app was updated.</summary>
    public void ShowWhatsNew()
    {
        var mine = AppInfo.ReleaseNotes.FirstOrDefault(n => n.version == AppInfo.Version);
        if (mine.notes == null) return;
        var notes = mine.notes.Select(n => (n, false, true)).ToList();
        ShowModal($"What's new in {AppInfo.Version}", Ic.Info, (g, x, y, w) => NotesBlock(g, x, y, w, notes), 640,
            new ModalButton { Text = "Got it", Primary = true });
    }

    float NotesBlock(Graphics g, float x, float y, float w, List<(string text, bool heading, bool bullet)> notes)
    {
        float y0 = y;
        var f = T.F(17f);
        foreach (var (text, heading, bullet) in notes)
        {
            if (heading) { y += 4; D.Text(g, text, T.F(17f, FontStyle.Bold), T.Text, x, y + 11, w); y += 28; continue; }
            float ix = bullet ? 20 : 0;
            if (bullet) using (var b = new SolidBrush(T.P.Cyan)) g.FillEllipse(b, x + 4, y + 9, 5, 5);
            foreach (var l in D.Wrap(text, f, w - ix)) { D.Text(g, l, f, T.Text2, x + ix, y + 11, w - ix); y += 24; }
            y += 4;
        }
        return y - y0;
    }
}
