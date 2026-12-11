using System.ComponentModel;

namespace CpuSimulator.UI;

/// <summary>
/// Thin caption bar used at the top of each panel ("EDITOR", "DATAPATH", ...). Child controls
/// added to it are laid out from the right edge, so it can host small selectors.
/// </summary>
public sealed class SectionHeader : Control, IThemeable
{
    private Palette _p = ThemeManager.Current;
    private string _detail = string.Empty;

    public SectionHeader(string title)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        Text = title;
        Dock = DockStyle.Top;
        Height = 30;
        Font = AppFonts.Header;
        Padding = new Padding(0, 3, 6, 3);
    }

    /// <summary>Secondary text drawn after the title in the accent color.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Detail
    {
        get => _detail;
        set
        {
            if (_detail == value) return;
            _detail = value;
            Invalidate();
        }
    }

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        BackColor = palette.Panel;
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        int x = Width - Padding.Right;
        foreach (Control c in Controls.Cast<Control>().Reverse())
        {
            if (!c.Visible) continue;
            x -= c.Width;
            c.Location = new Point(x, (Height - c.Height) / 2);
            x -= 6;
        }
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        PerformLayout();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_p.Panel);
        using (var accent = new SolidBrush(_p.Accent)) g.FillRectangle(accent, 10, Height / 2 - 6, 3, 12);
        string title = Text.ToUpperInvariant();
        var size = TextRenderer.MeasureText(g, title, Font);
        TextRenderer.DrawText(g, title, Font, new Point(20, (Height - size.Height) / 2), _p.TextMuted);
        if (_detail.Length > 0)
        {
            TextRenderer.DrawText(g, _detail, AppFonts.UiSmall, new Rectangle(24 + size.Width, 0, Math.Max(0, Width - 30 - size.Width - ReservedRight()), Height),
                _p.Accent, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.Left);
        }

        using var pen = new Pen(_p.Border);
        g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }

    private int ReservedRight() => Controls.Cast<Control>().Where(c => c.Visible).Sum(c => c.Width + 6) + Padding.Right;
}
