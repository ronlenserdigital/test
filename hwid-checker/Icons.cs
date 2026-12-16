using System.Drawing.Drawing2D;

namespace HwidChecker;

public enum Ic
{
    None, Logo, Identifiers, History, Layers, Chip, Board, Gpu, Database, Wifi, Monitor, System, Gear,
    Clock, Doc, Refresh, Swap, Search, Copy, Download, Upload, ChevronDown, ChevronRight, Check, Plus, Minus,
    Bookmark, ArrowRight, Pulse, Restore, Tower, Shield, Ram, Windows, Undo,
    WinMin, WinMax, WinRestore, WinClose
}

/// <summary>Vector icon set drawn on a 24×24 grid (stroke style), scaled to any size.</summary>
public static class Icons
{
    public static Ic ForComponent(string c) => c switch
    {
        "BIOS" => Ic.Chip, "Motherboard" => Ic.Board, "CPU" => Ic.Chip, "GPU" => Ic.Gpu, "Storage" => Ic.Database,
        "Network" => Ic.Wifi, "Displays" => Ic.Monitor, "System" => Ic.System, _ => Ic.Layers
    };

    public static Ic ForGroup(string component, string group)
    {
        if (group.StartsWith("BIOS (")) return Ic.Board;
        if (group == "Chassis") return Ic.Tower;
        if (group.Contains("rchitecture")) return Ic.Layers;
        if (group.Contains("river")) return Ic.Chip;
        if (group == "Volumes") return Ic.Database;
        if (group == "TPM") return Ic.Shield;
        if (group.StartsWith("Memory")) return Ic.Ram;
        if (group == "Windows") return Ic.Windows;
        if (group == "SMBIOS") return Ic.Chip;
        return ForComponent(component);
    }

