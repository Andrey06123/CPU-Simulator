using System.Globalization;
using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>
/// Hex dump of data memory (4 words per row) in a virtual-mode grid. Words written since the
/// last update flash; words whose block is in the cache are tinted, and words where a dirty
/// cache line holds a newer value than memory are shown in violet.
/// </summary>
public sealed class MemoryPanel : UserControl, IThemeable
{
    private const int WordsPerRow = 4;

    private readonly ComboBox _format = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly TextBox _goto = new() { Width = 70, PlaceholderText = "0x0000" };
    private readonly DataGridView _grid = new();
    private readonly FlashTracker<int> _flash = new();
    private readonly ThemedToolTip _toolTip = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 40 };
    private Palette _p = ThemeManager.Current;
    private CpuState? _state;
    private AssembledProgram? _program;
    private int[] _previous = Array.Empty<int>();

    public MemoryPanel()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 38 };
        var caption = new Label { Text = "Format", AutoSize = true, Location = new Point(10, 11), Tag = "muted", Font = AppFonts.UiSmall };
        _format.Items.AddRange(NumberFormatter.Names);
        _format.SelectedIndex = 0;
        _format.Location = new Point(60, 7);
        _format.SelectedIndexChanged += (_, _) =>
        {
            ResizeColumns();
            _grid.Invalidate();
        };
        var gotoLabel = new Label { Text = "Go to", AutoSize = true, Location = new Point(222, 11), Tag = "muted", Font = AppFonts.UiSmall };
        _goto.Location = new Point(262, 8);
        _goto.Font = AppFonts.CodeSmall;
        _goto.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            string text = _goto.Text.Trim();
            int address;
            if (_program != null && _program.DataLabels.TryGetValue(text, out int labelAddress)) address = labelAddress;
            else if (!Assembler.TryParseNumber(text, out address)) return;
            RevealAddress((uint)address, select: true);
        };
        top.Controls.AddRange(new Control[] { caption, _format, gotoLabel, _goto });

        _grid.Dock = DockStyle.Fill;
        _grid.VirtualMode = true;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _grid.ShowCellToolTips = false;
        _grid.CellMouseEnter += (_, e) =>
        {
            string? tip = TooltipFor(e.RowIndex, e.ColumnIndex);
            if (tip is null) return;
            var pt = _grid.PointToClient(Cursor.Position);
            _toolTip.ShowAt(tip, _grid, pt.X + 16, pt.Y + 18);
        };
        _grid.CellMouseLeave += (_, _) => _toolTip.Hide(_grid);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ADDRESS", Width = this.Px(70), SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "LABEL", Width = this.Px(64), SortMode = DataGridViewColumnSortMode.NotSortable });
        for (int i = 0; i < WordsPerRow; i++)
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = $"+{i * 4:X}", Width = this.Px(92), SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.CellValueNeeded += OnCellValueNeeded;
        _grid.CellFormatting += OnCellFormatting;

        _timer.Tick += (_, _) =>
        {
            if (!_flash.IsActive) _timer.Stop();
            _grid.Invalidate();
        };

        Controls.Add(_grid);
        Controls.Add(top);
    }

    private NumberFormat Format => (NumberFormat)Math.Max(0, _format.SelectedIndex);

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        BackColor = palette.Panel;
        _grid.Invalidate();
    }

    /// <summary>Shows the memory of <paramref name="state"/>.</summary>
    public void ShowState(CpuState state, AssembledProgram? program, bool flashChanges)
    {
        _state = state;
        _program = program;
        int words = state.Memory.Size / 4;
        if (_previous.Length != words)
        {
            _previous = new int[words];
            flashChanges = false;
        }

        if (!flashChanges) _flash.Clear();
        for (int w = 0; w < words; w++)
        {
            int v = state.Memory.ReadWord((uint)(w * 4));
            if (flashChanges && v != _previous[w]) _flash.Mark(w);
            _previous[w] = v;
        }

        int rows = state.Memory.Size / (WordsPerRow * 4);
        if (_grid.RowCount != rows) _grid.RowCount = rows;
        if (_flash.IsActive) _timer.Start();
        _grid.Invalidate();
    }

    /// <summary>Scrolls so the word at <paramref name="address"/> is visible.</summary>
    public void RevealAddress(uint address, bool select = false)
    {
        int row = (int)(address / (WordsPerRow * 4));
        if (row < 0 || row >= _grid.RowCount) return;
        int first = _grid.FirstDisplayedScrollingRowIndex;
        int visible = Math.Max(1, _grid.DisplayedRowCount(false));
        if (row < first || row >= first + visible) _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, row - visible / 3);
        if (select)
        {
            _grid.ClearSelection();
            _grid.Rows[row].Cells[2 + (int)(address % 16) / 4].Selected = true;
        }
    }

    private void ResizeColumns()
    {
        int width = Format switch
        {
            NumberFormat.Binary => 300,
            NumberFormat.Float => 110,
            NumberFormat.Signed => 100,
            _ => 92,
        };
        for (int i = 0; i < WordsPerRow; i++) _grid.Columns[2 + i].Width = this.Px(width);
    }

    private void OnCellValueNeeded(object? sender, DataGridViewCellValueEventArgs e)
    {
        if (_state is null) return;
        int rowAddress = e.RowIndex * WordsPerRow * 4;
        switch (e.ColumnIndex)
        {
            case 0:
                e.Value = $"0x{rowAddress:X4}";
                break;
            case 1:
                e.Value = Enumerable.Range(0, WordsPerRow).Select(i => _program?.DataLabelAt(rowAddress + i * 4)).FirstOrDefault(l => l != null) ?? string.Empty;
                break;
            default:
                int word = (rowAddress / 4) + e.ColumnIndex - 2;
                e.Value = NumberFormatter.Format(_previous[word], Format);
                break;
        }
    }

    private void OnCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (_state is null || e.CellStyle is null || e.RowIndex < 0) return;
        e.CellStyle.SelectionBackColor = _p.Selection;
        e.CellStyle.SelectionForeColor = _p.Text;
        if (e.ColumnIndex == 0)
        {
            e.CellStyle.ForeColor = _p.TextMuted;
            e.CellStyle.BackColor = _p.Panel;
            return;
        }

        if (e.ColumnIndex == 1)
        {
            e.CellStyle.ForeColor = _p.SyntaxLabel;
            e.CellStyle.BackColor = _p.Panel;
            return;
        }

        int word = e.RowIndex * WordsPerRow + e.ColumnIndex - 2;
        uint address = (uint)word * 4;
        float k = _flash.Intensity(word);
        Color fore = _previous[word] == 0 ? _p.TextMuted : _p.Text;
        Color back = _p.Panel;
        if (_state.Cache.TryPeek(address, out int cached, out bool dirty))
        {
            back = GraphicsExtensions.Blend(_p.Panel, _p.Accent, 0.08f);
            if (dirty && cached != _previous[word]) fore = _p.Secondary;
        }

        if (k > 0)
        {
            back = GraphicsExtensions.Blend(back, _p.Warning, 0.35f * k);
            fore = GraphicsExtensions.Blend(fore, _p.Warning, k);
        }

        e.CellStyle.ForeColor = fore;
        e.CellStyle.BackColor = back;
    }

    private string? TooltipFor(int rowIndex, int columnIndex)
    {
        if (_state is null || rowIndex < 0 || columnIndex < 2) return null;
        int word = rowIndex * WordsPerRow + columnIndex - 2;
        uint address = (uint)word * 4;
        string label = _program?.DataLabelAt((int)address) is { } l ? $"  ({l})" : string.Empty;
        string text = $"Mem[0x{address.ToString("X4", CultureInfo.InvariantCulture)}]{label}\n{NumberFormatter.Describe(_previous[word])}";
        if (_state.Cache.TryPeek(address, out int cached, out bool dirty))
        {
            var (tag, index, _) = _state.Cache.Split(address);
            text += $"\n\nCached in set {index} (tag 0x{tag:X})" + (dirty ? ", line is DIRTY" : string.Empty);
            if (cached != _previous[word]) text += $"\nCache holds the newer value {cached}; memory is stale until the line is written back.";
        }

        return text;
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
