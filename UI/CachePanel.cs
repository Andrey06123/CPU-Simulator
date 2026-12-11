using System.Drawing.Drawing2D;
using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>
/// Cache tab: configuration (size, block size, associativity, replacement and write policies),
/// the last access with its address split into TAG | INDEX | OFFSET, live statistics and a
/// table of every set/way with valid and dirty bits, tag, data and replacement order.
/// </summary>
public sealed class CachePanel : UserControl, IThemeable
{
    private static readonly int[] Sizes = { 64, 128, 256, 512, 1024, 2048 };
    private static readonly int[] Blocks = { 4, 8, 16, 32, 64 };
    private static readonly (string Name, int Ways)[] Associativities = { ("Direct-mapped", 1), ("2-way", 2), ("4-way", 4), ("8-way", 8), ("Fully associative", 0) };

    private readonly ComboBox _size = Combo(Sizes.Select(s => $"{s} B"));
    private readonly ComboBox _block = Combo(Blocks.Select(b => $"{b} B"));
    private readonly ComboBox _assoc = Combo(Associativities.Select(a => a.Name));
    private readonly ComboBox _replacement = Combo(new[] { "LRU", "FIFO", "Random" });
    private readonly ComboBox _write = Combo(new[] { "Write-back", "Write-through" });
    private readonly ComboBox _allocate = Combo(new[] { "Write-allocate", "No-write-allocate" });
    private readonly NumericUpDown _penalty = new() { Minimum = 0, Maximum = 500, Value = 20, Width = 70 };
    private readonly ModernButton _apply = new() { Text = "Apply & Reset", Accent = true, Width = 120, Height = 30 };
    private readonly AddressSplitView _split = new() { Dock = DockStyle.Top, Height = 168 };
    private readonly DataGridView _grid = new();
    private readonly FlashTracker<int> _flash = new() { Duration = TimeSpan.FromMilliseconds(1600) };
    private readonly ThemedToolTip _toolTip = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 40 };
    private Palette _p = ThemeManager.Current;
    private CpuState? _state;
    private CacheConfig? _shownConfig;
    private CacheAccessResult? _lastAccess;

    public CachePanel()
    {
        var config = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 4,
            Padding = new Padding(8, 6, 8, 4),
        };
        config.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        config.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        config.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        config.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        AddPair(config, "Size", _size, "Block", _block);
        AddPair(config, "Assoc.", _assoc, "Replace", _replacement);
        AddPair(config, "Write hit", _write, "Write miss", _allocate);
        var penaltyRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Left };
        _penalty.Margin = new Padding(0, 3, 4, 0);
        penaltyRow.Controls.Add(_penalty);
        penaltyRow.Controls.Add(new Label { Text = "cycles", AutoSize = true, Tag = "muted", Font = AppFonts.UiSmall, Margin = new Padding(0, 7, 0, 0) });
        config.Controls.Add(Caption("Miss pen."));
        config.Controls.Add(penaltyRow);
        config.Controls.Add(_apply);
        config.SetColumnSpan(_apply, 2);
        _apply.Anchor = AnchorStyles.Right;
        _apply.Margin = new Padding(0, 4, 10, 4);
        _apply.Click += (_, _) => ApplyClicked();

        _grid.Dock = DockStyle.Fill;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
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
        AddColumn("SET", 40);
        AddColumn("WAY", 40);
        AddColumn("V", 26);
        AddColumn("D", 26);
        AddColumn("TAG", 70);
        AddColumn("DATA", 0);
        AddColumn("AGE", 52);
        _grid.CellFormatting += OnCellFormatting;

        _timer.Tick += (_, _) =>
        {
            if (!_flash.IsActive) _timer.Stop();
            _grid.Invalidate();
        };

        Controls.Add(_grid);
        Controls.Add(_split);
        Controls.Add(config);
        SetConfig(new CacheConfig());
    }

    /// <summary>Raised when the user applies a new (valid) configuration.</summary>
    public event EventHandler<CacheConfig>? ConfigApplied;

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        BackColor = palette.Panel;
        _grid.Invalidate();
    }

    /// <summary>Loads <paramref name="config"/> into the selectors.</summary>
    public void SetConfig(CacheConfig config)
    {
        _size.SelectedIndex = Math.Max(0, Array.IndexOf(Sizes, config.SizeBytes));
        _block.SelectedIndex = Math.Max(0, Array.IndexOf(Blocks, config.BlockSizeBytes));
        int assocIndex = Array.FindIndex(Associativities, a => a.Ways == config.Associativity);
        _assoc.SelectedIndex = Math.Max(0, assocIndex);
        _replacement.SelectedIndex = (int)config.Replacement;
        _write.SelectedIndex = (int)config.WritePolicy;
        _allocate.SelectedIndex = (int)config.WriteMissPolicy;
        _penalty.Value = Math.Clamp(config.MissPenaltyCycles, 0, 500);
    }

    /// <summary>Displays the cache inside <paramref name="state"/>.</summary>
    public void ShowState(CpuState state, CycleRecord? record, bool flashChanges)
    {
        _state = state;
        var cache = state.Cache;
        if (!ReferenceEquals(_shownConfig, cache.Config)) RebuildRows(cache.Config);
        if (!flashChanges) _flash.Clear();

        var access = record?.CacheAccesses.LastOrDefault();
        if (flashChanges && access != null && access.Way >= 0)
            _flash.Mark(access.Index * cache.Config.Ways + access.Way);
        _lastAccess = access ?? state.LastCacheAccess;

        for (int s = 0; s < cache.Config.SetCount; s++)
        {
            var set = cache.GetSet(s);
            for (int w = 0; w < set.Count; w++)
            {
                var line = set[w];
                var row = _grid.Rows[s * cache.Config.Ways + w];
                row.Cells[2].Value = line.Valid ? "1" : "0";
                row.Cells[3].Value = line.Dirty ? "1" : "0";
                row.Cells[4].Value = line.Valid ? $"0x{line.Tag:X}" : "—";
                row.Cells[5].Value = line.Valid ? DataText(line) : string.Empty;
                row.Cells[6].Value = AgeText(cache, s, w);
                row.Cells[5].ToolTipText = line.Valid
                    ? $"Block 0x{cache.BlockAddress(line.Tag, s):X4}–0x{cache.BlockAddress(line.Tag, s) + cache.Config.BlockSizeBytes - 1:X4}\n" + DataText(line)
                    : "Invalid line (never filled)";
            }
        }

        _split.ShowAccess(_lastAccess, cache);
        if (_flash.IsActive) _timer.Start();
        _grid.Invalidate();
    }

    private void RebuildRows(CacheConfig config)
    {
        _shownConfig = config;
        _grid.Rows.Clear();
        int rows = config.SetCount * config.Ways;
        for (int i = 0; i < rows; i++)
            _grid.Rows.Add((i / config.Ways).ToString(), (i % config.Ways).ToString(), "0", "0", "—", string.Empty, string.Empty);
        _grid.Columns[1].Visible = config.Ways > 1;
        _grid.Columns[0].Visible = config.SetCount > 1;
    }

    private static string DataText(CacheLine line)
    {
        var words = new string[line.Data.Length / 4];
        for (int i = 0; i < words.Length; i++) words[i] = $"{(uint)line.ReadWord(i * 4):X8}";
        return string.Join(" ", words);
    }

    private static string AgeText(Cache cache, int set, int way)
    {
        if (cache.Config.Ways == 1 || cache.Config.Replacement == ReplacementPolicy.Random) return cache.GetSet(set)[way].Valid ? "—" : string.Empty;
        int rank = cache.ReplacementRank(set, way);
        if (rank < 0) return string.Empty;
        int valid = cache.GetSet(set).Count(l => l.Valid);
        bool fifo = cache.Config.Replacement == ReplacementPolicy.FIFO;
        if (rank == 0) return fifo ? "newest" : "MRU";
        if (rank == valid - 1) return fifo ? "oldest" : "LRU";
        return rank.ToString();
    }

    private void OnCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (_state is null || e.CellStyle is null || e.RowIndex < 0) return;
        var config = _state.Cache.Config;
        int set = e.RowIndex / config.Ways;
        Color back = set % 2 == 0 ? _p.Panel : GraphicsExtensions.Blend(_p.Panel, _p.PanelAlt, 0.7f);
        float k = _flash.Intensity(e.RowIndex);
        if (k > 0 && _lastAccess != null) back = GraphicsExtensions.Blend(back, _lastAccess.Hit ? _p.Success : _p.Hazard, 0.35f * k);
        e.CellStyle.BackColor = back;
        e.CellStyle.SelectionBackColor = _p.Selection;
        e.CellStyle.SelectionForeColor = _p.Text;
        string? value = e.Value as string;
        e.CellStyle.ForeColor = e.ColumnIndex switch
        {
            0 or 1 => _p.TextMuted,
            2 => value == "1" ? _p.Success : _p.TextMuted,
            3 => value == "1" ? _p.Warning : _p.TextMuted,
            4 => _p.Secondary,
            6 => value == "LRU" || value == "oldest" ? _p.Hazard : _p.TextMuted,
            _ => _p.Text,
        };
    }

    private void ApplyClicked()
    {
        var config = new CacheConfig
        {
            SizeBytes = Sizes[_size.SelectedIndex],
            BlockSizeBytes = Blocks[_block.SelectedIndex],
            Associativity = Associativities[_assoc.SelectedIndex].Ways,
            Replacement = (ReplacementPolicy)_replacement.SelectedIndex,
            WritePolicy = (WritePolicy)_write.SelectedIndex,
            WriteMissPolicy = (WriteMissPolicy)_allocate.SelectedIndex,
            MissPenaltyCycles = (int)_penalty.Value,
        };
        string? error = config.Validate();
        if (error != null)
        {
            MessageBox.Show(this, error, "Invalid cache configuration", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        ConfigApplied?.Invoke(this, config);
    }

    private void AddColumn(string header, int width)
    {
        var col = new DataGridViewTextBoxColumn { HeaderText = header, SortMode = DataGridViewColumnSortMode.NotSortable };
        if (width > 0) col.Width = this.Px(width);
        else
        {
            col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            col.MinimumWidth = this.Px(120);
        }

        _grid.Columns.Add(col);
    }

    private static void AddPair(TableLayoutPanel t, string l1, Control c1, string l2, Control c2)
    {
        t.Controls.Add(Caption(l1));
        t.Controls.Add(c1);
        t.Controls.Add(Caption(l2));
        t.Controls.Add(c2);
    }

    private static Label Caption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Tag = "muted",
        Font = AppFonts.UiSmall,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 6, 4, 0),
    };

    private static ComboBox Combo(IEnumerable<string> items)
    {
        var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Font = AppFonts.UiSmall, Margin = new Padding(0, 2, 10, 2) };
        cb.Items.AddRange(items.Cast<object>().ToArray());
        cb.SelectedIndex = 0;
        return cb;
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

