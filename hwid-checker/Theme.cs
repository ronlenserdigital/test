using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HwidChecker;

/// <summary>Every colour the UI uses. One instance per theme; nothing outside this file hard-codes a colour.</summary>
public sealed class Palette
{
    public bool IsDark;
    // surfaces
    public Color TitleBar, TitleLine, Sidebar, SidebarBorder, Main, Divider, Selected, SelectedBorder, NavSelected, NavHover, WinBtnHover;
    // controls
    public Color BtnBg, BtnBgHover, BtnBorder, InputBg, InputBorder, InputBorderHover, Kbd, ToggleOff, ToggleOffHover, ToggleKnobOff, DropBg, MenuBg, MenuBorder, Shadow, Overlay;
    // table
    public Color TableHeader, TableBorder, GroupHeader, GroupHeaderHover, GroupLine, Row, RowHover, RowSelected, RowLine, ColLine, Scroll, ScrollHot, SectionHeader, HelpHeader;
    // chrome
    public Color StatusBar, StatusLine;
    // text
    public Color Text, Text2, Muted, Faint, Icon;
    // accents (semantic)
    public Color Primary, PrimaryHover, Cyan, Success, Changed, New, Removed, Unavailable, Link, LinkHover, Danger;
    // tints
    public Color ChangedBg, ChangedBorder, ChangedRow, ChangedRowLine, ChangedCard, ChangedCardBorder, SuccessBg, SuccessBorder, NewRow, NewRowLine,
        RemovedRow, RemovedRowLine, DiffHi, ErrorBg, ErrorBorder, InfoBg, InfoBorder, BannerDivChanged, BannerDivOk, BannerHover;

