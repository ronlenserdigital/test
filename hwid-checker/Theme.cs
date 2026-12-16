using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace HwidChecker;

/// <summary>Colors and fonts sampled from the reference designs. All sizes are in reference pixels (1585×992 canvas).</summary>
public static class T
{
    static Color C(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    // surfaces
    public static readonly Color TitleBar = C(0x191c22);
    public static readonly Color TitleLine = C(0x262a30);
    public static readonly Color Sidebar = C(0x15191f);
    public static readonly Color SidebarBorder = C(0x2b2f35);
    public static readonly Color Main = C(0x0d1116);
    public static readonly Color Divider = C(0x363a40);
    public static readonly Color Selected = C(0x233760);
    public static readonly Color NavHover = C(0x1c222b);

    // controls
    public static readonly Color BtnBg = C(0x15191f);
    public static readonly Color BtnBgHover = C(0x1d222a);
    public static readonly Color BtnBorder = C(0x41464e);
    public static readonly Color Primary = C(0x1a68f3);
    public static readonly Color PrimaryHover = C(0x2f78f7);
    public static readonly Color InputBg = C(0x14171e);
    public static readonly Color InputBorder = C(0x4b5059);
    public static readonly Color InputBorderFocus = C(0x5d8fe8);
    public static readonly Color Kbd = C(0x2b3139);
    public static readonly Color ToggleOff = C(0x343a43);
    public static readonly Color ToggleKnobOff = C(0xaeb7c6);
    public static readonly Color ToggleOn = C(0x1967f3);
    public static readonly Color DropBg = C(0x0e1217);
    public static readonly Color DropBorder = C(0x464c55);
    public static readonly Color MenuBg = C(0x1a1e25);
    public static readonly Color MenuBorder = C(0x3a3f47);

    // banner / changes
    public static readonly Color Amber = C(0xf7bf52);
    public static readonly Color AmberBg = C(0x2a2014);
    public static readonly Color AmberBorder = C(0xa58a5e);
    public static readonly Color AmberRow = C(0x272015);
    public static readonly Color AmberRowLine = C(0x4a4334);
    public static readonly Color AmberCard = C(0x211b10);
    public static readonly Color AmberCardBorder = C(0x3e3628);
    public static readonly Color Green = C(0x42c27c);
    public static readonly Color GreenBg = C(0x13241b);
    public static readonly Color GreenBorder = C(0x3f7d5a);
    public static readonly Color Blue = C(0x4a8ef7);
    public static readonly Color Danger = C(0xf26d6d);

    // table
    public static readonly Color TableHeader = C(0x20232b);
    public static readonly Color TableBorder = C(0x373a42);
    public static readonly Color GroupHeader = C(0x20252c);
    public static readonly Color GroupLine = C(0x30353c);
    public static readonly Color Row = C(0x111518);
    public static readonly Color RowHover = C(0x171c21);
    public static readonly Color RowLine = C(0x2a2e32);
    public static readonly Color ColLine = C(0x30343a);
    public static readonly Color Scroll = C(0x5e6873);
    public static readonly Color SectionHeader = C(0x1d222a);

    // status bar
    public static readonly Color StatusBar = C(0x15191f);
    public static readonly Color StatusLine = C(0x353a41);

    // text
    public static readonly Color Text = C(0xf1f3f6);
    public static readonly Color Text2 = C(0xd3d7dd);
    public static readonly Color Muted = C(0xa6acb5);
    public static readonly Color Faint = C(0x7d838c);
    public static readonly Color Icon = C(0xe4e7ec);

    public static readonly Color CloseHover = C(0xc42b1c);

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
        f.Trimming = StringTrimming.EllipsisCharacter;
        f.LineAlignment = StringAlignment.Center;
        return f;
    }

    static readonly Bitmap measureBmp = new(1, 1);
    static readonly Graphics measureG = MakeMeasure();
    static Graphics MakeMeasure() { var g = Graphics.FromImage(measureBmp); g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; return g; }

    public static float W(string s, Font f) => string.IsNullOrEmpty(s) ? 0 : measureG.MeasureString(s, f, new PointF(0, 0), Fmt).Width;

    /// <summary>Draws single-line text left-aligned at x, vertically centred on cy. maxW trims with ellipsis.</summary>
    public static void Text(Graphics g, string s, Font f, Color c, float x, float cy, float maxW = 4000, StringAlignment align = StringAlignment.Near)
    {
        if (string.IsNullOrEmpty(s)) return;
        s = Fit(s, f, maxW);
        using var b = new SolidBrush(c);
        var h = f.Size * 1.6f;
        var fmt = Fmt;
        if (align != StringAlignment.Near) { fmt = (StringFormat)Fmt.Clone(); fmt.Alignment = align; }
        // Segoe UI's line box sits slightly low; nudge up so caps are optically centred.
        // the text is already fitted; give the layout box slack so GDI+ never wraps or re-trims it
        float bw = maxW + f.Size;
        var r = new RectangleF(align == StringAlignment.Far ? x - bw : align == StringAlignment.Center ? x - bw / 2 : x, cy - h / 2 - f.Size * 0.02f, bw, h);
        g.DrawString(s, f, b, r, fmt);
        if (fmt != Fmt) fmt.Dispose();
    }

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
        using var b = new SolidBrush(c);
        if (rad <= 0) { g.FillRectangle(b, r); return; }
        using var p = Round(r, rad);
        g.FillPath(b, p);
    }

    public static void Box(Graphics g, RectangleF r, Color fill, Color border, float rad, float bw = 1f)
    {
        var inner = new RectangleF(r.X + bw / 2, r.Y + bw / 2, r.Width - bw, r.Height - bw);
        using (var p = Round(inner, rad))
        {
            if (fill.A > 0) using (var b = new SolidBrush(fill)) g.FillPath(b, p);
            using var pen = new Pen(border, bw);
            g.DrawPath(pen, p);
        }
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

    public static void Toggle(Graphics g, RectangleF r, bool on, bool hover)
    {
        var track = on ? (hover ? T.PrimaryHover : T.ToggleOn) : (hover ? Color.FromArgb(0x3d, 0x44, 0x4e) : T.ToggleOff);
        Fill(g, r, track, r.Height / 2);
        float k = r.Height - 8;
        var kx = on ? r.Right - 4 - k : r.X + 4;
        using var b = new SolidBrush(on ? Color.White : T.ToggleKnobOff);
        g.FillEllipse(b, kx, r.Y + 4, k, k);
    }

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
