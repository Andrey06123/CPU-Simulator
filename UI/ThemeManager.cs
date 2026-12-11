namespace CpuSimulator.UI;

/// <summary>Implemented by custom controls that paint themselves with the current <see cref="Palette"/>.</summary>
public interface IThemeable
{
    /// <summary>Applies <paramref name="palette"/> to the control (children are handled by the caller).</summary>
    void ApplyTheme(Palette palette);
}

/// <summary>Shared fonts. "Cascadia Code" is used for code when installed, otherwise "Consolas".</summary>
public static class AppFonts
{
    private static readonly string CodeFamily = PickFamily("Cascadia Code", "Cascadia Mono", "Consolas", "Courier New");

    public static Font Ui { get; } = new("Segoe UI", 9f);
    public static Font UiBold { get; } = new("Segoe UI Semibold", 9f);
    public static Font UiSmall { get; } = new("Segoe UI", 8f);
    public static Font Header { get; } = new("Segoe UI Semibold", 8f);
    public static Font Title { get; } = new("Segoe UI", 11f, FontStyle.Bold);
    public static Font Code { get; } = new(CodeFamily, 10f);
    public static Font CodeSmall { get; } = new(CodeFamily, 8.5f);
    public static Font CodeTiny { get; } = new(CodeFamily, 7.5f);
    public static Font CodeBold { get; } = new(CodeFamily, 9f, FontStyle.Bold);
    public static Font Symbol { get; } = new("Segoe UI Symbol", 9f);

    private static string PickFamily(params string[] names)
    {
        var installed = FontFamily.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.FirstOrDefault(installed.Contains) ?? FontFamily.GenericMonospace.Name;
    }
}

/// <summary>
/// Applies a <see cref="Palette"/> recursively to a control tree and keeps every window in sync
/// when the theme changes.
/// </summary>
/// <remarks>
/// Standard WinForms controls are styled by type (flat borders, palette colors, dark native
/// scrollbars); custom controls implement <see cref="IThemeable"/> and paint themselves.
/// </remarks>
public static class ThemeManager
{
    /// <summary>The active palette.</summary>
    public static Palette Current { get; private set; } = Palette.Dark;

    /// <summary>Raised after the palette changed.</summary>
    public static event EventHandler? ThemeChanged;