    static Color C(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    public static readonly Palette Dark = new()
    {
        IsDark = true,
        TitleBar = C(0x191c22), TitleLine = C(0x262a30), Sidebar = C(0x15191f), SidebarBorder = C(0x2b2f35), Main = C(0x0d1116), Divider = C(0x363a40),
        Selected = C(0x193058), SelectedBorder = C(0x26426f), NavSelected = C(0x172030), NavHover = C(0x1c222b), WinBtnHover = C(0x2a2f37),
        BtnBg = C(0x15191f), BtnBgHover = C(0x1f252e), BtnBorder = C(0x41464e), InputBg = C(0x14171e), InputBorder = C(0x4b5059), InputBorderHover = C(0x636973),
        Kbd = C(0x2b3139), ToggleOff = C(0x343a43), ToggleOffHover = C(0x3d444e), ToggleKnobOff = C(0xaeb7c6), DropBg = C(0x0e1217),
        MenuBg = C(0x1a1e25), MenuBorder = C(0x3a3f47), Shadow = Color.FromArgb(110, 0, 0, 0), Overlay = Color.FromArgb(150, 5, 7, 10),
        TableHeader = C(0x20232b), TableBorder = C(0x373a42), GroupHeader = C(0x20252c), GroupHeaderHover = C(0x262c34), GroupLine = C(0x30353c),
        Row = C(0x111518), RowHover = C(0x171c21), RowSelected = C(0x16213a), RowLine = C(0x2a2e32), ColLine = C(0x30343a), Scroll = C(0x5e6873), ScrollHot = C(0x7a8591),
        SectionHeader = C(0x1d222a), HelpHeader = C(0x232930),
        StatusBar = C(0x15191f), StatusLine = C(0x353a41),
        Text = C(0xf1f3f6), Text2 = C(0xd3d7dd), Muted = C(0xa6acb5), Faint = C(0x7d838c), Icon = C(0xe4e7ec),
        Primary = C(0x2563eb), PrimaryHover = C(0x3b76f0), Cyan = C(0x38bdf8), Success = C(0x34d399), Changed = C(0xfbbf24), New = C(0x60a5fa),
        Removed = C(0xf87171), Unavailable = C(0x94a3b8), Link = C(0x60a5fa), LinkHover = C(0x93c5fd), Danger = C(0xf87171),
        ChangedBg = C(0x2a2014), ChangedBorder = C(0xa58a5e), ChangedRow = C(0x272015), ChangedRowLine = C(0x4a4334), ChangedCard = C(0x211b10), ChangedCardBorder = C(0x3e3628),
        SuccessBg = C(0x12241b), SuccessBorder = C(0x3a7a5c), NewRow = C(0x14203a), NewRowLine = C(0x2a4168), RemovedRow = C(0x2a1719), RemovedRowLine = C(0x5a2e33),
        DiffHi = Color.FromArgb(70, 0xfb, 0xbf, 0x24), ErrorBg = C(0x2c1618), ErrorBorder = C(0x7a3438), InfoBg = C(0x16223a), InfoBorder = C(0x2f4f7d),
        BannerDivChanged = C(0x6e5c3c), BannerDivOk = C(0x3c6e52), BannerHover = C(0x3a2d18),
    };

    public static readonly Palette Light = new()
    {
        IsDark = false,
        TitleBar = C(0xf3f4f6), TitleLine = C(0xdfe2e6), Sidebar = C(0xf6f7f9), SidebarBorder = C(0xdfe2e7), Main = C(0xffffff), Divider = C(0xe1e4e8),
        Selected = C(0xdbe7fe), SelectedBorder = C(0xbfd3fb), NavSelected = C(0xeaf1fe), NavHover = C(0xeceff3), WinBtnHover = C(0xe3e6ea),
        BtnBg = C(0xffffff), BtnBgHover = C(0xf2f4f7), BtnBorder = C(0xcfd4db), InputBg = C(0xffffff), InputBorder = C(0xc9ced6), InputBorderHover = C(0xa7afba),
        Kbd = C(0xeef0f3), ToggleOff = C(0xcfd5dd), ToggleOffHover = C(0xbcc4cf), ToggleKnobOff = C(0xffffff), DropBg = C(0xffffff),
        MenuBg = C(0xffffff), MenuBorder = C(0xd5dae1), Shadow = Color.FromArgb(40, 15, 23, 42), Overlay = Color.FromArgb(90, 15, 23, 42),
        TableHeader = C(0xf1f3f6), TableBorder = C(0xdce0e6), GroupHeader = C(0xf4f6f8), GroupHeaderHover = C(0xeceff3), GroupLine = C(0xe1e5ea),
        Row = C(0xffffff), RowHover = C(0xf7f9fb), RowSelected = C(0xeaf1fe), RowLine = C(0xeceef2), ColLine = C(0xe3e6eb), Scroll = C(0xb8c0ca), ScrollHot = C(0x98a2ae),
        SectionHeader = C(0xf1f3f6), HelpHeader = C(0xeef1f4),
        StatusBar = C(0xf6f7f9), StatusLine = C(0xdfe2e7),
        Text = C(0x111827), Text2 = C(0x374151), Muted = C(0x6b7280), Faint = C(0x9ca3af), Icon = C(0x374151),
        Primary = C(0x2563eb), PrimaryHover = C(0x1d4ed8), Cyan = C(0x0ea5e9), Success = C(0x059669), Changed = C(0xb45309), New = C(0x2563eb),
        Removed = C(0xdc2626), Unavailable = C(0x64748b), Link = C(0x2563eb), LinkHover = C(0x1d4ed8), Danger = C(0xdc2626),
        ChangedBg = C(0xfff8e6), ChangedBorder = C(0xf2c66d), ChangedRow = C(0xfffaeb), ChangedRowLine = C(0xf5e2b3), ChangedCard = C(0xfff4db), ChangedCardBorder = C(0xf0d9a6),
        SuccessBg = C(0xecfdf5), SuccessBorder = C(0x86d9b5), NewRow = C(0xeff6ff), NewRowLine = C(0xc7dbfb), RemovedRow = C(0xfef2f2), RemovedRowLine = C(0xf5c2c2),
        DiffHi = Color.FromArgb(90, 0xfb, 0xbf, 0x24), ErrorBg = C(0xfef2f2), ErrorBorder = C(0xf5c2c2), InfoBg = C(0xeff6ff), InfoBorder = C(0xc7dbfb),
        BannerDivChanged = C(0xe9cf8f), BannerDivOk = C(0x9fdcc0), BannerHover = C(0xfdecc4),
    };
}

/// <summary>Design tokens: active palette, fonts. Sizes are in reference pixels (1585×992 canvas).</summary>
public static class T
{
    public static Palette P = Palette.Dark;

