using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace CpuSimulator.UI;

/// <summary>
/// Flat button with rounded corners (GraphicsPath) and palette-driven hover / pressed states.
/// </summary>
public class ModernButton : Button, IThemeable
{
    private Palette _p = ThemeManager.Current;
    private bool _hover;
    private bool _pressed;

    public ModernButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        DoubleBuffered = true;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Font = AppFonts.UiBold;
        Cursor = Cursors.Hand;
        Size = new Size(110, 32);
    }

    /// <summary>Draws the button filled with the accent color.</summary>
    [DefaultValue(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Accent { get; set; }

    /// <summary>Corner radius in pixels.</summary>
    [DefaultValue(6)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Radius { get; set; } = 6;

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left) _pressed = true;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.Clear(Parent?.BackColor ?? _p.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color fill, text, border;
        if (Accent)
        {
            fill = _pressed ? GraphicsExtensions.Blend(_p.Accent, Color.Black, 0.25f)
                 : _hover ? GraphicsExtensions.Blend(_p.Accent, Color.White, 0.15f)
                 : _p.Accent;
            text = _p.OnAccent;
            border = fill;
        }
        else
        {
            fill = _pressed ? _p.Pressed : _hover ? _p.Hover : _p.PanelAlt;
            text = _p.Text;
            border = _hover ? _p.Accent.WithAlpha(150) : _p.Border;
        }

        if (!Enabled)
        {
            fill = GraphicsExtensions.Blend(fill, _p.Background, 0.5f);
            text = _p.TextMuted;
        }

        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var brush = new SolidBrush(fill)) g.FillRounded(brush, r, Radius);
        using (var pen = new Pen(border)) g.DrawRounded(pen, r, Radius);

        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(_p.Accent.WithAlpha(120)) { DashStyle = DashStyle.Dot };
            g.DrawRounded(focus, RectangleF.Inflate(r, -3, -3), Math.Max(2, Radius - 2));
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}
