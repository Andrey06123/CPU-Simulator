using System.Drawing.Drawing2D;

namespace CpuSimulator.UI;

/// <summary>Drawing helpers shared by the custom-painted controls.</summary>
public static class GraphicsExtensions
{
    /// <summary>Scales a 96-DPI pixel length to the control's monitor DPI (DataGridView column widths are not auto-scaled).</summary>
    public static int Px(this Control control, int pixels) => (int)Math.Round(pixels * control.DeviceDpi / 96f);

    /// <summary>Builds a rounded rectangle path.</summary>
    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }

        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRounded(this Graphics g, Brush brush, RectangleF r, float radius)
    {
        using var path = RoundedRect(r, radius);
        g.FillPath(brush, path);
    }

    public static void DrawRounded(this Graphics g, Pen pen, RectangleF r, float radius)
    {
        using var path = RoundedRect(r, radius);
        g.DrawPath(pen, path);
    }

    /// <summary>Linear blend between two colors (t = 0 → a, t = 1 → b).</summary>
    public static Color Blend(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)(a.A + (b.A - a.A) * t),
            (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t),
            (int)(a.B + (b.B - a.B) * t));
    }

    /// <summary>Same color with a different alpha.</summary>
    public static Color WithAlpha(this Color c, int alpha) => Color.FromArgb(Math.Clamp(alpha, 0, 255), c.R, c.G, c.B);

    /// <summary>Draws a centered string.</summary>
    public static void DrawCentered(this Graphics g, string text, Font font, Color color, RectangleF r)
    {
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, r, sf);
    }

    /// <summary>Draws a left-aligned, vertically centered string with ellipsis.</summary>
    public static void DrawLeft(this Graphics g, string text, Font font, Color color, RectangleF r)
    {
        using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, r, sf);
    }

    /// <summary>Draws an arrow head at <paramref name="tip"/> pointing along <paramref name="from"/> → <paramref name="tip"/>.</summary>
    public static void DrawArrowHead(this Graphics g, Brush brush, PointF from, PointF tip, float size)
    {
        float dx = tip.X - from.X, dy = tip.Y - from.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 0.01f) return;
        dx /= len;
        dy /= len;
        var p1 = new PointF(tip.X - dx * size - dy * size * 0.55f, tip.Y - dy * size + dx * size * 0.55f);
        var p2 = new PointF(tip.X - dx * size + dy * size * 0.55f, tip.Y - dy * size - dx * size * 0.55f);
        g.FillPolygon(brush, new[] { tip, p1, p2 });
    }
}
