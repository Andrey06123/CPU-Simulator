using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>
/// Register view: R0–R15, PC and the flags. The global format is chosen in the ComboBox; any row
/// can override it through the context menu. Changed values flash briefly.
/// </summary>
public sealed class RegisterPanel : UserControl, IThemeable
{
    private const int PcRow = RegisterFile.Count;
    private const int FlagsRow = RegisterFile.Count + 1;

    private readonly ComboBox _format = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
    private readonly DataGridView _grid = new();
    private readonly ContextMenuStrip _menu = new();
    private readonly FlashTracker<int> _flash = new();
    private readonly ThemedToolTip _toolTip = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 40 };
    private readonly Dictionary<int, NumberFormat> _rowFormats = new();
    private readonly int[] _previous = new int[RegisterFile.Count + 2];
    private Palette _p = ThemeManager.Current;
    private CpuState? _state;
    private int _menuRow = -1;

    public RegisterPanel()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(8, 7, 8, 5) };
        var caption = new Label { Text = "Format", AutoSize = true, Location = new Point(10, 11), Tag = "muted", Font = AppFonts.UiSmall };
        _format.Items.AddRange(NumberFormatter.Names);
        _format.SelectedIndex = 0;
        _format.Location = new Point(60, 7);
        _format.SelectedIndexChanged += (_, _) => RefreshValues(false);
        top.Controls.Add(_format);
        top.Controls.Add(caption);

        _grid.Dock = DockStyle.Fill;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.ShowCellToolTips = false;
        _grid.CellMouseEnter += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            string tip = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].ToolTipText;
            if (tip.Length == 0) return;
            var pt = _grid.PointToClient(Cursor.Position);
            _toolTip.ShowAt(tip, _grid, pt.X + 16, pt.Y + 18);
        };
        _grid.CellMouseLeave += (_, _) => _toolTip.Hide(_grid);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Reg", HeaderText = "REG", Width = this.Px(72), SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Value", HeaderText = "VALUE", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Writer", HeaderText = "LAST WRITER", Width = this.Px(120), SortMode = DataGridViewColumnSortMode.NotSortable });
        for (int i = 0; i < RegisterFile.Count; i++) _grid.Rows.Add($"R{i}", "0", string.Empty);
        _grid.Rows.Add("PC", "0", string.Empty);
        _grid.Rows.Add("FLAGS", string.Empty, string.Empty);
        _grid.CellFormatting += OnCellFormatting;
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0) return;
            _menuRow = e.RowIndex;
            _grid.ClearSelection();
            _grid.Rows[e.RowIndex].Selected = true;
        };

        for (int f = 0; f < NumberFormatter.Names.Length; f++)
        {
            var format = (NumberFormat)f;
            var item = new ToolStripMenuItem("Show as " + NumberFormatter.Names[f]);
            item.Click += (_, _) =>
            {
                if (_menuRow >= 0 && _menuRow != FlagsRow) _rowFormats[_menuRow] = format;
                RefreshValues(false);
            };
            _menu.Items.Add(item);
        }

        _menu.Items.Add(new ToolStripSeparator());
        var reset = new ToolStripMenuItem("Use panel format");
        reset.Click += (_, _) =>
        {
            _rowFormats.Remove(_menuRow);
            RefreshValues(false);
        };
        _menu.Items.Add(reset);
        _menu.Opening += (_, e) =>
        {
            if (_menuRow < 0 || _menuRow == FlagsRow) e.Cancel = true;
            foreach (var mi in _menu.Items.OfType<ToolStripMenuItem>())
                mi.Checked = mi != reset && _rowFormats.TryGetValue(_menuRow, out var rf) && mi.Text == "Show as " + NumberFormatter.Names[(int)rf];
        };
        _grid.ContextMenuStrip = _menu;

        _timer.Tick += (_, _) =>
        {
            if (!_flash.IsActive) _timer.Stop();
            _grid.Invalidate();
        };

        Controls.Add(_grid);
        Controls.Add(top);
    }

    private NumberFormat GlobalFormat => (NumberFormat)Math.Max(0, _format.SelectedIndex);

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        BackColor = palette.Panel;
        ThemeManager.StyleToolStrip(_menu, palette);
        _grid.Invalidate();
    }

    /// <summary>Displays <paramref name="state"/>; when <paramref name="flashChanges"/> is set, changed registers flash.</summary>
    public void ShowState(CpuState state, bool flashChanges)
    {
        _state = state;
        if (!flashChanges) _flash.Clear();
        RefreshValues(flashChanges);
    }

    private void RefreshValues(bool flashChanges)
    {
        if (_state is null) return;
        var regs = _state.Registers;
        for (int i = 0; i < RegisterFile.Count; i++)
        {
            int v = regs.Read(i);
            Update(i, v, flashChanges);
            _grid.Rows[i].Cells[2].Value = _state.LastWriter[i] is { } w ? $"{w.Label} {w.Op}" : string.Empty;
        }

        Update(PcRow, _state.Pc, flashChanges);
        int flags = (int)_state.Flags;
        if (flags != _previous[FlagsRow] && flashChanges) _flash.Mark(FlagsRow);
        _previous[FlagsRow] = flags;
        _grid.Rows[FlagsRow].Cells[1].Value = Cpu.FlagsText(_state.Flags);

        // Non-virtual grids do not raise CellToolTipTextNeeded, so tooltips are assigned per cell.
        foreach (DataGridViewRow row in _grid.Rows)
        {
            string tip = TooltipFor(row.Index);
            foreach (DataGridViewCell cell in row.Cells) cell.ToolTipText = tip;
        }
        if (_flash.IsActive) _timer.Start();
        _grid.Invalidate();
    }

    private void Update(int row, int value, bool flashChanges)
    {
        if (flashChanges && value != _previous[row]) _flash.Mark(row);
        _previous[row] = value;
        var format = _rowFormats.TryGetValue(row, out var f) ? f : GlobalFormat;
        _grid.Rows[row].Cells[1].Value = NumberFormatter.Format(value, format);
    }

    private void OnCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.CellStyle is null) return;
        float k = _flash.Intensity(e.RowIndex);
        Color baseBack = e.RowIndex >= PcRow ? _p.PanelAlt : _p.Panel;
        e.CellStyle.BackColor = k > 0 ? GraphicsExtensions.Blend(baseBack, _p.Accent, 0.35f * k) : baseBack;
        e.CellStyle.ForeColor = e.ColumnIndex switch
        {
            0 => e.RowIndex >= PcRow ? _p.Secondary : _p.Accent,
            1 when e.RowIndex == 0 => _p.TextMuted,
            1 when k > 0 => GraphicsExtensions.Blend(_p.Text, _p.Accent, k),
            2 => _p.TextMuted,
            _ => _p.Text,
        };
        e.CellStyle.SelectionBackColor = _p.Selection;
        e.CellStyle.SelectionForeColor = _p.Text;
    }

    private string TooltipFor(int rowIndex)
    {
        if (_state is null || rowIndex < 0) return string.Empty;
        if (rowIndex == FlagsRow)
        {
            return "Z: result was zero\nN: result was negative (bit 31)\nC: carry out of bit 31 (SUB: no borrow)\nV: signed overflow\n" +
                            "Flags are written when an ALU instruction retires in WB.";
        }

        int value = rowIndex == PcRow ? _state.Pc : _state.Registers.Read(rowIndex);
        string name = rowIndex == PcRow ? "PC — address of the next instruction to fetch" :
            rowIndex == 0 ? "R0 — hard-wired to zero, writes are ignored" : $"R{rowIndex}";
        string writer = rowIndex < RegisterFile.Count && _state.LastWriter[rowIndex] is { } w ? $"\nLast written by {w.Label}: {w.Text}" : string.Empty;
        return name + Environment.NewLine + NumberFormatter.Describe(value) + writer + "\nRight-click to change this row's format.";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }
}
