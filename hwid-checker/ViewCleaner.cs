namespace HwidChecker;

/// <summary>
/// Game cleaner page: pick a game, see its caches, logs and leftovers (with the reason each matched), and remove the
/// ones you choose. Saves are listed separately and never selected. Everything is backed up first.
/// </summary>
public partial class Shell
{
    List<InstalledProgram> programs;
    InstalledProgram cleanTarget;
    List<Leftover> leftovers;
    bool progLoading, scanning2;
    string cleanBusy;

    public void LoadPrograms()
    {
        if (progLoading) return;
        progLoading = true; Invalidate();
        _ = Task.Run(() => { try { programs = CleanerControl.ListGames(); } catch { programs = new(); } })
            .ContinueWith(_ => { progLoading = false; try { BeginInvoke(() => Invalidate()); } catch { } });
    }

    string CleanSearch => cleanerSearch.Text.Trim();

    void SelectProgram(InstalledProgram p)
    {
        cleanTarget = p; leftovers = null;
        scroll[Page.Cleaner] = 0;
        cleanerSearch.Text = ""; cleanerSearch.Visible = false;
        Invalidate();
    }

    void ScanLeftovers()
    {
        if (cleanTarget == null || scanning2) return;
        scanning2 = true; Invalidate();
        var t = cleanTarget;
        _ = Task.Run(() => { try { return CleanerControl.FindLeftovers(t); } catch { return new List<Leftover>(); } })
            .ContinueWith(r => { scanning2 = false; try { BeginInvoke(() => { if (cleanTarget == t) { leftovers = r.Result; scroll[Page.Cleaner] = 0; } Invalidate(); }); } catch { } }); // ignore the result if another game was opened
    }

    void PaintCleaner(Graphics g)
    {
        float x0 = X0, x1 = X1;
        D.Text(g, "Cleaner", T.F(36.5f, FontStyle.Bold), T.Text, 317, 85);
        D.Text(g, "Clear game caches and the files old games leave behind. Your saves are never selected for you.", T.F(18.5f), T.Text2, 317, 125, x1 - 420);

        float top = 160, bottom = LH - StatusH - 8;
        if (cleanTarget == null) { PaintProgramPicker(g, x0, x1, top, bottom); return; }
        PaintCleanTarget(g, x0, x1, top, bottom);
    }

