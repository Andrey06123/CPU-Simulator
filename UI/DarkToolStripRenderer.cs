using System.Drawing.Drawing2D;

namespace CpuSimulator.UI;

/// <summary>
/// ToolStrip / MenuStrip / StatusStrip renderer matching the palette: flat backgrounds, rounded
/// hover and pressed highlights, thin separators and no 3D borders.
/// </summary>
public sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
{
    private readonly Palette _p;

    public DarkToolStripRenderer(Palette palette) : base(new PaletteColorTable(palette))
    {
        _p = palette;
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        Color back = e.ToolStrip switch
        {
            ToolStripDropDown => _p.Panel,
            StatusStrip => _p.Panel,
            _ => _p.Background,
        };
        using var brush = new SolidBrush(back);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(_p.Border);
        var r = e.ToolStrip.ClientRectangle;
        switch (e.ToolStrip)
        {
            case ToolStripDropDown:
                e.Graphics.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);
                break;
            case StatusStrip:
                e.Graphics.DrawLine(pen, 0, 0, r.Width, 0);
                break;
            case MenuStrip:
                break;
            default:
                e.Graphics.DrawLine(pen, 0, r.Height - 1, r.Width, r.Height - 1);
                break;
        }
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item;
        bool isChecked = item is ToolStripButton { Checked: true };
        if (!item.Selected && !item.Pressed && !isChecked) return;
        Color fill = item.Pressed ? _p.Pressed : isChecked ? GraphicsExtensions.Blend(_p.Background, _p.Accent, 0.22f) : _p.Hover;
        DrawRoundedHighlight(e.Graphics, new Rectangle(Point.Empty, item.Size), fill, isChecked ? _p.Accent.WithAlpha(140) : Color.Empty);
    }

    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected && !e.Item.Pressed) return;
        DrawRoundedHighlight(e.Graphics, new Rectangle(Point.Empty, e.Item.Size), e.Item.Pressed ? _p.Pressed : _p.Hover, Color.Empty);
    }

    protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e) => OnRenderDropDownButtonBackground(e);

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item;
        if (!item.Enabled || (!item.Selected && !item.Pressed)) return;
        var r = new Rectangle(Point.Empty, item.Size);
        if (item.IsOnDropDown) r.Inflate(-3, -1);
        DrawRoundedHighlight(e.Graphics, r, item.Pressed && !item.IsOnDropDown ? _p.Pressed : _p.Hover, Color.Empty);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (!e.Item.Enabled) e.TextColor = GraphicsExtensions.Blend(_p.TextMuted, _p.Background, 0.35f);
        else if (e.Item.Tag is not string) e.TextColor = _p.Text;
        else e.TextColor = e.Item.ForeColor;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(_p.Border);
        var r = e.Item.ContentRectangle;
        if (e.Vertical)
        {
            int x = r.Width / 2;
            e.Graphics.DrawLine(pen, x, r.Top + 4, x, r.Bottom - 4);
        }
        else
        {
            int y = r.Height / 2;
            e.Graphics.DrawLine(pen, r.Left + 4, y, r.Right - 4, y);
        }
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item?.Enabled == false ? _p.TextMuted : _p.Text;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(_p.Panel);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        r.Inflate(2, 2);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(_p.Accent.WithAlpha(60)))
            e.Graphics.FillRounded(brush, r, 4);
        using var pen = new Pen(_p.Accent, 2f);
        e.Graphics.DrawLines(pen, new[]
        {
            new PointF(r.Left + r.Width * 0.25f, r.Top + r.Height * 0.52f),
            new PointF(r.Left + r.Width * 0.43f, r.Top + r.Height * 0.70f),
            new PointF(r.Left + r.Width * 0.76f, r.Top + r.Height * 0.32f),
        });
    }

    protected override void OnRenderStatusStripSizingGrip(ToolStripRenderEventArgs e)
    {
        // No grip: keeps the status bar flat.
    }

    private static void DrawRoundedHighlight(Graphics g, Rectangle r, Color fill, Color border)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rf = new RectangleF(r.X + 0.5f, r.Y + 1.5f, r.Width - 1.5f, r.Height - 3f);
        using (var brush = new SolidBrush(fill)) g.FillRounded(brush, rf, 5);
        if (border != Color.Empty)
        {
            using var pen = new Pen(border);
            g.DrawRounded(pen, rf, 5);
        }

        g.SmoothingMode = SmoothingMode.Default;
    }

    /// <summary>Color table so the base renderer's remaining defaults also follow the palette.</summary>
    private sealed class PaletteColorTable : ProfessionalColorTable
    {
        private readonly Palette _p;

        public PaletteColorTable(Palette p)
        {
            _p = p;
            UseSystemColors = false;
        }

        public override Color ToolStripDropDownBackground => _p.Panel;
        public override Color MenuBorder => _p.Border;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => _p.Hover;
        public override Color MenuItemSelectedGradientBegin => _p.Hover;
        public override Color MenuItemSelectedGradientEnd => _p.Hover;
        public override Color MenuItemPressedGradientBegin => _p.Panel;
        public override Color MenuItemPressedGradientEnd => _p.Panel;
        public override Color MenuStripGradientBegin => _p.Background;
        public override Color MenuStripGradientEnd => _p.Background;
        public override Color ToolStripGradientBegin => _p.Background;
        public override Color ToolStripGradientMiddle => _p.Background;
        public override Color ToolStripGradientEnd => _p.Background;
        public override Color ToolStripBorder => _p.Border;
        public override Color ImageMarginGradientBegin => _p.Panel;
        public override Color ImageMarginGradientMiddle => _p.Panel;
        public override Color ImageMarginGradientEnd => _p.Panel;
        public override Color SeparatorDark => _p.Border;
        public override Color SeparatorLight => _p.Border;
        public override Color StatusStripGradientBegin => _p.Panel;
        public override Color StatusStripGradientEnd => _p.Panel;
        public override Color ButtonSelectedHighlight => _p.Hover;
        public override Color ButtonSelectedBorder => Color.Transparent;
        public override Color ButtonPressedBorder => Color.Transparent;
        public override Color ButtonCheckedHighlight => _p.Pressed;
        public override Color CheckBackground => _p.Pressed;
        public override Color CheckSelectedBackground => _p.Pressed;
        public override Color GripDark => _p.Border;
        public override Color GripLight => _p.Background;
    }
}
