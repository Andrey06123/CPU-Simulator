using System.ComponentModel;

namespace CpuSimulator.UI;

/// <summary>
/// Thin caption bar used at the top of each panel ("EDITOR", "DATAPATH", ...). Small tool
/// controls (filters, buttons) can be added with <see cref="AddTool"/>; they are laid out in a
/// right-docked flow panel.
/// </summary>
public sealed class SectionHeader : Control, IThemeable
{
    private readonly FlowLayoutPanel _tools = new()
    {
        Dock = DockStyle.Right,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        WrapContents = false,
        FlowDirection = FlowDirection.LeftToRight,
        Padding = new Padding(0, 3, 6, 0),
        Margin = Padding.Empty,
    };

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
        Controls.Add(_tools);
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

    /// <summary>Adds a small control to the right side of the header.</summary>
    public void AddTool(Control control)
    {
        control.Margin = new Padding(6, 0, 0, 0);
        _tools.Controls.Add(control);
    }

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        BackColor = palette.Panel;
        _tools.BackColor = palette.Panel;
        Invalidate();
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
            int reserved = _tools.Controls.Count > 0 ? _tools.Width : 0;
            TextRenderer.DrawText(g, _detail, AppFonts.UiSmall, new Rectangle(24 + size.Width, 0, Math.Max(0, Width - 30 - size.Width - reserved), Height),
                _p.Accent, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.Left);
        }

        using var pen = new Pen(_p.Border);
        g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}
