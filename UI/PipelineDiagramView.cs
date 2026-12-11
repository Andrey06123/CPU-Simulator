using System.Drawing.Drawing2D;
using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>
/// Textbook-style pipeline diagram: one row per fetched (dynamic) instruction, one column per
/// clock cycle. Cells show the stage the instruction occupied; stalls are marked "S", flushed
/// instructions are red, and forwarding is drawn as violet arrows between cells.
/// </summary>
/// <remarks>
/// Only the visible rows and columns are painted, so long runs with thousands of cycles stay fast.
/// The view follows the newest cycle automatically until the user scrolls away from the end.
/// </remarks>
public sealed class PipelineDiagramView : Control, IThemeable
{
    private readonly HScrollBar _hScroll = new() { Dock = DockStyle.Bottom, SmallChange = 20 };
    private readonly VScrollBar _vScroll = new() { Dock = DockStyle.Right, SmallChange = 20 };
    private readonly ToolTip _toolTip = new() { InitialDelay = 350, AutoPopDelay = 20000, ReshowDelay = 100 };
    private readonly HashSet<long> _flushed = new();
    private Palette _p = ThemeManager.Current;
    private IReadOnlyList<CycleRecord> _history = Array.Empty<CycleRecord>();
    private IReadOnlyList<DynamicInstruction> _rows = Array.Empty<DynamicInstruction>();
    private int _processed;
    private CycleRecord? _lastProcessed;
    private bool _follow = true;
    private bool _updatingScroll;
    private (int Row, long Cycle) _hover = (-1, -1);
    private string? _lastTip;

