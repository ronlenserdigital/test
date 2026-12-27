namespace HwidChecker;

public enum AuthMode { Login, Signup, Forgot, Recovery, Change, NewRecovery }

/// <summary>Sign in / sign up / recovery / change-password screens, drawn in the same style as the rest of the app.</summary>
public partial class Shell
{
    public AuthMode AuthMode = AuthMode.Login;
    public Action AuthCompleted, SignedOut;
    string authError, authInfo, recoveryCode;
    bool authBusy, rememberChoice = true, recoveryAfterReset;
    AuthMode returnAfterRecovery;
    readonly Dictionary<string, TextBox> authInputs = new();
    readonly Dictionary<string, RectangleF> authRects = new();
    public DateTime LastActivity = DateTime.Now;

    TextBox AuthInput(string id, bool password)
    {
        if (authInputs.TryGetValue(id, out var t)) return t;
        t = new TextBox { BorderStyle = BorderStyle.None, BackColor = T.InputBg, ForeColor = T.Text, Visible = false, TabStop = true };
        if (password) t.UseSystemPasswordChar = true;
        t.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SubmitAuth(); }
        };
        t.TextChanged += (_, _) => { if (authError != null) { authError = null; Invalidate(); } };
        t.GotFocus += (_, _) => Invalidate();
        t.LostFocus += (_, _) => Invalidate();
        authInputs[id] = t;
        Controls.Add(t);
        return t;
    }

    string Val(string id) => authInputs.TryGetValue(id, out var t) ? t.Text : "";

    public void ShowAuth(AuthMode mode, string error = null, string info = null)
    {
        AuthMode = mode;
        authError = error; authInfo = info;
        foreach (var kv in authInputs) if (kv.Key != "a:user") kv.Value.Text = "";
        Page = Page.Auth;
        popup = null;
        Invalidate();
        BeginInvokeSafe(() => FocusFirstAuthField());
    }

    /// <summary>Lock the app (auto-lock or manual): back to sign in, user name prefilled.</summary>
    public void Lock()
    {
        var name = Auth.Current?.Username;
        Auth.Current = null;
        modal = null; // an open window could be showing a recovery key
        AuthInput("a:user", false).Text = name ?? "";
        ShowAuth(AuthMode.Login, null, "Locked after inactivity. Sign in to continue.");
    }

    void BeginInvokeSafe(Action a) { try { if (IsHandleCreated) BeginInvoke(a); } catch { } }

    public void FocusAuth() => FocusFirstAuthField();

    void FocusFirstAuthField()
    {
        var order = AuthFieldIds();
        foreach (var id in order)
            if (authInputs.TryGetValue(id, out var t) && t.Text.Length == 0) { t.Focus(); return; }
        if (order.Length > 0 && authInputs.TryGetValue(order[^1], out var last)) last.Focus();
    }

    string[] AuthFieldIds() => AuthMode switch
    {
        AuthMode.Login => new[] { "a:user", "a:pass" },
        AuthMode.Signup => new[] { "a:user", "a:pass", "a:confirm" },
        AuthMode.Forgot => new[] { "a:user", "a:code", "a:new", "a:new2" },
        AuthMode.Change => new[] { "a:cur", "a:new", "a:new2" },
        AuthMode.NewRecovery => new[] { "a:cur" },
        _ => Array.Empty<string>()
    };

    async void SubmitAuth()
    {
        if (authBusy) return;
        if (AuthMode == AuthMode.Recovery) { FinishRecovery(); return; }
        authBusy = true; authError = null; authInfo = null; Invalidate();
        string err = null, code = null;
        var mode = AuthMode;
        string user = Val("a:user"), pass = Val("a:pass"), confirm = Val("a:confirm"), rc = Val("a:code"), n1 = Val("a:new"), n2 = Val("a:new2"), cur = Val("a:cur");
        try
        {
            // PBKDF2 is deliberately slow (~0.2 s) — keep it off the UI thread
            err = await Task.Run(() => mode switch
            {
                AuthMode.Login => Auth.SignIn(user, pass),
                AuthMode.Signup => Auth.SignUp(user, pass, confirm, out code),
                AuthMode.Forgot => Auth.ResetWithRecovery(user, rc, n1, n2, out code),
                AuthMode.Change => Auth.ChangePassword(cur, n1, n2),
                AuthMode.NewRecovery => Auth.RegenerateRecovery(cur, out code),
                _ => null
            });
        }
        catch (Exception ex) { err = "Something went wrong: " + ex.Message; }
        authBusy = false;
        if (err != null)
        {
            authError = err;
            foreach (var id in new[] { "a:pass", "a:confirm", "a:new", "a:new2", "a:cur" }) if (authInputs.TryGetValue(id, out var t)) t.Text = "";
            Invalidate();
            BeginInvokeSafe(FocusFirstAuthField);
            return;
        }
        switch (mode)
        {
            case AuthMode.Login:
                if (rememberChoice) Auth.Remember(); else Auth.Forget();
                CompleteAuth();
                break;
            case AuthMode.Signup:
            case AuthMode.Forgot:
                if (rememberChoice && mode == AuthMode.Signup) Auth.Remember();
                recoveryCode = code;
                recoveryAfterReset = mode == AuthMode.Forgot;
                returnAfterRecovery = mode;
                ShowAuth(AuthMode.Recovery);
                break;
            case AuthMode.Change:
                Page = Page.Settings; Invalidate();
                Toast("Password changed. Use the new one next time you sign in.");
                break;
            case AuthMode.NewRecovery:
                recoveryCode = code;
                recoveryAfterReset = false;
                returnAfterRecovery = mode;
                ShowAuth(AuthMode.Recovery);
                break;
        }
    }

    void FinishRecovery()
    {
        recoveryCode = null;
        if (returnAfterRecovery == AuthMode.NewRecovery)
        {
            foreach (var t in authInputs.Values) t.Visible = false;
            Page = Page.Settings; Focus(); Invalidate();
            Toast("New recovery code saved. The old one no longer works.");
            return;
        }
        CompleteAuth();
        if (recoveryAfterReset) Toast("Password reset");
    }

    void CompleteAuth()
    {
        foreach (var t in authInputs.Values) { if (t != authInputs.GetValueOrDefault("a:user")) t.Text = ""; t.Visible = false; }
        authError = authInfo = null;
        LastActivity = DateTime.Now;
        Page = Page.Identifiers;
        Focus();
        AuthCompleted?.Invoke();
        Invalidate();
    }

    // ------------------------------------------------------------------ painting
    void PaintAuth(Graphics g)
    {
        authRects.Clear();
        var fields = AuthMode switch
        {
            AuthMode.Login => new[] { ("a:user", "Username", false), ("a:pass", "Password", true) },
            AuthMode.Signup => new[] { ("a:user", "Username", false), ("a:pass", "Password", true), ("a:confirm", "Confirm password", true) },
            AuthMode.Forgot => new[] { ("a:user", "Username", false), ("a:code", "Recovery code", false), ("a:new", "New password", true), ("a:new2", "Confirm new password", true) },
            AuthMode.Change => new[] { ("a:cur", "Current password", true), ("a:new", "New password", true), ("a:new2", "Confirm new password", true) },
            AuthMode.NewRecovery => new[] { ("a:cur", "Current password", true) },
            _ => Array.Empty<(string, string, bool)>()
        };
        bool firstUser = Auth.Users.Count == 0;
        string title = AuthMode switch
        {
            AuthMode.Login => "Sign in",
            AuthMode.Signup => firstUser ? "Create your account" : "Create account",
            AuthMode.Forgot => "Reset password",
            AuthMode.Change => "Change password",
            AuthMode.NewRecovery => "New recovery code",
            _ => "Save your recovery code"
        };
        string sub = AuthMode switch
        {
            AuthMode.Login => "Sign in to view your hardware identifiers.",
            AuthMode.Signup => firstUser ? "Protect HWID Checker on this PC." : "Add another account on this PC.",
            AuthMode.Forgot => "Use the recovery code from when you signed up.",
            AuthMode.Change => $"Signed in as {Auth.Current?.Username}.",
            AuthMode.NewRecovery => "Confirm your password. Your old code stops working.",
            _ => "You'll need it if you forget your password."
        };

        // card geometry
        float cw = 500, pad = 44;
        bool hasFooter = AuthMode is AuthMode.Login or AuthMode.Forgot or AuthMode.Change or AuthMode.NewRecovery || AuthMode == AuthMode.Signup && !firstUser;
        float extra = AuthMode switch { AuthMode.Login => 46, AuthMode.Signup => 72, AuthMode.Recovery => 182, _ => 0 };
        float ch = 208 + fields.Length * 96 + extra + (authError != null || authInfo != null ? 58 : 0) + 50 + (hasFooter ? 30 + 34 : 0) + 40;
        float cx = (LW - cw) / 2;
        float cy0 = Math.Max(TitleH + 24, TitleH + (LH - TitleH - ch) / 2);
        var card = new RectangleF(cx, cy0, cw, ch);
        using (var sp = D.Round(new RectangleF(card.X - 1, card.Y + 6, card.Width + 2, card.Height + 4), 14))
        using (var sb = new SolidBrush(T.P.Shadow)) g.FillPath(sb, sp);
        D.Box(g, card, T.Sidebar, T.SidebarBorder, 14);

        float x = cx + pad, w = cw - pad * 2, y = cy0 + 40;
        Icons.Logo(g, x + 20, y + 18, 40, 2.2f);
        D.Text(g, "HWID Checker", T.F(17f, FontStyle.Bold), T.Muted, x + 52, y + 18);
        y += 62;
        D.Text(g, title, T.F(30f, FontStyle.Bold), T.Text, x, y + 16, w);
        y += 42;
        D.Text(g, sub, T.F(16.5f), T.Muted, x, y + 10, w);
        y += 40 + 24;

        int tab = 0;
        foreach (var (id, label, pw) in fields)
        {
            D.Text(g, label, T.F(16.5f, FontStyle.Bold), T.Text2, x, y + 10);
            var box = new RectangleF(x, y + 30, w, 48);
            var t = AuthInput(id, pw);
            t.TabIndex = tab++;
            bool focus = t.Focused;
            D.Box(g, box, T.InputBg, focus ? T.InputBorderFocus : D.Mix(T.InputBorder, T.P.InputBorderHover, H("f:" + id)), 8);
            if (id == "a:user") Icons.Draw(g, Ic.Identifiers, box.X + 24, box.Y + 24, 20, T.Muted, 1.6f);
            else if (id == "a:code") Icons.Draw(g, Ic.Shield, box.X + 24, box.Y + 24, 20, T.Muted, 1.6f);
            else DrawLock(g, box.X + 24, box.Y + 24);
            authRects[id] = new RectangleF(box.X + 46, box.Y, box.Width - 60, box.Height);
            var tt = t;
            AddHit(box, "f:" + id, () => tt.Focus(), false);
            y += 96;
        }

        if (AuthMode == AuthMode.Signup)
        {
            D.Text(g, "Use 8+ characters with at least one letter and one number.", T.F(15.5f), T.Muted, x, y - 6, w);
            y += 26;
        }

        if (AuthMode == AuthMode.Recovery)
        {
            var box = new RectangleF(x, y - 8, w, 76);
            D.Box(g, box, T.AmberCard, T.AmberCardBorder, 8);
            D.Text(g, recoveryCode ?? "", T.Mono(26f), T.Amber, box.X + 24, box.Y + box.Height / 2, w - 90);
            var cr = new RectangleF(box.Right - 54, box.Y + 19, 38, 38);
            if (H("rc:copy") > 0) D.Fill(g, cr, D.Alpha(T.P.IsDark ? Color.White : Color.Black, (int)(30 * H("rc:copy"))), 6);
            Icons.Draw(g, Ic.Copy, cr.X + 19, cr.Y + 19, 24, T.Amber, 1.7f);
            var code = recoveryCode;
            AddHit(cr, "rc:copy", () => CopyText(code, null, new PointF(cr.X + 19, cr.Y - 2))).Tooltip = "Copy recovery code";
            y += 86;
            D.Text(g, "Write it down or store it in a password manager.", T.F(16f), T.Text2, x, y + 4, w);
            D.Text(g, "Anyone with this code can reset your password.", T.F(16f), T.Muted, x, y + 30, w);
            y += 96;
        }

        if (AuthMode is AuthMode.Login or AuthMode.Signup)
        {
            var tg = new RectangleF(x, y - 2, 44, 24);
            D.Toggle(g, tg, rememberChoice, H("a:remember"));
            D.Text(g, "Keep me signed in", T.F(16.5f), T.Text2, x + 56, y + 10);
            AddHit(new RectangleF(x - 4, y - 6, 210, 32), "a:remember", () => { rememberChoice = !rememberChoice; Invalidate(); });
            if (AuthMode == AuthMode.Login)
                Link(g, "Forgot password?", x + w, y + 10, "a:forgot", () => ShowAuth(AuthMode.Forgot), StringAlignment.Far);
            y += 46;
        }

        if (authError != null || authInfo != null)
        {
            bool err = authError != null;
            var mr = new RectangleF(x, y - 4, w, 46);
            D.Box(g, mr, err ? T.P.ErrorBg : T.P.InfoBg, err ? T.P.ErrorBorder : T.P.InfoBorder, 8);
            Icons.Draw(g, err ? Ic.Info : Ic.Lock, mr.X + 22, mr.Y + 23, 20, err ? T.Danger : T.P.Cyan, 1.7f);
            D.Text(g, authError ?? authInfo, T.F(16f), T.Text, mr.X + 42, mr.Y + 23, mr.Width - 54);
            y += 58;
        }

        string btn = AuthMode switch
        {
            AuthMode.Login => authBusy ? "Signing in…" : "Sign in",
            AuthMode.Signup => authBusy ? "Creating account…" : "Create account",
            AuthMode.Forgot => authBusy ? "Resetting…" : "Reset password",
            AuthMode.Change => authBusy ? "Updating…" : "Update password",
            AuthMode.NewRecovery => authBusy ? "Generating…" : "Generate new code",
            _ => "I saved it, continue"
        };
        var br = new RectangleF(x, y, w, 50);
        D.Fill(g, br, authBusy ? D.Mix(T.Primary, T.Main, 0.35f) : D.Mix(T.Primary, T.PrimaryHover, H("a:submit")), 8);
        D.Text(g, btn, T.F(18.5f, FontStyle.Bold), Color.White, x + w / 2, y + 25, w, StringAlignment.Center);
        AddHit(br, "a:submit", SubmitAuth);
        y += 50 + 30;

        // footer links
        float fy = y + 4;
        switch (AuthMode)
        {
            case AuthMode.Login:
                FooterLink(g, "New here?", "Create account", fy, "a:tosignup", () => ShowAuth(AuthMode.Signup));
                break;
            case AuthMode.Signup when !firstUser:
                FooterLink(g, "Already have an account?", "Sign in", fy, "a:tologin", () => ShowAuth(AuthMode.Login));
                break;
            case AuthMode.Forgot:
                FooterLink(g, "Remembered it?", "Back to sign in", fy, "a:tologin", () => ShowAuth(AuthMode.Login));
                break;
            case AuthMode.Change:
            case AuthMode.NewRecovery:
                FooterLink(g, "", "Cancel", fy, "a:cancel", () => { foreach (var t in authInputs.Values) t.Visible = false; Page = Page.Settings; Focus(); Invalidate(); });
                break;
        }

        // privacy note under the card
        D.Text(g, "Accounts are stored only on this PC. Passwords are salted and hashed (PBKDF2-SHA256).", T.F(15f), T.Faint, LW / 2, card.Bottom + 26, LW, StringAlignment.Center);
    }

    void FooterLink(Graphics g, string lead, string link, float cy, string id, Action click)
    {
        var lf = T.F(16.5f);
        float lw = lead.Length > 0 ? D.W(lead, lf) + 8 : 0, kw = D.W(link, T.F(16.5f, FontStyle.Bold));
        float sx = LW / 2 - (lw + kw) / 2;
        if (lead.Length > 0) D.Text(g, lead, lf, T.Muted, sx, cy);
        Link(g, link, sx + lw, cy, id, click);
    }

    void Link(Graphics g, string text, float x, float cy, string id, Action click, StringAlignment align = StringAlignment.Near)
    {
        var f = T.F(16.5f, FontStyle.Bold);
        float w = D.W(text, f);
        float lx = align == StringAlignment.Far ? x - w : x;
        var hov = Hover(id);
        D.Text(g, text, f, hov ? T.P.LinkHover : T.P.Link, lx, cy);
        if (hov) D.HLine(g, lx, lx + w, cy + 11, T.P.LinkHover);
        AddHit(new RectangleF(lx - 4, cy - 14, w + 8, 28), id, click);
    }

    static void DrawLock(Graphics g, float cx, float cy)
    {
        using var pen = new Pen(T.Muted, 1.6f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        using var p = D.Round(new RectangleF(cx - 8, cy - 2, 16, 12), 2.5f);
        g.DrawPath(pen, p);
        g.DrawArc(pen, cx - 5, cy - 10, 10, 12, 180, 180);
        g.DrawLine(pen, cx - 5, cy - 4, cx - 5, cy - 2);
        g.DrawLine(pen, cx + 5, cy - 4, cx + 5, cy - 2);
    }

    void PositionAuthInputs()
    {
        foreach (var (id, t) in authInputs)
        {
            if (Page != Page.Auth || !authRects.TryGetValue(id, out var r)) { if (t.Visible) t.Visible = false; continue; }
            var f = new Font(T.UiFamily, 18f * Z, FontStyle.Regular, GraphicsUnit.Pixel);
            if (t.Font.Size != f.Size) t.Font = f; else f.Dispose();
            var h = t.PreferredHeight;
            var b = new Rectangle((int)(r.X * Z), (int)((r.Y + r.Height / 2) * Z - h / 2f), (int)(r.Width * Z), h);
            if (t.Bounds != b) t.Bounds = b;
            if (!t.Visible) t.Visible = true;
        }
    }
}