/// <summary>
/// Draws the last cache access: the 32 address bits color-coded as TAG | INDEX | OFFSET, the
/// field values, HIT/MISS, and live hit-rate / AMAT tiles.
/// </summary>
public sealed class AddressSplitView : Control, IThemeable
{
    private Palette _p = ThemeManager.Current;
    private CacheAccessResult? _access;
    private Cache? _cache;

    public AddressSplitView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
    }

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        Invalidate();
    }

    public void ShowAccess(CacheAccessResult? access, Cache cache)
    {
        _access = access;
        _cache = cache;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_p.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using (var line = new Pen(_p.Border)) g.DrawLine(line, 0, Height - 1, Width, Height - 1);
        if (_cache is null) return;
        var cfg = _cache.Config;
        float pad = 10;

        // Header line.
        string title = _access is null
            ? $"No access yet · {cfg.Describe()}"
            : $"Cycle {_access.Cycle} · {(_access.IsWrite ? "SW" : "LW")} 0x{_access.Address:X8}";
        g.DrawLeft(title, AppFonts.UiBold, _access is null ? _p.TextMuted : _p.Text, new RectangleF(pad, 4, Width - 110, 20));
        if (_access != null)
        {
            Color c = _access.Hit ? _p.Success : _p.Hazard;
            var badge = new RectangleF(Width - 70, 5, 60, 18);
            using (var b = new SolidBrush(c.WithAlpha(45))) g.FillRounded(b, badge, 9);
            using (var pen = new Pen(c)) g.DrawRounded(pen, badge, 9);
            g.DrawCentered(_access.Hit ? "HIT" : "MISS", AppFonts.Header, c, badge);
        }

        // Bits.
        int tagBits = cfg.TagBits, indexBits = cfg.IndexBits, offsetBits = cfg.OffsetBits;
        uint address = _access?.Address ?? 0;
        float gapUnit = 3f;
        float available = Width - 2 * pad - 2 * gapUnit * 2;
        float cell = Math.Clamp(available / 32f, 6f, 16f);
        float x = pad, y = 30, h = 20;
        var spans = new List<(string Name, Color Color, float X0, float X1, string Value)>();
        void Field(string name, int bits, int lowBit, Color color, string value)
        {
            if (bits <= 0) return;
            float x0 = x;
            for (int i = bits - 1; i >= 0; i--)
            {
                int bit = lowBit + i;
                bool one = ((address >> bit) & 1) == 1;
                var r = new RectangleF(x, y, cell - 1, h);
                using (var fill = new SolidBrush(color.WithAlpha(one ? 110 : 35))) g.FillRectangle(fill, r);
                g.DrawCentered(one ? "1" : "0", AppFonts.CodeTiny, _access is null ? _p.TextMuted : _p.Text, r);
                x += cell;
            }

            spans.Add((name, color, x0, x - 1, value));
            x += gapUnit * 2;
        }

        var (tag, index, offset) = _cache.Split(address);
        Field("TAG", tagBits, indexBits + offsetBits, _p.Secondary, $"0x{tag:X}");
        Field("INDEX", indexBits, offsetBits, _p.Accent, index.ToString());
        Field("OFFSET", offsetBits, 0, _p.Warning, offset.ToString());

        // Field braces with short names under each field, then a legend line with the values.
        float by = y + h + 4;
        foreach (var s in spans)
        {
            using var pen = new Pen(s.Color, 1.5f);
            g.DrawLine(pen, s.X0, by, s.X1, by);
            g.DrawLine(pen, s.X0, by - 3, s.X0, by);
            g.DrawLine(pen, s.X1, by - 3, s.X1, by);
            string shortName = s.Name switch { "INDEX" => "IDX", "OFFSET" => "OFF", _ => s.Name };
            g.DrawCentered(shortName, AppFonts.CodeTiny, s.Color, new RectangleF(s.X0 - 6, by + 1, s.X1 - s.X0 + 12, 14));
        }

        float lx = pad;
        float ly = by + 18;
        foreach (var s in spans)
        {
            int bits = s.Name == "TAG" ? tagBits : s.Name == "INDEX" ? indexBits : offsetBits;
            string label = $"{s.Name} {bits}b = {s.Value}";
            var size = g.MeasureString(label, AppFonts.CodeTiny);
            using (var dot = new SolidBrush(s.Color)) g.FillEllipse(dot, lx, ly + 4, 7, 7);
            using (var brush = new SolidBrush(s.Color)) g.DrawString(label, AppFonts.CodeTiny, brush, lx + 10, ly);
            lx += size.Width + 22;
        }

        string description = indexBits == 0
            ? "Fully associative: no index bits, the tag is compared in every way."
            : _access?.Description ?? string.Empty;
        g.DrawLeft(description, AppFonts.UiSmall, _p.TextMuted, new RectangleF(pad, ly + 16, Width - 2 * pad, 16));

        // Stat tiles.
        float ty = Height - 52, tw = (Width - 2 * pad - 3 * 6) / 4f;
        (string Label, string Value, Color Color)[] tiles =
        {
            ("HITS", _cache.Hits.ToString(), _p.Success),
            ("MISSES", _cache.Misses.ToString(), _p.Hazard),
            ("HIT RATE", _cache.Accesses == 0 ? "—" : $"{_cache.HitRate:P1}", _p.Accent),
            ("AMAT", $"{_cache.Amat:F2} cyc", _p.Secondary),
        };
        for (int i = 0; i < tiles.Length; i++)
        {
            var r = new RectangleF(pad + i * (tw + 6), ty, tw, 44);
            using (var b = new SolidBrush(_p.PanelAlt)) g.FillRounded(b, r, 6);
            using (var accent = new SolidBrush(tiles[i].Color)) g.FillRectangle(accent, r.X, r.Y + 8, 2.5f, r.Height - 16);
            g.DrawLeft(tiles[i].Label, AppFonts.Header, _p.TextMuted, new RectangleF(r.X + 9, r.Y + 3, r.Width - 10, 16));
            g.DrawLeft(tiles[i].Value, AppFonts.CodeBold, _p.Text, new RectangleF(r.X + 9, r.Y + 19, r.Width - 10, 20));
        }
    }
}