    // ---------------- step 1: pick a program ----------------
    void PaintProgramPicker(Graphics g, float x0, float x1, float top, float bottom)
    {
        if (programs == null && !progLoading) LoadPrograms();
        // search + restore button
        var sr = new RectangleF(x0, top, x1 - x0 - 180, 44);
        float scy = sr.Y + sr.Height / 2;
        D.Box(g, sr, T.InputBg, cleanerSearch.Focused ? T.InputBorderFocus : D.Mix(T.InputBorder, T.P.InputBorderHover, H("search:clean")), 7);
        Icons.Draw(g, Ic.Search, x0 + 27, scy, 23, T.Text2, 1.8f);
        AddHit(sr, "search:clean", () => ShowInput(cleanerSearch), false).Focusable = true;
        if (cleanerSearch.Text.Length == 0 && !cleanerSearch.Visible) D.Text(g, "Search games", T.F(19f), T.Muted, x0 + 53, scy);
        cleanerSearchRect = new RectangleF(x0 + 53, sr.Y, sr.Width - 70, sr.Height);
        SmallButton(g, new RectangleF(x1 - 168, top + 4, 168, 36), "clean:restore", "Backups", ShowRestore);

        var list = (programs ?? new()).Where(p => CleanSearch.Length == 0
            || (p.Name?.Contains(CleanSearch, StringComparison.OrdinalIgnoreCase) ?? false)
            || (p.Launcher?.Contains(CleanSearch, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();

        float hdrTop = top + 78, rowH = 54;
        var clip = g.Clip;
        g.SetClip(new RectangleF(x0 - 4, hdrTop, x1 - x0 + 8, bottom - hdrTop));
        float y = hdrTop - scroll[Page.Cleaner];
        if (progLoading && programs == null)
        {
            Icons.Draw(g, Ic.Refresh, x0 + (x1 - x0) / 2, hdrTop + 70, 32, T.P.Cyan, 2f, spin); Kick();
            D.Text(g, "Looking for games\u2026", T.F(18f), T.Muted, x0 + (x1 - x0) / 2, hdrTop + 120, x1 - x0, StringAlignment.Center);
        }
        foreach (var p in list)
        {
            if (y + rowH < hdrTop) { y += rowH; continue; }
            if (y > bottom) break;
            var rr = new RectangleF(x0, y, x1 - x0, rowH);
            bool hov = HoverRect(ClipRect(rr, hdrTop, bottom));
            D.Fill(g, rr, hov ? T.RowHover : T.Row);
            D.HLine(g, x0, x1, y + rowH - 1, T.RowLine);
            Icons.Draw(g, Ic.Database, x0 + 28, y + rowH / 2, 22, T.Icon, 1.6f);
            D.Text(g, p.Name, T.F(18.5f), T.Text, x0 + 56, y + rowH / 2 - 10, x1 - x0 - 360);
            D.Text(g, p.Orphans ? "Caches, mods and downloads Steam kept" : p.Launcher == "Other" ? p.Publisher ?? "Other game" : p.Launcher, T.F(15.5f), T.Muted, x0 + 56, y + rowH / 2 + 11, x1 - x0 - 360);
            if (p.SizeKb > 0) D.Text(g, CleanerControl.FmtSize(p.SizeKb * 1024), T.F(16f), T.Muted, x1 - 150, y + rowH / 2, 120, StringAlignment.Far);
            Icons.Draw(g, Ic.ChevronRight, x1 - 24, y + rowH / 2, 18, T.Muted, 1.6f);
            var prog = p;
            AddHit(ClipRect(rr, hdrTop, bottom), "prog:" + p.Id, () => SelectProgram(prog)).Radius = 2;
            y += rowH;
        }
        if (!progLoading && list.Count == 0)
            D.Text(g, programs?.Count == 0 ? "No games found." : $"No games match \u201c{CleanSearch}\u201d.", T.F(18f), T.Muted, x0 + (x1 - x0) / 2, hdrTop + 70, x1 - x0, StringAlignment.Center);
        g.Clip = clip;
        Scrollbar(g, hdrTop, bottom, Math.Max(0, (list.Count) * rowH));

        // sticky header line
        D.Text(g, programs == null ? "Games" : $"Games ({list.Count(p => !p.Orphans)})", T.F(16f, FontStyle.Bold), T.Muted, x0 + 2, hdrTop - 16);
    }

    // ---------------- step 2: the chosen program ----------------
    void PaintCleanTarget(Graphics g, float x0, float x1, float top, float bottom)
    {
        var p = cleanTarget;
        // back + header card
        SmallButton(g, new RectangleF(x0, top, 110, 36), "clean:back", "\u2039  Back", () => { cleanTarget = null; leftovers = null; LoadPrograms(); });

        float cardY = top + 48;
        var card = new RectangleF(x0, cardY, x1 - x0, 92);
        D.Box(g, card, T.SectionHeader, T.TableBorder, 8);
        Icons.Draw(g, Ic.Database, card.X + 38, cardY + 46, 30, T.Icon, 1.7f);
        D.Text(g, p.Name, T.F(22f, FontStyle.Bold), T.Text, card.X + 72, cardY + 32, x1 - x0 - 360);
        var meta = string.Join("   \u00b7   ", new[] { p.Launcher == "Other" ? p.Publisher : p.Launcher, p.Version != null ? "Version " + p.Version : null, p.SizeKb > 0 ? CleanerControl.FmtSize(p.SizeKb * 1024) : null }.Where(s => s != null));
        D.Text(g, meta, T.F(16.5f), T.Muted, card.X + 72, cardY + 60, x1 - x0 - 360);
        // step buttons on the card
        var scanBtn = new RectangleF(card.Right - 12 - 200, cardY + 26, 200, 40);
        Button(g, scanBtn, "clean:scan", Ic.Search, scanning2 ? "Scanning\u2026" : leftovers == null ? "Scan" : "Scan again", ScanLeftovers, leftovers == null, 30, 54, iconRotate: scanning2 ? spin : 0);
        if (!p.Orphans && (p.Launcher is "Steam" or "Epic Games" || p.UninstallString != null))
            SmallButton(g, new RectangleF(scanBtn.X - 12 - 190, cardY + 28, 190, 36), "clean:uninstall", "Uninstall game", RunUninstallerFlow);

        float listTop = cardY + 108;
        if (leftovers == null)
        {
            D.Text(g, "How this works", T.F(19f, FontStyle.Bold), T.Text, x0 + 2, listTop + 6);
            var steps = new[]
            {
                "1.  Scan to see this game's caches, logs, crash files and saves.",
                "2.  Keeping the game? Remove the ticked items. The game makes new caches when you play.",
                "3.  Done with it? Click Uninstall game first, then scan again to find what it left behind.",
                "4.  Everything goes to a backup first. Delete the backup later to free the space.",
            };
            float sy = listTop + 42;
            foreach (var st in steps) { D.Text(g, st, T.F(17.5f), T.Text2, x0 + 6, sy, x1 - x0 - 12); sy += 32; }
            var tipR = new RectangleF(x0, sy + 14, x1 - x0, 58);
            D.Box(g, tipR, T.P.InfoBg, T.P.InfoBorder, 8);
            Icons.Draw(g, Ic.Info, tipR.X + 28, tipR.Y + 29, 20, T.P.Cyan, 1.7f);
            D.Text(g, "Saves are shown on their own and are never ticked for you. Shared anti-cheat software is left alone.", T.F(17f), T.Text, tipR.X + 54, tipR.Y + 29, tipR.Width - 70);
            scrollArea[Page.Cleaner] = (listTop, bottom, 0);
            return;
        }

        PaintLeftovers(g, x0, x1, listTop, bottom);
    }

    void PaintLeftovers(Graphics g, float x0, float x1, float top, float bottom)
    {
        int sel = leftovers.Count(l => l.Checked);
        long selSize = leftovers.Where(l => l.Checked).Sum(l => l.SizeBytes);
        // toolbar
        D.Text(g, leftovers.Count == 0 ? "Nothing to clean" : $"{leftovers.Count} item(s) found", T.F(19f, FontStyle.Bold), T.Text, x0 + 2, top + 2);
        if (leftovers.Count > 0)
        {
            D.Text(g, $"{sel} selected" + (selSize > 0 ? $"  \u00b7  {CleanerControl.FmtSize(selSize)}" : ""), T.F(16.5f), T.Muted, x0 + 2, top + 26);
            SmallButton(g, new RectangleF(x1 - 250, top - 6, 118, 34), "clean:none", "Select none", () => { foreach (var l in leftovers) l.Checked = false; Invalidate(); });
            SmallButton(g, new RectangleF(x1 - 126, top - 6, 126, 34), "clean:safe", "Select safe", () => { foreach (var l in leftovers) l.Checked = !l.Risky; Invalidate(); });
        }

        float listTop = top + 48;
        var clip = g.Clip;
        g.SetClip(new RectangleF(x0 - 4, listTop, x1 - x0 + 8, bottom - listTop));
        float y = listTop - scroll[Page.Cleaner];
        LeftoverGroup? group = null;
        foreach (var l in leftovers)
        {
            if (group != l.Group)
            {
                group = l.Group;
                if (y + 34 > listTop && y < bottom)
                {
                    D.Fill(g, new RectangleF(x0, y, x1 - x0, 34), T.GroupHeader);
                    D.Text(g, GroupName(l.Group), T.F(16f, FontStyle.Bold), T.Muted, x0 + 14, y + 17);
                }
                y += 40;
            }
            float h = 56;
            if (y + h > listTop && y < bottom)
            {
                var rr = new RectangleF(x0, y, x1 - x0, h);
                bool hov = HoverRect(ClipRect(rr, listTop, bottom));
                D.Fill(g, rr, hov ? T.RowHover : T.Row);
                D.HLine(g, x0, x1, y + h - 1, T.RowLine);
                // checkbox
                var cb = new RectangleF(x0 + 16, y + h / 2 - 11, 22, 22);
                D.Box(g, cb, l.Checked ? T.Primary : T.InputBg, l.Checked ? T.Primary : T.InputBorder, 5);
                if (l.Checked) Icons.Draw(g, Ic.Check, cb.X + 11, cb.Y + 11, 16, Color.White, 2f);
                Icons.Draw(g, LeftoverIcon(l.Kind), x0 + 58, y + h / 2, 20, l.Risky ? T.Amber : T.Icon, 1.6f);
                D.Text(g, l.Display, T.Mono(16.5f), T.Text, x0 + 84, y + h / 2 - 10, x1 - x0 - 320);
                var reason = l.Reason + (l.Risky && l.Group != LeftoverGroup.Saves ? "  \u00b7  check this one yourself" : "");
                D.Text(g, reason, T.F(15.5f), l.Risky ? T.Amber : T.Muted, x0 + 84, y + h / 2 + 11, x1 - x0 - 320);
                if (l.SizeBytes > 0) D.Text(g, CleanerControl.FmtSize(l.SizeBytes), T.F(16f), T.Muted, x1 - 24, y + h / 2, 130, StringAlignment.Far);
                var item = l;
                AddHit(ClipRect(rr, listTop, bottom), "lo:" + l.Display, () => { item.Checked = !item.Checked; Invalidate(); }).Radius = 2;
            }
            y += h;
        }
        g.Clip = clip;
        float content = 0; group = null;
        foreach (var l in leftovers) { if (group != l.Group) { group = l.Group; content += 40; } content += 56; }
        Scrollbar(g, listTop, bottom - 60, content);

        // sticky action bar
        if (leftovers.Count > 0)
        {
            float barY = bottom - 52;
            D.Fill(g, new RectangleF(x0, barY, x1 - x0, 52), T.Main);
            D.HLine(g, x0, x1, barY, T.RowLine);
            var rb = new RectangleF(x1 - 240, barY + 8, 240, 40);
            bool can = sel > 0 && cleanBusy == null;
            float hv = can ? H("clean:remove") : 0;
            if (can) D.Fill(g, rb, D.Mix(T.P.Danger, ControlPaint.Dark(T.P.Danger, 0.12f), hv), 8);
            else D.Box(g, rb, T.BtnBg, T.BtnBorder, 8);
            Icons.Draw(g, Ic.Trash, rb.X + 28, rb.Y + 20, 20, can ? Color.White : T.Muted, 1.7f);
            D.Text(g, cleanBusy != null ? "Removing\u2026" : "Remove selected", T.F(18f, FontStyle.Bold), can ? Color.White : T.Muted, rb.X + 50, rb.Y + 20);
            if (can) AddHit(rb, "clean:remove", ConfirmRemove).Radius = 8;
            D.Text(g, "Backed up before removal", T.F(15.5f), T.Muted, rb.X - 16, barY + 26, 300, StringAlignment.Far);
        }
    }

    // ---------------- actions ----------------
    void RunUninstallerFlow()
    {
        if (cleanTarget == null) return;
        var p = cleanTarget;
        bool launcher = p.Launcher is "Steam" or "Epic Games";
        Confirm($"Uninstall {p.Name}?",
            launcher ? $"{p.Launcher} opens so you can uninstall it there. When it's done, come back and click Scan again." : "This starts the game's own uninstaller. When it's done, HWID Checker scans for what it left behind.",
            launcher ? $"Open {p.Launcher}" : "Uninstall", () => _ = Task.Run(() => CleanerControl.Uninstall(p)).ContinueWith(r => BeginInvoke(() =>
            {
                var (error, inLauncher) = r.Result;
                if (error != null) Confirm("Couldn't start the uninstaller", error, "OK", null);
                else if (inLauncher) Toast($"Finish in {p.Launcher}, then scan again.");
                else ScanLeftovers();
            })), false, Ic.Trash);
    }

    void ConfirmRemove()
    {
        int n = leftovers.Count(l => l.Checked);
        bool saves = leftovers.Any(l => l.Checked && l.Group == LeftoverGroup.Saves), risky = leftovers.Any(l => l.Checked && l.Risky && l.Group != LeftoverGroup.Saves);
        var body = $"{n} item(s) will be moved to a backup. You can restore them, or delete the backup to free the space, under Backups." +
                   (saves ? "\n\nYou ticked saves or settings. The game may start from the beginning without them." : "") +
                   (risky ? "\n\nSome items are marked \u201ccheck this one yourself\u201d. Make sure you don't need them." : "");
        Confirm($"Remove {n} item(s) from {cleanTarget.Name}?", body, "Remove and back up", DoRemove, true, Ic.Trash);
    }

    void DoRemove()
    {
        if (cleanTarget == null || leftovers == null) return;
        cleanBusy = "remove"; Invalidate();
        var p = cleanTarget; var items = leftovers.ToList();
        _ = Task.Run(() => { var r = CleanerControl.Remove(p, items, out var fails); return (r, fails); })
            .ContinueWith(t => BeginInvoke(() =>
            {
                cleanBusy = null;
                var (r, fails) = t.Result;
                if (r.Error != null) { Confirm("Nothing removed", r.Error, "OK", null); return; }
                leftovers = null;
                string msg = $"Removed {r.Removed} item(s)." + (r.Failed > 0 ? $" {r.Failed} couldn't be removed." : "") + " The backup is under Backups.";
                if (r.Failed > 0) Confirm("Cleanup finished", msg + "\n\nCouldn't remove:\n\u2022 " + string.Join("\n\u2022 ", fails.Take(8)), "OK", null, false, Ic.Info);
                else Toast(msg);
                ScanLeftovers();
            }));
    }

    void ShowRestore()
    {
        var backups = CleanerControl.ListBackups();
        var f = T.F(17.5f);
        ShowModal("Cleaner backups", Ic.Undo, (g, x, y, w) =>
        {
            float y0 = y;
            if (backups.Count == 0) { D.Text(g, "No backups yet.", f, T.Muted, x, y + 12, w); return 30; }
            D.Text(g, "Restore puts the files back. Delete frees the space for good.", T.F(16.5f), T.Text2, x, y + 10, w); y += 36;
            foreach (var (dir, prog, when, count, size) in backups.Take(8))
            {
                var box = new RectangleF(x, y, w, 56);
                D.Box(g, box, T.InputBg, T.InputBorder, 7);
                D.Text(g, prog, T.F(17.5f, FontStyle.Bold), T.Text, x + 14, y + 19, w - 260);
                D.Text(g, $"{when:MMM d, h:mm tt}  \u00b7  {count} item(s)" + (size > 0 ? "  \u00b7  " + CleanerControl.FmtSize(size) : ""), T.F(15f), T.Muted, x + 14, y + 39, w - 260);
                void Btn(float right, string id, string text, Action act)
                {
                    var rb = new RectangleF(right - 104, y + 11, 104, 34);
                    D.Box(g, rb, D.Mix(T.BtnBg, T.BtnBgHover, H(id)), T.BtnBorder, 6);
                    D.Text(g, text, f, T.Text, rb.X + rb.Width / 2, rb.Y + 17, rb.Width, StringAlignment.Center);
                    AddHit(rb, id, () => { CloseModal(); act(); }).Focusable = false;
                }
                Btn(box.Right - 12, "bdel:" + dir, "Delete", () => ConfirmDeleteBackup(dir, prog, size));
                Btn(box.Right - 124, "undo:" + dir, "Restore", () => ConfirmUndo(dir, prog));
                y += 64;
            }
            return y - y0;
        }, 660, new ModalButton { Text = "Close", Primary = true });
    }

    void ConfirmDeleteBackup(string dir, string prog, long size) =>
        Confirm($"Delete the {prog} backup?", (size > 0 ? $"This frees {CleanerControl.FmtSize(size)}. " : "") + "The files in it are gone for good and can't be restored.",
            "Delete backup", () => _ = Task.Run(() => CleanerControl.DeleteBackup(dir)).ContinueWith(r => BeginInvoke(() =>
            {
                if (r.Result != null) Confirm("Backup not deleted", r.Result, "OK", null); else Toast("Backup deleted");
            })), true, Ic.Trash);

    void ConfirmUndo(string dir, string prog)
    {
        Confirm($"Restore the {prog} cleanup?", "The files and settings from this cleanup go back to where they were. The backup is kept.",
            "Restore", () => _ = Task.Run(() => CleanerControl.Undo(dir)).ContinueWith(r => BeginInvoke(() =>
            {
                if (r.Result != null) Confirm("Restore finished with problems", r.Result, "OK", null, false, Ic.Info);
                else Toast("Cleanup restored.");
                if (cleanTarget != null) ScanLeftovers();
            })), false, Ic.Undo);
    }

    static string GroupName(LeftoverGroup k) => k switch
    {
        LeftoverGroup.Cache => "Caches, logs and crash files", LeftoverGroup.GameFiles => "Old game files", LeftoverGroup.Shortcuts => "Shortcuts",
        LeftoverGroup.Entries => "Old entries", _ => "Saves and settings (never ticked for you)"
    };
    static Ic LeftoverIcon(LeftoverKind k) => k == LeftoverKind.RegistryKey ? Ic.Sliders : Ic.Database;
}