    public static Color TitleBar => P.TitleBar; public static Color TitleLine => P.TitleLine; public static Color Sidebar => P.Sidebar;
    public static Color SidebarBorder => P.SidebarBorder; public static Color Main => P.Main; public static Color Divider => P.Divider;
    public static Color Selected => P.Selected; public static Color NavHover => P.NavHover;
    public static Color BtnBg => P.BtnBg; public static Color BtnBgHover => P.BtnBgHover; public static Color BtnBorder => P.BtnBorder;
    public static Color Primary => P.Primary; public static Color PrimaryHover => P.PrimaryHover;
    public static Color InputBg => P.InputBg; public static Color InputBorder => P.InputBorder; public static Color InputBorderFocus => P.Cyan;
    public static Color Kbd => P.Kbd; public static Color DropBg => P.DropBg; public static Color DropBorder => P.InputBorder;
    public static Color MenuBg => P.MenuBg; public static Color MenuBorder => P.MenuBorder;
    public static Color Amber => P.Changed; public static Color AmberBg => P.ChangedBg; public static Color AmberBorder => P.ChangedBorder;
    public static Color AmberRow => P.ChangedRow; public static Color AmberRowLine => P.ChangedRowLine; public static Color AmberCard => P.ChangedCard; public static Color AmberCardBorder => P.ChangedCardBorder;
    public static Color Green => P.Success; public static Color GreenBg => P.SuccessBg; public static Color GreenBorder => P.SuccessBorder;
    public static Color Blue => P.New; public static Color Danger => P.Danger;
    public static Color TableHeader => P.TableHeader; public static Color TableBorder => P.TableBorder; public static Color GroupHeader => P.GroupHeader;
    public static Color GroupLine => P.GroupLine; public static Color Row => P.Row; public static Color RowHover => P.RowHover; public static Color RowLine => P.RowLine;
    public static Color ColLine => P.ColLine; public static Color Scroll => P.Scroll; public static Color SectionHeader => P.SectionHeader;
    public static Color StatusBar => P.StatusBar; public static Color StatusLine => P.StatusLine;
    public static Color Text => P.Text; public static Color Text2 => P.Text2; public static Color Muted => P.Muted; public static Color Faint => P.Faint; public static Color Icon => P.Icon;
    public static readonly Color CloseHover = Color.FromArgb(0xc4, 0x2b, 0x1c);
    // brand (fixed across themes)
    public static readonly Color BrandCyan = Color.FromArgb(0x38, 0xbd, 0xf8);
    public static readonly Color BrandBlue = Color.FromArgb(0x25, 0x63, 0xeb);

    public static Color ForStatus(RowStatus s) => s switch { RowStatus.New => P.New, RowStatus.Missing => P.Removed, RowStatus.Changed => P.Changed, _ => P.Text };
    public static Color RowTint(RowStatus s) => s switch { RowStatus.New => P.NewRow, RowStatus.Missing => P.RemovedRow, _ => P.ChangedRow };
    public static Color RowTintLine(RowStatus s) => s switch { RowStatus.New => P.NewRowLine, RowStatus.Missing => P.RemovedRowLine, _ => P.ChangedRowLine };

    // fonts (pixel units, scaled by the shell's zoom transform)
    public const string UiFamily = "Segoe UI";
    public static readonly string MonoFamily = PickMono();

