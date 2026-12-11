using System.Drawing.Drawing2D;
using System.Text;
using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>
/// Final statistics report: totals, CPI, stalls by type, cache behaviour and a comparison of
/// the program under every forwarding / branch-policy combination (simulated headlessly).
/// </summary>
public sealed class StatsReportDialog : Form
{
    private readonly DataGridView _summary = new();
    private readonly DataGridView _compare = new();
    private readonly CpiChart _chart = new() { Dock = DockStyle.Fill };
    private readonly Label _verdict = new() { Dock = DockStyle.Top, Height = 46, Padding = new Padding(4, 6, 4, 0) };
    private readonly string _report;

    public StatsReportDialog(string programName, AssembledProgram program, CpuState state, CpuOptions options)
    {
        Text = "Statistics report";
        Size = new Size(1020, 680);
        MinimumSize = new Size(820, 560);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = AppFonts.Ui;

        // ---- run every configuration headlessly
        var results = new List<SimulationSummary>();
        foreach (bool forwarding in new[] { true, false })
            foreach (var policy in Enum.GetValues<BranchPolicy>())
                results.Add(Cpu.Simulate(program, options.With(forwarding: forwarding, policy: policy)));

        var s = state.Stats;
        var c = state.Cache;
        var header = new SectionHeader("Statistics report") { Detail = $"{programName} · {options.Describe()} · {c.Config.Describe()}" };

        // ---- summary grid
        SetupGrid(_summary);
        _summary.Columns.Add("Metric", "METRIC");
        _summary.Columns.Add("Value", "VALUE");
        _summary.Columns[0].FillWeight = 58;
        _summary.Columns[1].FillWeight = 42;
        var rows = new List<(string, string)>
        {
            ("Status", state.Error ?? state.HaltReason ?? (state.Halted ? "Finished" : $"Running (cycle {state.Cycle})")),
            ("Total cycles", s.Cycles.ToString()),
            ("Instructions retired", s.InstructionsRetired.ToString()),
            ("CPI", s.InstructionsRetired == 0 ? "—" : s.Cpi.ToString("F3")),
            ("IPC", s.Cycles == 0 ? "—" : ((double)s.InstructionsRetired / s.Cycles).ToString("F3")),
            ("Stall cycles — RAW (no forwarding)", s.DataStallCycles.ToString()),
            ("Stall cycles — load-use", s.LoadUseStallCycles.ToString()),
            ("Stall cycles — control", s.ControlStallCycles.ToString()),
            ("Stall cycles — structural", s.StructuralStallCycles.ToString()),
            ("Total stall cycles", s.TotalStallCycles.ToString()),
            ("Branches / taken", $"{s.Branches} / {s.BranchesTaken}"),
            ("Mispredictions", s.Mispredictions.ToString()),
            ("Flushed instructions", s.FlushedInstructions.ToString()),
            ("Forwards EX/MEM / MEM/WB", $"{s.ForwardsFromExMem} / {s.ForwardsFromMemWb}"),
            ("Loads / stores", $"{s.Loads} / {s.Stores}"),
            ("Cache hits / misses", $"{c.Hits} / {c.Misses}"),
            ("Cache hit rate", c.Accesses == 0 ? "—" : c.HitRate.ToString("P1")),
            ("AMAT", $"{c.Amat:F2} cycles"),
            ("Block fetches / write-backs", $"{c.BlockFetches} / {c.WriteBacks}"),
        };
        foreach (var (k, v) in rows) _summary.Rows.Add(k, v);

        // ---- comparison grid
        SetupGrid(_compare);
        foreach (var (name, weight) in new[] { ("FWD", 45), ("BRANCH POLICY", 130), ("CYCLES", 62), ("CPI", 50), ("RAW", 45), ("LOAD-USE", 70), ("CTRL", 48), ("MISP.", 50) })
            _compare.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = name, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable });
        foreach (var r in results)
        {
            int i = _compare.Rows.Add(r.Options.Forwarding ? "on" : "off", CpuOptions.PolicyName(r.Options.BranchPolicy),
                r.Completed ? r.Stats.Cycles.ToString() : "error", r.Stats.Cpi.ToString("F2"), r.Stats.DataStallCycles, r.Stats.LoadUseStallCycles,
                r.Stats.ControlStallCycles, r.Stats.Mispredictions);
            bool current = r.Options.Forwarding == options.Forwarding && r.Options.BranchPolicy == options.BranchPolicy;
            if (current) _compare.Rows[i].DefaultCellStyle.Font = new Font(AppFonts.CodeSmall, FontStyle.Bold);
            _compare.Rows[i].Tag = current;
        }

        _compare.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.CellStyle is null) return;
            var p = ThemeManager.Current;
            bool current = _compare.Rows[e.RowIndex].Tag is true;
            e.CellStyle.BackColor = current ? GraphicsExtensions.Blend(p.Panel, p.Accent, 0.15f) : p.Panel;
            e.CellStyle.ForeColor = e.ColumnIndex == 3 ? p.Accent : p.Text;
        };

        var withFwd = results.First(r => r.Options.Forwarding && r.Options.BranchPolicy == options.BranchPolicy);
        var without = results.First(r => !r.Options.Forwarding && r.Options.BranchPolicy == options.BranchPolicy);
        long saved = without.Stats.Cycles - withFwd.Stats.Cycles;
        double pct = without.Stats.Cycles == 0 ? 0 : 100.0 * saved / without.Stats.Cycles;
        var best = results.Where(r => r.Completed).OrderBy(r => r.Stats.Cycles).FirstOrDefault();
        _verdict.Text = $"With vs without forwarding ({CpuOptions.PolicyName(options.BranchPolicy)}): {withFwd.Stats.Cycles} vs {without.Stats.Cycles} cycles — " +
                        $"forwarding saves {saved} cycles ({pct:F1}%), CPI {withFwd.Stats.Cpi:F2} vs {without.Stats.Cpi:F2}." +
                        (best is null ? string.Empty : $"\nFastest configuration: forwarding {(best.Options.Forwarding ? "on" : "off")}, {CpuOptions.PolicyName(best.Options.BranchPolicy)} ({best.Stats.Cycles} cycles).");
        _verdict.Font = AppFonts.UiBold;
        _chart.SetData(results, options);

        // ---- layout
        var left = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        left.Controls.Add(_summary);
        left.Controls.Add(new SectionHeader("This run"));

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
        var compareHost = new Panel { Dock = DockStyle.Top, Height = 190 };
        compareHost.Controls.Add(_compare);
        var chartHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
        chartHost.Controls.Add(_chart);
        right.Controls.Add(chartHost);
        right.Controls.Add(_verdict);
        right.Controls.Add(compareHost);
        right.Controls.Add(new SectionHeader("Configuration comparison (same program, simulated headlessly)"));

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = 3 };
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(right);

        _report = BuildText(programName, rows, results, _verdict.Text);
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 54, Padding = new Padding(12, 10, 12, 10) };
        var close = new ModernButton { Text = "Close", Accent = true, Dock = DockStyle.Right, Width = 100, DialogResult = DialogResult.OK };
        var copy = new ModernButton { Text = "Copy as text", Dock = DockStyle.Right, Width = 120 };
        var spacer = new Panel { Dock = DockStyle.Right, Width = 8 };
        copy.Click += (_, _) => Clipboard.SetText(_report);
        bottom.Controls.Add(copy);
        bottom.Controls.Add(spacer);
        bottom.Controls.Add(close);

        Controls.Add(split);
        Controls.Add(bottom);
        Controls.Add(header);
        AcceptButton = close;
        CancelButton = close;

        ThemeManager.Apply(this);
        Shown += (_, _) =>
        {
            split.SplitterDistance = (int)(split.Width * 0.38);
            compareHost.Height = _compare.ColumnHeadersHeight + _compare.Rows.Cast<DataGridViewRow>().Sum(r => r.Height) + 4;
        };
    }

    private static void SetupGrid(DataGridView g)
    {
        g.Dock = DockStyle.Fill;
        g.ReadOnly = true;
        g.AllowUserToAddRows = false;
        g.AllowUserToDeleteRows = false;
        g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        g.MultiSelect = false;
        g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
    }

    private static string BuildText(string name, List<(string, string)> rows, List<SimulationSummary> results, string verdict)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"CPU//SIM statistics report — {name}");
        sb.AppendLine(new string('=', 60));
        foreach (var (k, v) in rows) sb.AppendLine($"{k,-40}{v}");
        sb.AppendLine();
        sb.AppendLine($"{"Forwarding",-12}{"Branch policy",-20}{"Cycles",8}{"CPI",8}{"RAW",6}{"LdUse",7}{"Ctrl",6}{"Misp",6}");
        foreach (var r in results)
        {
            sb.AppendLine($"{(r.Options.Forwarding ? "on" : "off"),-12}{CpuOptions.PolicyName(r.Options.BranchPolicy),-20}{r.Stats.Cycles,8}{r.Stats.Cpi,8:F2}" +
                          $"{r.Stats.DataStallCycles,6}{r.Stats.LoadUseStallCycles,7}{r.Stats.ControlStallCycles,6}{r.Stats.Mispredictions,6}");
        }

        sb.AppendLine();
        sb.AppendLine(verdict);
        return sb.ToString();
    }

    /// <summary>Bar chart of CPI for each configuration, grouped by branch policy.</summary>
    private sealed class CpiChart : Control
    {
        private List<SimulationSummary> _results = new();
        private CpuOptions _current = new();

        public CpiChart()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetData(List<SimulationSummary> results, CpuOptions current)
        {
            _results = results;
            _current = current;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = ThemeManager.Current;
            var g = e.Graphics;
            g.Clear(p.Panel);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            if (_results.Count == 0) return;

            g.DrawLeft("CPI by configuration (lower is better)", AppFonts.Header, p.TextMuted, new RectangleF(8, 4, Width - 16, 18));
            float left = 40, top = 30, bottom = Height - 40, right = Width - 12;
            double max = Math.Max(1.0, _results.Max(r => r.Stats.Cpi)) * 1.15;
            using (var axis = new Pen(p.Border))
            {
                for (double v = 0; v <= max; v += 0.5)
                {
                    float y = (float)(bottom - (bottom - top) * v / max);
                    g.DrawLine(axis, left, y, right, y);
                    g.DrawLeft(v.ToString("F1"), AppFonts.CodeTiny, p.TextMuted, new RectangleF(4, y - 8, 34, 16));
                }
            }

            var policies = Enum.GetValues<BranchPolicy>();
            float groupW = (right - left) / policies.Length;
            float barW = Math.Min(46, groupW / 3);
            for (int gi = 0; gi < policies.Length; gi++)
            {
                float gx = left + gi * groupW + groupW / 2;
                int bi = 0;
                foreach (bool fwd in new[] { true, false })
                {
                    var r = _results.First(x => x.Options.BranchPolicy == policies[gi] && x.Options.Forwarding == fwd);
                    float h = (float)((bottom - top) * r.Stats.Cpi / max);
                    var rect = new RectangleF(gx - barW - 3 + bi * (barW + 6), bottom - h, barW, h);
                    Color color = fwd ? p.Accent : p.Secondary;
                    bool current = fwd == _current.Forwarding && policies[gi] == _current.BranchPolicy;
                    using (var b = new SolidBrush(color.WithAlpha(current ? 255 : 150))) g.FillRounded(b, rect, 4);
                    if (current)
                    {
                        using var pen = new Pen(p.Text, 1.5f);
                        g.DrawRounded(pen, rect, 4);
                    }

                    g.DrawCentered(r.Stats.Cpi.ToString("F2"), AppFonts.CodeTiny, p.Text, new RectangleF(rect.X - 10, rect.Y - 16, rect.Width + 20, 14));
                    bi++;
                }

                g.DrawCentered(CpuOptions.PolicyName(policies[gi]), AppFonts.UiSmall, p.Text, new RectangleF(gx - groupW / 2, bottom + 4, groupW, 18));
            }

            // Legend.
            float lx = right - 230;
            using (var a = new SolidBrush(p.Accent)) g.FillRounded(a, new RectangleF(lx, Height - 16, 12, 10), 2);
            g.DrawLeft("forwarding on", AppFonts.UiSmall, p.TextMuted, new RectangleF(lx + 16, Height - 20, 100, 18));
            using (var b = new SolidBrush(p.Secondary)) g.FillRounded(b, new RectangleF(lx + 116, Height - 16, 12, 10), 2);
            g.DrawLeft("forwarding off", AppFonts.UiSmall, p.TextMuted, new RectangleF(lx + 132, Height - 20, 100, 18));
        }
    }
}