    public PipelineDiagramView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        DoubleBuffered = true;
        Controls.Add(_hScroll);
        Controls.Add(_vScroll);
        _hScroll.Scroll += (_, _) => OnUserScroll();
        _vScroll.Scroll += (_, _) => OnUserScroll();
        _hScroll.ValueChanged += (_, _) => Invalidate();
        _vScroll.ValueChanged += (_, _) => Invalidate();
    }

    /// <summary>Raised when the user clicks the label of a row.</summary>
    public event EventHandler<Instruction>? InstructionClicked;

    private float S => DeviceDpi / 96f;
    private int LabelWidth => (int)(250 * S);
    private int HeaderHeight => (int)(26 * S);
    private int CellWidth => (int)(40 * S);
    private int CellHeight => (int)(22 * S);
    private int ViewWidth => Math.Max(0, Width - _vScroll.Width - LabelWidth);
    private int ViewHeight => Math.Max(0, Height - _hScroll.Height - HeaderHeight);

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        BackColor = palette.Panel;
        NativeMethods.SetScrollbarTheme(_hScroll, palette.IsDark);
        NativeMethods.SetScrollbarTheme(_vScroll, palette.IsDark);
        Invalidate();
    }

    /// <summary>Points the view at the CPU's history and repaints.</summary>
    public void UpdateData(IReadOnlyList<CycleRecord> history, IReadOnlyList<DynamicInstruction> rows)
    {
        // Rebuild the flushed-row cache when the history was rewound or replaced (reset / step back).
        if (!ReferenceEquals(history, _history) || history.Count < _processed ||
            (_processed > 0 && !ReferenceEquals(history[_processed - 1], _lastProcessed)))
        {
            _flushed.Clear();
            _processed = 0;
        }

        _history = history;
        _rows = rows;
        for (; _processed < history.Count; _processed++)
            foreach (var slot in history[_processed].Stages)
                if (slot.Flushed && slot.SeqId >= 0) _flushed.Add(slot.SeqId);
        _lastProcessed = _processed > 0 ? history[_processed - 1] : null;
        if (history.Count == 0) _follow = true;

        UpdateScrollBars();
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.SetScrollbarTheme(_hScroll, _p.IsDark);
        NativeMethods.SetScrollbarTheme(_vScroll, _p.IsDark);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateScrollBars();
    }

    private void UpdateScrollBars()
    {
        _updatingScroll = true;
        try
        {
            int contentW = _history.Count * CellWidth + CellWidth;
            int contentH = _rows.Count * CellHeight + CellHeight / 2;
            Configure(_hScroll, contentW, ViewWidth);
            Configure(_vScroll, contentH, ViewHeight);
            if (_follow)
            {
                _hScroll.Value = MaxValue(_hScroll);
                _vScroll.Value = FollowRowOffset();
            }
        }
        finally
        {
            _updatingScroll = false;
        }
    }

    private int FollowRowOffset()
    {
        // Keep the oldest instruction still in the pipeline near the top, so the active "staircase" is visible.
        if (_history.Count == 0) return 0;
        var last = _history[^1];
        long oldest = last.Stages.Where(s => s.SeqId >= 0).Select(s => s.SeqId).DefaultIfEmpty(_rows.Count - 1).Min();
        int y = (int)Math.Max(0, oldest - 2) * CellHeight;
        return Math.Clamp(y, 0, MaxValue(_vScroll));
    }

    private static void Configure(ScrollBar bar, int content, int view)
    {
        bar.Minimum = 0;
        bar.LargeChange = Math.Max(1, view);
        bar.Maximum = Math.Max(0, content - 1);
        bar.Enabled = content > view;
        if (bar.Value > MaxValue(bar)) bar.Value = MaxValue(bar);
    }

    private static int MaxValue(ScrollBar bar) => Math.Max(0, bar.Maximum - bar.LargeChange + 1);

    private void OnUserScroll()
    {
        if (_updatingScroll) return;
        _follow = _hScroll.Value >= MaxValue(_hScroll) - CellWidth;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        var bar = (ModifierKeys & Keys.Shift) != 0 ? (ScrollBar)_hScroll : _vScroll;
        int delta = -Math.Sign(e.Delta) * CellHeight * 3;
        bar.Value = Math.Clamp(bar.Value + delta, 0, MaxValue(bar));
        OnUserScroll();
    }

    // ------------------------------------------------------------------ Painting

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_p.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        int lw = LabelWidth, hh = HeaderHeight, cw = CellWidth, ch = CellHeight;
        int sx = _hScroll.Value, sy = _vScroll.Value;
        var gridArea = new Rectangle(lw, hh, ViewWidth, ViewHeight);

        if (_rows.Count == 0)
        {
            g.DrawCentered("Step the CPU (F10) to build the pipeline diagram", AppFonts.Ui, _p.TextMuted, new RectangleF(0, 0, Width - _vScroll.Width, Height - _hScroll.Height));
            return;
        }

        int firstCol = Math.Max(0, sx / cw);
        int lastCol = Math.Min(_history.Count - 1, (sx + gridArea.Width) / cw + 1);
        int firstRow = Math.Max(0, sy / ch);
        int lastRow = Math.Min(_rows.Count - 1, (sy + gridArea.Height) / ch + 1);

        // ---- grid area (clipped)
        g.SetClip(gridArea);

        // Alternating row bands + hover band.
        using (var band = new SolidBrush(_p.PanelAlt.WithAlpha(_p.IsDark ? 90 : 140)))
        using (var hoverBrush = new SolidBrush(_p.Accent.WithAlpha(22)))
        {
            for (int r = firstRow; r <= lastRow; r++)
            {
                int y = hh + r * ch - sy;
                if (r % 2 == 1) g.FillRectangle(band, lw, y, gridArea.Width, ch);
                if (r == _hover.Row) g.FillRectangle(hoverBrush, lw, y, gridArea.Width, ch);
            }
        }

        // Current cycle column.
        if (_history.Count > 0)
        {
            int x = lw + (_history.Count - 1) * cw - sx;
            using var cur = new SolidBrush(_p.Accent.WithAlpha(24));
            g.FillRectangle(cur, x, hh, cw, gridArea.Height);
        }

        // Cells.
        for (int c = firstCol; c <= lastCol; c++)
        {
            var rec = _history[c];
            int x = lw + c * cw - sx;
            foreach (var slot in rec.Stages)
            {
                if (slot.SeqId < firstRow || slot.SeqId > lastRow) continue;
                int y = hh + (int)slot.SeqId * ch - sy;
                DrawCell(g, new RectangleF(x + 2, y + 2, cw - 4, ch - 4), slot);
            }
        }

        // Forwarding arrows.
        using (var arrowPen = new Pen(_p.Secondary, 1.6f * S))
        using (var arrowBrush = new SolidBrush(_p.Secondary))
        {
            for (int c = Math.Max(1, firstCol); c <= Math.Min(_history.Count - 1, lastCol + 1); c++)
            {
                foreach (var f in _history[c].Forwards)
                {
                    if (f.ProducerSeq < firstRow - 3 && f.ConsumerSeq < firstRow) continue;
                    if (f.ProducerSeq > lastRow && f.ConsumerSeq > lastRow) continue;
                    float x0 = lw + (c - 1) * cw - sx + cw / 2f;
                    float y0 = hh + f.ProducerSeq * ch - sy + ch - 3;
                    float x1 = lw + c * cw - sx + cw * 0.3f;
                    float y1 = hh + f.ConsumerSeq * ch - sy + 3;
                    var p0 = new PointF(x0, y0);
                    var p3 = new PointF(x1, y1);
                    var p1 = new PointF(x0, y0 + (y1 - y0) * 0.5f);
                    var p2 = new PointF(x1 - cw * 0.2f, y1 - (y1 - y0) * 0.25f);
                    g.DrawBezier(arrowPen, p0, p1, p2, p3);
                    g.DrawArrowHead(arrowBrush, p2, p3, 6 * S);
                }
            }
        }

        g.ResetClip();

        // ---- header row (fixed vertically)
        using (var headerBrush = new SolidBrush(_p.PanelAlt)) g.FillRectangle(headerBrush, 0, 0, Width - _vScroll.Width, hh);
        g.SetClip(new Rectangle(lw, 0, gridArea.Width, hh));
        for (int c = firstCol; c <= lastCol; c++)
        {
            int x = lw + c * cw - sx;
            bool current = c == _history.Count - 1;
            bool hovered = c + 1 == _hover.Cycle;
            Color color = current ? _p.Accent : hovered ? _p.Text : _p.TextMuted;
            g.DrawCentered((c + 1).ToString(), current ? AppFonts.CodeBold : AppFonts.CodeSmall, color, new RectangleF(x, 0, cw, hh));
        }

        g.ResetClip();

        // ---- label column (fixed horizontally)
        using (var labelBrush = new SolidBrush(_p.Panel)) g.FillRectangle(labelBrush, 0, hh, lw, gridArea.Height);
        g.SetClip(new Rectangle(0, hh, lw, gridArea.Height));
        for (int r = firstRow; r <= lastRow; r++)
        {
            var row = _rows[r];
            int y = hh + r * ch - sy;
            bool flushed = _flushed.Contains(row.SeqId);
            if (r == _hover.Row)
            {
                using var hb = new SolidBrush(_p.Accent.WithAlpha(22));
                g.FillRectangle(hb, 0, y, lw, ch);
            }

            g.DrawLeft($"#{row.SeqId}", AppFonts.CodeTiny, _p.TextMuted, new RectangleF(6, y, 40 * S, ch));
            g.DrawLeft(row.Instruction.Label, AppFonts.CodeSmall, flushed ? _p.Hazard : _p.Accent, new RectangleF(44 * S, y, 36 * S, ch));
            using var textFont = flushed ? new Font(AppFonts.CodeSmall, FontStyle.Strikeout) : null;
            g.DrawLeft(row.Instruction.Text, textFont ?? AppFonts.CodeSmall, flushed ? _p.TextMuted : _p.Text, new RectangleF(82 * S, y, lw - 86 * S, ch));
        }

        g.ResetClip();

        using (var border = new Pen(_p.Border))
        {
            g.DrawLine(border, lw - 1, 0, lw - 1, hh + gridArea.Height);
            g.DrawLine(border, 0, hh - 1, Width - _vScroll.Width, hh - 1);
        }

        g.DrawLeft("INSTRUCTION", AppFonts.Header, _p.TextMuted, new RectangleF(8, 0, lw - 60, hh));
        g.DrawLeft("CYCLE в†’", AppFonts.Header, _p.TextMuted, new RectangleF(lw - 64 * S, 0, 62 * S, hh));

        // Corner between scrollbars.
        using var corner = new SolidBrush(_p.Panel);
        g.FillRectangle(corner, Width - _vScroll.Width, Height - _hScroll.Height, _vScroll.Width, _hScroll.Height);
    }

    private void DrawCell(Graphics g, RectangleF r, StageSlot slot)
    {
        Color stageColor = _p.StageColor(slot.Stage);
        Color fill, text;
        string label;
        if (slot.Flushed)
        {
            fill = _p.Hazard.WithAlpha(_p.IsDark ? 70 : 60);
            text = _p.Hazard;
            label = "вњ•";
        }
        else if (slot.Stalled)
        {
            fill = _p.Warning.WithAlpha(_p.IsDark ? 55 : 70);
            text = _p.Warning;
            label = "S";
        }
        else
        {
            fill = stageColor.WithAlpha(_p.IsDark ? 50 : 45);
            text = _p.IsDark ? GraphicsExtensions.Blend(stageColor, Color.White, 0.25f) : GraphicsExtensions.Blend(stageColor, Color.Black, 0.2f);
            label = slot.Stage.ToString();
        }

        using (var b = new SolidBrush(fill)) g.FillRounded(b, r, 4 * S);
        using (var pen = new Pen(slot.Flushed ? _p.Hazard : slot.Stalled ? _p.Warning : stageColor.WithAlpha(150))) g.DrawRounded(pen, r, 4 * S);
        g.DrawCentered(label, slot.Flushed || slot.Stalled ? AppFonts.CodeBold : AppFonts.CodeTiny, text, r);
    }

    // ------------------------------------------------------------------ Interaction

    private (int Row, long Cycle) HitTest(Point pt)
    {
        int row = -1;
        long cycle = -1;
        if (pt.Y >= HeaderHeight && pt.Y < HeaderHeight + ViewHeight)
        {
            int r = (pt.Y - HeaderHeight + _vScroll.Value) / CellHeight;
            if (r >= 0 && r < _rows.Count) row = r;
        }

        if (pt.X >= LabelWidth && pt.X < LabelWidth + ViewWidth)
        {
            int c = (pt.X - LabelWidth + _hScroll.Value) / CellWidth;
            if (c >= 0 && c < _history.Count) cycle = c + 1;
        }

        return (row, cycle);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitTest(e.Location);
        if (hit != _hover)
        {
            _hover = hit;
            Invalidate();
        }

        string? tip = TooltipFor(hit, e.X < LabelWidth);
        if (tip == _lastTip) return;
        _lastTip = tip;
        if (tip is null) _toolTip.Hide(this);
        else _toolTip.Show(tip, this, e.X + 16, e.Y + 18, 20000);
    }

    private string? TooltipFor((int Row, long Cycle) hit, bool overLabel)
    {
        if (hit.Row < 0) return null;
        var row = _rows[hit.Row];
        if (overLabel) return row.Instruction.Explain() + $"\nFetched in cycle {row.FetchCycle}" + (_flushed.Contains(row.SeqId) ? " вЂ” later flushed (wrong path)" : string.Empty);
        if (hit.Cycle < 1) return null;
        var rec = _history[(int)hit.Cycle - 1];
        var slot = rec.Stages.FirstOrDefault(s => s.SeqId == row.SeqId);
        if (slot is null) return null;
        string head = $"Cycle {hit.Cycle} В· #{row.SeqId} {row.Instruction.Label} {row.Instruction.Text} В· {slot.Stage}" +
                      (slot.Stalled ? " (stalled)" : slot.Flushed ? " (flushed)" : string.Empty);
        var fwd = rec.Forwards.Where(f => f.ConsumerSeq == row.SeqId)
            .Select(f => $"R{f.Register} forwarded {ForwardingUnit.Name(f.Source)} в†’ EX (value {f.Value})").ToList();
        return head + "\n" + slot.Note + (fwd.Count > 0 ? "\n" + string.Join("\n", fwd) : string.Empty);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = (-1, -1);
        _lastTip = null;
        _toolTip.Hide(this);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var hit = HitTest(e.Location);
        if (hit.Row >= 0) InstructionClicked?.Invoke(this, _rows[hit.Row].Instruction);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }
}
