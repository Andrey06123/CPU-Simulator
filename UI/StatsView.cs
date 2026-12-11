using System.Drawing.Drawing2D;
using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>Live statistics: headline tiles, a stall breakdown bar chart, branches, forwarding and cache numbers.</summary>
public sealed class StatsView : Control, IThemeable
{
    private Palette _p = ThemeManager.Current;
    private CpuState? _state;
    private CpuOptions _options = new();

    public StatsView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
    }

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        Invalidate();
    }

    public void ShowState(CpuState state, CpuOptions options)
    {
        _state = state;
        _options = options;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_p.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        if (_state is null) return;
        var s = _state.Stats;
        var c = _state.Cache;
        float pad = 12, y = 10, w = Width - 2 * pad;

        // Tiles.
        (string Label, string Value, Color Color)[] tiles =
        {
            ("CYCLES", s.Cycles.ToString(), _p.Accent),
            ("RETIRED", s.InstructionsRetired.ToString(), _p.Success),
            ("CPI", s.InstructionsRetired == 0 ? "—" : s.Cpi.ToString("F2"), _p.Secondary),
            ("STALL CYCLES", s.TotalStallCycles.ToString(), _p.Hazard),
        };
        float tw = (w - 8) / 2f;
        for (int i = 0; i < tiles.Length; i++)
        {
            var r = new RectangleF(pad + (i % 2) * (tw + 8), y + (i / 2) * 58, tw, 50);
            using (var b = new SolidBrush(_p.PanelAlt)) g.FillRounded(b, r, 8);
            using (var accent = new SolidBrush(tiles[i].Color)) g.FillRectangle(accent, r.X, r.Y + 10, 3, r.Height - 20);
            g.DrawLeft(tiles[i].Label, AppFonts.Header, _p.TextMuted, new RectangleF(r.X + 12, r.Y + 4, r.Width - 14, 16));
            using var big = new Font(AppFonts.Code.FontFamily, 14f, FontStyle.Bold);
            g.DrawLeft(tiles[i].Value, big, _p.Text, new RectangleF(r.X + 12, r.Y + 20, r.Width - 14, 26));
        }

        y += 2 * 58 + 8;

        // Stall breakdown.
        y = Section(g, "STALLS BY TYPE (cycles)", y);
        (string Label, long Value, Color Color)[] stalls =
        {
            ("RAW (no forwarding)", s.DataStallCycles, _p.Hazard),
            ("Load-use", s.LoadUseStallCycles, _p.Warning),
            ("Control (branch/jump)", s.ControlStallCycles, _p.Secondary),
            ("Structural (mem port)", s.StructuralStallCycles, _p.StageIf),
        };
        long max = Math.Max(1, stalls.Max(x => x.Value));
        foreach (var st in stalls)
        {
            g.DrawLeft(st.Label, AppFonts.UiSmall, _p.Text, new RectangleF(pad, y, 140, 18));
            var track = new RectangleF(pad + 146, y + 4, w - 146 - 44, 10);
            using (var b = new SolidBrush(_p.PanelAlt)) g.FillRounded(b, track, 5);
            if (st.Value > 0)
            {
                var bar = new RectangleF(track.X, track.Y, Math.Max(6, track.Width * st.Value / max), track.Height);
                using var b2 = new SolidBrush(st.Color);
                g.FillRounded(b2, bar, 5);
            }

            using var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
            using var tb = new SolidBrush(_p.Text);
            g.DrawString(st.Value.ToString(), AppFonts.CodeSmall, tb, new RectangleF(w - 30, y, 42, 18), sf);
            y += 22;
        }

        y += 6;
        y = Section(g, "CONTROL FLOW", y);
        y = Row(g, "Branches (taken / total)", $"{s.BranchesTaken} / {s.Branches}", y);
        y = Row(g, "Mispredictions", s.Mispredictions.ToString(), y);
        y = Row(g, "Jumps", s.Jumps.ToString(), y);
        y = Row(g, "Flushed instructions", s.FlushedInstructions.ToString(), y);

        y += 6;
        y = Section(g, "FORWARDING", y);
        y = Row(g, "EX/MEM → EX", s.ForwardsFromExMem.ToString(), y);
        y = Row(g, "MEM/WB → EX", s.ForwardsFromMemWb.ToString(), y);

        y += 6;
        y = Section(g, "MEMORY", y);
        y = Row(g, "Loads / stores", $"{s.Loads} / {s.Stores}", y);
        y = Row(g, "Cache hit rate", c.Accesses == 0 ? "—" : $"{c.HitRate:P1}  ({c.Hits}/{c.Accesses})", y);
        y = Row(g, "AMAT", $"{c.Amat:F2} cycles", y);
        y = Row(g, "Block fetches / write-backs", $"{c.BlockFetches} / {c.WriteBacks}", y);
        _ = Row(g, "Mode", _options.Describe(), y);
    }

    private float Section(Graphics g, string title, float y)
    {
        g.DrawLeft(title, AppFonts.Header, _p.TextMuted, new RectangleF(12, y, Width - 24, 18));
        using var pen = new Pen(_p.Border);
        g.DrawLine(pen, 12, y + 19, Width - 12, y + 19);
        return y + 24;
    }

    private float Row(Graphics g, string label, string value, float y)
    {
        g.DrawLeft(label, AppFonts.UiSmall, _p.Text, new RectangleF(12, y, Width * 0.55f, 18));
        using var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        using var b = new SolidBrush(_p.Accent);
        g.DrawString(value, AppFonts.CodeSmall, b, new RectangleF(Width * 0.4f, y, Width * 0.6f - 12, 18), sf);
        return y + 20;
    }
}