    /// <summary>Draws icon centred at (cx,cy), size in reference px, stroke in reference px.</summary>
    public static void Draw(Graphics g, Ic ic, float cx, float cy, float size, Color c, float stroke = 1.8f)
    {
        if (ic == Ic.None) return;
        var st = g.Save();
        g.TranslateTransform(cx - size / 2, cy - size / 2);
        float s = size / 24f;
        g.ScaleTransform(s, s);
        using var pen = new Pen(c, stroke / s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var br = new SolidBrush(c);
        void L(float x1, float y1, float x2, float y2) => g.DrawLine(pen, x1, y1, x2, y2);
        void P(params float[] xy) { var pts = new PointF[xy.Length / 2]; for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(xy[i * 2], xy[i * 2 + 1]); g.DrawLines(pen, pts); }
        void Poly(params float[] xy) { var pts = new PointF[xy.Length / 2]; for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(xy[i * 2], xy[i * 2 + 1]); g.DrawPolygon(pen, pts); }
        void R(float x, float y, float w, float h, float r) { using var p = D.Round(new RectangleF(x, y, w, h), r); g.DrawPath(pen, p); }
        void Arc(float cxx, float cyy, float rad, float start, float sweep) => g.DrawArc(pen, cxx - rad, cyy - rad, rad * 2, rad * 2, start, sweep);
        void Dot(float x, float y, float r) => g.FillEllipse(br, x - r, y - r, r * 2, r * 2);

        switch (ic)
        {
            case Ic.Logo:
            case Ic.Layers:
                Poly(12, 2.5f, 21.5f, 7.2f, 12, 11.9f, 2.5f, 7.2f);
                P(2.5f, 11.9f, 12, 16.6f, 21.5f, 11.9f);
                P(2.5f, 16.6f, 12, 21.3f, 21.5f, 16.6f);
                break;
            case Ic.Identifiers:
                R(2.5f, 4, 19, 16, 2.2f);
                L(6.5f, 9, 10.5f, 9); L(6.5f, 12, 10.5f, 12); L(6.5f, 15, 10.5f, 15);
                L(13.5f, 9, 17.5f, 9); L(13.5f, 15, 17.5f, 15);
                L(14.5f, 12, 17.5f, 12);
                break;
            case Ic.History:
                Arc(12.5f, 12, 9, 200, 310);
                P(3.2f, 4.6f, 3.6f, 9.0f, 8.0f, 8.6f);
                P(12.5f, 7, 12.5f, 12, 16, 14);
                break;
            case Ic.Chip:
                R(6, 6, 12, 12, 1.6f);
                R(9.3f, 9.3f, 5.4f, 5.4f, 0.6f);
                foreach (var v in new[] { 9.5f, 12f, 14.5f })
                { L(v, 2.5f, v, 6); L(v, 18, v, 21.5f); L(2.5f, v, 6, v); L(18, v, 21.5f, v); }
                break;
            case Ic.Board:
                R(2.5f, 5, 19, 14, 2);
                R(5.8f, 8.2f, 4.4f, 7.6f, 0.6f);
                L(13, 9, 18.5f, 9); L(13, 12, 18.5f, 12); L(13, 15, 18.5f, 15);
                break;
            case Ic.Gpu:
                R(2, 6, 20, 12, 2.2f);
                Arc(8, 12, 2.6f, 0, 360); Arc(16, 12, 2.6f, 0, 360);
                break;
            case Ic.Database:
                g.DrawEllipse(pen, 3.5f, 2.5f, 17, 6);
                P(3.5f, 5.5f, 3.5f, 18.5f);
                P(20.5f, 5.5f, 20.5f, 18.5f);
                g.DrawArc(pen, 3.5f, 9, 17, 6, 0, 180);
                g.DrawArc(pen, 3.5f, 15.5f, 17, 6, 0, 180);
                break;
            case Ic.Wifi:
                Arc(12, 20.5f, 15.5f, 223, 94);
                Arc(12, 20.5f, 10.5f, 223, 94);
                Arc(12, 20.5f, 5.6f, 223, 94);
                Dot(12, 19.6f, 1.6f);
                break;
            case Ic.Monitor:
                R(2.5f, 3.5f, 19, 13.5f, 2);
                L(12, 17, 12, 20.5f); L(8, 20.5f, 16, 20.5f);
                break;
            case Ic.System:
                R(2.5f, 3.5f, 19, 13.5f, 2);
                L(12, 17, 12, 20.5f); L(7, 20.5f, 17, 20.5f);
                break;
            case Ic.Gear:
            {
                var pts = new List<PointF>();
                int teeth = 8;
                for (int i = 0; i < teeth * 4; i++)
                {
                    double a = (i / (double)(teeth * 4)) * Math.PI * 2 - Math.PI / 2 + Math.PI / (teeth * 4);
                    float r = (i % 4 == 0 || i % 4 == 1) ? 10.2f : 7.6f;
                    pts.Add(new PointF(12 + (float)Math.Cos(a) * r, 12 + (float)Math.Sin(a) * r));
                }
                g.DrawPolygon(pen, pts.ToArray());
                Arc(12, 12, 3.2f, 0, 360);
                break;
            }
            case Ic.Clock:
                Arc(12, 12, 9.5f, 0, 360);
                P(12, 6.8f, 12, 12, 15.5f, 14);
                break;
            case Ic.Doc:
                Poly(5.5f, 2.5f, 14, 2.5f, 19, 7.5f, 19, 21.5f, 5.5f, 21.5f);
                P(14, 2.5f, 14, 7.5f, 19, 7.5f);
                L(8.8f, 13, 15.6f, 13); L(8.8f, 17, 15.6f, 17);
                break;
            case Ic.Refresh:
                Arc(12, 12, 8.6f, 195, 120);
                P(19.6f, 3.6f, 19.6f, 8.0f, 15.2f, 8.0f);
                Arc(12, 12, 8.6f, 15, 120);
                P(4.4f, 20.4f, 4.4f, 16.0f, 8.8f, 16.0f);
                break;
            case Ic.Swap:
                L(3.5f, 8, 20, 8); P(16, 4, 20, 8, 16, 12);
                L(20.5f, 16, 4, 16); P(8, 12, 4, 16, 8, 20);
                break;
            case Ic.Search:
                Arc(10.5f, 10.5f, 7, 0, 360); L(15.6f, 15.6f, 21, 21);
                break;
            case Ic.Copy:
                R(8.5f, 8.5f, 12.5f, 12.5f, 2);
                {
                    using var p = new GraphicsPath();
                    p.AddLine(5.5f, 15.5f, 5, 15.5f);
                    p.AddArc(3, 11.5f, 4, 4, 90, 90);
                    p.AddLine(3, 13.5f, 3, 5);
                    p.AddArc(3, 3, 4, 4, 180, 90);
                    p.AddLine(5, 3, 13.5f, 3);
                    p.AddArc(11.5f, 3, 4, 4, 270, 90);
                    p.AddLine(15.5f, 5, 15.5f, 5.5f);
                    g.DrawPath(pen, p);
                }
                break;
            case Ic.Download:
                L(12, 3, 12, 15); P(7, 10, 12, 15, 17, 10);
                P(3.5f, 15, 3.5f, 20.5f, 20.5f, 20.5f, 20.5f, 15);
                break;
            case Ic.Upload:
                L(12, 15, 12, 3.5f); P(7, 8.5f, 12, 3.5f, 17, 8.5f);
                P(3.5f, 15, 3.5f, 20.5f, 20.5f, 20.5f, 20.5f, 15);
                break;
            case Ic.ChevronDown: P(6, 9, 12, 15, 18, 9); break;
            case Ic.ChevronRight: P(9, 6, 15, 12, 9, 18); break;
            case Ic.Check: P(4.5f, 12.5f, 9.5f, 17.5f, 20, 7); break;
            case Ic.Plus: L(12, 4.5f, 12, 19.5f); L(4.5f, 12, 19.5f, 12); break;
            case Ic.Minus: L(5, 12, 19, 12); break;
            case Ic.Bookmark: Poly(6, 3, 18, 3, 18, 21, 12, 16.5f, 6, 21); break;
            case Ic.ArrowRight: L(4.5f, 12, 19, 12); P(13, 6, 19, 12, 13, 18); break;
            case Ic.Pulse: P(2, 12.5f, 6.5f, 12.5f, 9.3f, 5, 14.6f, 19.5f, 17.4f, 12.5f, 22, 12.5f); break;
            case Ic.Restore:
            case Ic.Undo:
                Arc(12.5f, 12.5f, 8.8f, 205, 305);
                P(3.4f, 4.4f, 3.8f, 9.3f, 8.7f, 8.9f);
                break;
            case Ic.Tower:
                R(6.5f, 2.5f, 11, 19, 2);
                L(9.5f, 6.5f, 14.5f, 6.5f);
                Dot(12, 17, 1.2f);
                break;
            case Ic.Shield:
                { using var p = new GraphicsPath(); p.AddLines(new[] { new PointF(12, 2.5f), new PointF(19.5f, 5.5f), new PointF(19.5f, 11.5f) }); p.AddBezier(19.5f, 11.5f, 19.5f, 16.5f, 16, 19.5f, 12, 21.5f); p.AddBezier(12, 21.5f, 8, 19.5f, 4.5f, 16.5f, 4.5f, 11.5f); p.AddLines(new[] { new PointF(4.5f, 11.5f), new PointF(4.5f, 5.5f) }); p.CloseFigure(); g.DrawPath(pen, p); }
                break;
            case Ic.Ram:
                R(2, 6.5f, 20, 10, 1.4f);
                L(6, 16.5f, 6, 19.5f); L(10, 16.5f, 10, 19.5f); L(14, 16.5f, 14, 19.5f); L(18, 16.5f, 18, 19.5f);
                R(5.5f, 9.5f, 3.4f, 4, 0.4f); R(10.3f, 9.5f, 3.4f, 4, 0.4f); R(15.1f, 9.5f, 3.4f, 4, 0.4f);
                break;
            case Ic.Windows:
                R(3, 3, 8, 8, 0.5f); R(13, 3, 8, 8, 0.5f); R(3, 13, 8, 8, 0.5f); R(13, 13, 8, 8, 0.5f);
                break;
            case Ic.WinMin: L(6, 12, 18, 12); break;
            case Ic.WinMax: R(6, 6, 12, 12, 0.5f); break;
            case Ic.WinRestore: R(5.5f, 8.5f, 10, 10, 0.5f); P(8.5f, 8.5f, 8.5f, 5.5f, 18.5f, 5.5f, 18.5f, 15.5f, 15.5f, 15.5f); break;
            case Ic.WinClose: L(6.5f, 6.5f, 17.5f, 17.5f); L(17.5f, 6.5f, 6.5f, 17.5f); break;
        }
        g.Restore(st);
    }
}
