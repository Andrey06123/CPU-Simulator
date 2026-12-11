using System.Drawing.Drawing2D;

namespace CpuSimulator.UI;

/// <summary>
/// TabControl with owner-drawn tabs (<see cref="TabDrawMode.OwnerDrawFixed"/>) and a fully
/// user-painted background so no light system chrome shows in the dark theme.
/// </summary>
public sealed class DarkTabControl : TabControl, IThemeable
{
    private Palette _p = ThemeManager.Current;
    private int _hoverIndex = -1;

    public DarkTabControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        DrawMode = TabDrawMode.OwnerDrawFixed;
        SizeMode = TabSizeMode.Fixed;
        ItemSize = new Size(78, 30);
        Padding = new Point(12, 4);
        Font = AppFonts.UiBold;
    }

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        foreach (TabPage page in TabPages)
        {
            page.BackColor = palette.Panel;
            page.ForeColor = palette.Text;
        }

        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int index = -1;
        for (int i = 0; i < TabCount; i++)
            if (GetTabRect(i).Contains(e.Location)) index = i;
        if (index != _hoverIndex)
        {
            _hoverIndex = index;
            Invalidate();
        }

        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hoverIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_p.Background);
        if (TabCount == 0) return;

        // Page area frame.
        var header = GetTabRect(0);
        var page = new Rectangle(0, header.Bottom, Width - 1, Height - header.Bottom - 1);
        using (var pageBrush = new SolidBrush(_p.Panel)) g.FillRectangle(pageBrush, page);
        using (var border = new Pen(_p.Border))
        {
            g.DrawRectangle(border, page);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < TabCount; i++)
        {
            var r = GetTabRect(i);
            bool selected = i == SelectedIndex;
            bool hover = i == _hoverIndex;
            var rf = new RectangleF(r.X + 1, r.Y + 3, r.Width - 2, r.Height - 3);

            if (selected || hover)
            {
                using var brush = new SolidBrush(selected ? _p.Panel : _p.Hover);
                using var path = TopRounded(rf, 6);
                g.FillPath(brush, path);
            }

            if (selected)
            {
                using var accent = new SolidBrush(_p.Accent);
                g.FillRectangle(accent, rf.X + 6, rf.Y, rf.Width - 12, 2.5f);
            }

            Color text = selected ? _p.Text : hover ? _p.Text : _p.TextMuted;
            TextRenderer.DrawText(g, TabPages[i].Text, Font, Rectangle.Round(rf), text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    private static GraphicsPath TopRounded(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        path.CloseFigure();
        return path;
    }
}