    static string PickMono()
    {
        using var fams = new InstalledFontCollection();
        foreach (var n in new[] { "Consolas", "Cascadia Mono", "Courier New" })
            if (fams.Families.Any(f => f.Name == n)) return n;
        return FontFamily.GenericMonospace.Name;
    }

    static readonly Dictionary<(string, float, FontStyle), Font> cache = new();
    public static Font F(float px, FontStyle st = FontStyle.Regular, string fam = UiFamily)
    {
        var k = (fam, px, st);
        if (!cache.TryGetValue(k, out var f)) cache[k] = f = new Font(fam, px, st, GraphicsUnit.Pixel);
        return f;
    }
    public static Font Mono(float px) => F(px, FontStyle.Regular, MonoFamily);
}

/// <summary>Drawing helpers used by every screen.</summary>
public static class D
{
    public static readonly StringFormat Fmt = MakeFmt();
    static StringFormat MakeFmt()
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        f.Trimming = StringTrimming.None;
        f.LineAlignment = StringAlignment.Center;
        return f;
    }

    static readonly Bitmap measureBmp = new(1, 1);
    static readonly Graphics measureG = MakeMeasure();
    static Graphics MakeMeasure() { var g = Graphics.FromImage(measureBmp); g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; return g; }
    static readonly Dictionary<(string, Font), float> widthCache = new();