    /// <summary>Switches the palette and re-themes every open form.</summary>
    public static void SetTheme(Palette palette)
    {
        Current = palette;
        foreach (Form form in Application.OpenForms) Apply(form);
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Toggles between dark and light.</summary>
    public static void Toggle() => SetTheme(Current.IsDark ? Palette.Light : Palette.Dark);

    /// <summary>Recursively applies the current palette to <paramref name="root"/> and its children.</summary>
    public static void Apply(Control root)
    {
        var p = Current;
        root.SuspendLayout();
        try
        {
            ApplyOne(root, p);
            foreach (Control child in root.Controls) Apply(child);
        }
        finally
        {
            root.ResumeLayout(false);
        }

        root.Invalidate(true);
    }

    private static void ApplyOne(Control c, Palette p)
    {
        switch (c)
        {
            case Form form:
                form.BackColor = p.Background;
                form.ForeColor = p.Text;
                if (form.IsHandleCreated) NativeMethods.SetDarkTitleBar(form.Handle, p.IsDark);
                else form.HandleCreated += (_, _) => NativeMethods.SetDarkTitleBar(form.Handle, Current.IsDark);
                break;

            case ToolStrip strip:
                StyleToolStrip(strip, p);
                break;

            case SplitContainer split:
                split.BackColor = p.Border;
                split.Panel1.BackColor = p.Background;
                split.Panel2.BackColor = p.Background;
                break;

            case DataGridView grid:
                StyleGrid(grid, p);
                break;

            case RichTextBox rtb:
                rtb.BackColor = p.EditorBackground;
                rtb.ForeColor = p.Text;
                rtb.BorderStyle = BorderStyle.None;
                ThemeScrollbars(rtb, p);
                break;

            case TextBox tb:
                tb.BackColor = p.Input;
                tb.ForeColor = p.Text;
                tb.BorderStyle = BorderStyle.FixedSingle;
                break;

            case ComboBox cb:
                StyleCombo(cb, p);
                break;

            case NumericUpDown nud:
                nud.BackColor = p.Input;
                nud.ForeColor = p.Text;
                nud.BorderStyle = BorderStyle.FixedSingle;
                break;

            case ListBox lb:
                lb.BackColor = p.EditorBackground;
                lb.ForeColor = p.Text;
                lb.BorderStyle = BorderStyle.None;
                ThemeScrollbars(lb, p);
                break;

            case Button btn when c is not IThemeable:
                btn.FlatStyle = FlatStyle.Flat;
                btn.FlatAppearance.BorderColor = p.Border;
                btn.FlatAppearance.MouseOverBackColor = p.Hover;
                btn.FlatAppearance.MouseDownBackColor = p.Pressed;
                btn.BackColor = p.PanelAlt;
                btn.ForeColor = p.Text;
                break;

            case CheckBox chk:
                chk.FlatStyle = FlatStyle.Flat;
                chk.FlatAppearance.BorderColor = p.Border;
                chk.FlatAppearance.CheckedBackColor = p.Accent;
                chk.ForeColor = p.Text;
                break;

            case TrackBar tb:
                tb.BackColor = tb.Parent?.BackColor ?? p.Panel;
                break;

            case TabPage page:
                page.BackColor = p.Panel;
                page.ForeColor = p.Text;
                break;

            case Label label when c is not IThemeable:
                label.ForeColor = label.Tag as string == "muted" ? p.TextMuted : p.Text;
                break;

            case Panel panel when c is not IThemeable:
                panel.BackColor = panel.Tag as string == "background" ? p.Background : p.Panel;
                panel.ForeColor = p.Text;
                if (panel.AutoScroll) ThemeScrollbars(panel, p);
                break;
        }

        if (c is IThemeable themeable) themeable.ApplyTheme(p);
    }

    /// <summary>Styles a <see cref="DataGridView"/>: flat, no grid clutter, dark headers, accent selection.</summary>
    public static void StyleGrid(DataGridView grid, Palette p)
    {
        grid.EnableHeadersVisualStyles = false;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.RowHeadersVisible = false;
        grid.BackgroundColor = p.Panel;
        grid.GridColor = p.Panel == p.PanelAlt ? p.Border : GraphicsExtensions.Blend(p.Panel, p.Border, 0.45f);
        grid.DefaultCellStyle.BackColor = p.Panel;
        grid.DefaultCellStyle.ForeColor = p.Text;
        grid.DefaultCellStyle.SelectionBackColor = p.Selection;
        grid.DefaultCellStyle.SelectionForeColor = p.Text;
        grid.DefaultCellStyle.Font = AppFonts.CodeSmall;
        grid.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
        grid.AlternatingRowsDefaultCellStyle.BackColor = p.Panel;
        grid.ColumnHeadersDefaultCellStyle.BackColor = p.PanelAlt;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = p.TextMuted;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = p.PanelAlt;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = p.TextMuted;
        grid.ColumnHeadersDefaultCellStyle.Font = AppFonts.Header;
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = 26;
        grid.RowTemplate.Height = 22;
        grid.AllowUserToResizeRows = false;
        ThemeScrollbars(grid, p);
        foreach (Control child in grid.Controls) ThemeScrollbars(child, p);
    }

    /// <summary>Styles a ToolStrip / MenuStrip / StatusStrip with the dark renderer.</summary>
    public static void StyleToolStrip(ToolStrip strip, Palette p)
    {
        strip.Renderer = new DarkToolStripRenderer(p);
        strip.BackColor = strip is StatusStrip ? p.Panel : p.Background;
        strip.ForeColor = p.Text;
        foreach (ToolStripItem item in strip.Items) StyleItem(item, p);
    }

    private static void StyleItem(ToolStripItem item, Palette p)
    {
        if (item.Tag is string tag)
        {
            item.ForeColor = tag switch
            {
                "accent" => p.Accent,
                "muted" => p.TextMuted,
                "secondary" => p.Secondary,
                _ => p.Text,
            };
        }
        else
        {
            item.ForeColor = p.Text;
        }

        switch (item)
        {
            case ToolStripComboBox tcb:
                StyleCombo(tcb.ComboBox, p);
                break;
            case ToolStripControlHost host:
                host.BackColor = p.Background;
                Apply(host.Control);
                break;
            case ToolStripMenuItem menu:
                menu.DropDown.BackColor = p.Panel;
                foreach (ToolStripItem sub in menu.DropDownItems) StyleItem(sub, p);
                break;
        }
    }

    private static void StyleCombo(ComboBox cb, Palette p)
    {
        cb.FlatStyle = FlatStyle.Flat;
        cb.BackColor = p.Input;
        cb.ForeColor = p.Text;
        if (cb.IsHandleCreated)
        {
            try
            {
                NativeMethods.SetWindowTheme(cb.Handle, p.IsDark ? "DarkMode_CFD" : "CFD", null);
            }
            catch (DllNotFoundException)
            {
            }
        }
    }

    private static void ThemeScrollbars(Control c, Palette p)
    {
        if (c.IsHandleCreated)
        {
            NativeMethods.SetScrollbarTheme(c, p.IsDark);
        }
        else
        {
            void Handler(object? s, EventArgs e)
            {
                c.HandleCreated -= Handler;
                NativeMethods.SetScrollbarTheme(c, Current.IsDark);
            }

            c.HandleCreated += Handler;
        }
    }
}