    public static float W(string s, Font f)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        if (s.Length <= 64 && widthCache.TryGetValue((s, f), out var w)) return w;
        w = measureG.MeasureString(s, f, new PointF(0, 0), Fmt).Width;
        if (s.Length <= 64) { if (widthCache.Count > 20000) widthCache.Clear(); widthCache[(s, f)] = w; }
        return w;
    }

    /// <summary>Draws single-line text left-aligned at x, vertically centred on cy. Trims with an ellipsis to maxW.</summary>
    public static void Text(Graphics g, string s, Font f, Color c, float x, float cy, float maxW = 4000, StringAlignment align = StringAlignment.Near)
    {
        if (string.IsNullOrEmpty(s)) return;
        s = Fit(s, f, maxW);
        using var b = new SolidBrush(c);
        var h = f.Size * 1.6f;
        var fmt = Fmt;
        if (align != StringAlignment.Near) { fmt = (StringFormat)Fmt.Clone(); fmt.Alignment = align; }
        // the text is already fitted; give the layout box slack so GDI+ never wraps or re-trims it
        float bw = maxW + f.Size;
        var r = new RectangleF(align == StringAlignment.Far ? x - bw : align == StringAlignment.Center ? x - bw / 2 : x, cy - h / 2 - f.Size * 0.02f, bw, h);
        g.DrawString(s, f, b, r, fmt);
        if (fmt != Fmt) fmt.Dispose();
    }

    /// <summary>Monospace text cut at an exact character count (so two columns of equal width truncate identically).</summary>
    public static string FitMono(string s, Font f, float maxW, out bool trimmed)
    {
        trimmed = false;
        if (string.IsNullOrEmpty(s)) return s;
        float cw = CharW(f);
        int fit = (int)Math.Floor(maxW / cw);
        if (s.Length <= fit) return s;
        trimmed = true;
        return fit <= 1 ? "…" : s[..(fit - 1)] + "…";
    }

    public static float CharW(Font f) => W("0000000000", f) / 10f;

    /// <summary>Trims with an ellipsis so the text never exceeds maxW (independent of GDI+ trimming behaviour).</summary>
    public static string Fit(string s, Font f, float maxW)
    {
        if (maxW <= 0) return "";
        if (W(s, f) <= maxW) return s;
        int lo = 0, hi = s.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (W(s[..mid].TrimEnd() + "…", f) <= maxW) lo = mid; else hi = mid - 1;
        }
        return lo == 0 ? "…" : s[..lo].TrimEnd() + "…";
    }

    /// <summary>Greedy word wrap.</summary>
    public static List<string> Wrap(string s, Font f, float maxW)
    {
        var lines = new List<string>();
        foreach (var para in (s ?? "").Split('\n'))
        {
            var cur = "";
            foreach (var word in para.Split(' '))
            {
                var t = cur.Length == 0 ? word : cur + " " + word;
                if (W(t, f) <= maxW || cur.Length == 0) cur = t;
                else { lines.Add(cur); cur = word; }
            }
            lines.Add(cur);
        }
        return lines;
    }

    /// <summary>Hard-wraps monospace text at a character count (for long identifiers).</summary>
    public static List<string> WrapMono(string s, Font f, float maxW)
    {
        int per = Math.Max(4, (int)Math.Floor(maxW / CharW(f)));
        var l = new List<string>();
        for (int i = 0; i < (s ?? "").Length; i += per) l.Add(s.Substring(i, Math.Min(per, s.Length - i)));
        if (l.Count == 0) l.Add("");
        return l;
    }

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public static Color Alpha(Color c, int a) => Color.FromArgb(a, c);

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        if (rad <= 0) { p.AddRectangle(r); return p; }
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static GraphicsPath RoundTop(RectangleF r, float rad)
    {
        var p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        p.CloseFigure();
        return p;
    }

    public static void Fill(Graphics g, RectangleF r, Color c, float rad = 0)
    {
        if (c.A == 0) return;
        using var b = new SolidBrush(c);
        if (rad <= 0) { g.FillRectangle(b, r); return; }
        using var p = Round(r, rad);
        g.FillPath(b, p);
    }

    public static void Box(Graphics g, RectangleF r, Color fill, Color border, float rad, float bw = 1f)
    {
        var inner = new RectangleF(r.X + bw / 2, r.Y + bw / 2, r.Width - bw, r.Height - bw);
        using var p = Round(inner, rad);
        if (fill.A > 0) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
        using var pen = new Pen(border, bw);
        g.DrawPath(pen, p);
    }

    public static void Ring(Graphics g, RectangleF r, Color c, float rad, float w = 2f)
    {
        using var p = Round(new RectangleF(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4), rad + 2);
        using var pen = new Pen(c, w);
        g.DrawPath(pen, p);
    }

    /// <summary>Crisp 1px horizontal line.</summary>
    public static void HLine(Graphics g, float x1, float x2, float y, Color c, float t = 1)
    {
        using var b = new SolidBrush(c);
        g.FillRectangle(b, x1, y, x2 - x1, t);
    }

    public static void VLine(Graphics g, float x, float y1, float y2, Color c, float t = 1)
    {
        using var b = new SolidBrush(c);
        g.FillRectangle(b, x, y1, t, y2 - y1);
    }

    public static void Toggle(Graphics g, RectangleF r, bool on, float hover)
    {
        var p = T.P;
        var off = Mix(p.ToggleOff, p.ToggleOffHover, hover);
        var onC = Mix(p.Primary, p.PrimaryHover, hover);
        Fill(g, r, on ? onC : off, r.Height / 2);
        float k = r.Height - 8;
        var kx = on ? r.Right - 4 - k : r.X + 4;
        using var b = new SolidBrush(on ? Color.White : p.ToggleKnobOff);
        g.FillEllipse(b, kx, r.Y + 4, k, k);
    }

    static readonly System.Text.RegularExpressions.Regex sensitive = new(
        @"serial|\bid\b|uuid|guid|mac|hash|unique|signature|instance|asset|computer name|machineid|hardwareid|product id|code|fingerprint",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>True for identifiers that can single out a machine (serials, IDs, GUIDs, MACs, hashes…); false for models, vendors, dates.</summary>
    public static bool Sensitive(string name) => name != null && sensitive.IsMatch(name);

    public static string Mask(string v)
    {
        if (string.IsNullOrEmpty(v) || v.Length <= 4 || v == "(empty)") return v;
        return new string('•', Math.Min(8, v.Length - 4)) + v[^4..];
    }

    public static void Setup(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    }
}
