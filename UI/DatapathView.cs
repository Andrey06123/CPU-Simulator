using System.ComponentModel;
using System.Drawing.Drawing2D;
using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>
/// GDI+ drawing of the pipelined datapath: the five stages, the four pipeline registers, PC,
/// instruction memory, register file, ALU with operand muxes, data memory / L1 cache and the
/// write-back mux. Data "packets" travel along the active wires after each cycle, forwarding
/// paths light up in violet and bubbles are shown as hatched gray blocks.
/// </summary>
/// <remarks>
/// Everything is drawn in a fixed 1000 × 470 logical coordinate space and scaled uniformly to
/// the control, so the layout stays proportional at any size.
/// </remarks>
public sealed class DatapathView : Control, IThemeable
{
    private const float LogicalWidth = 1000f;
    private const float LogicalHeight = 470f;

    private static readonly float[] StageLeft = { 10, 222, 452, 702, 892 };
    private static readonly float[] StageRight = { 210, 440, 690, 880, 990 };
    private static readonly float[] LatchX = { 212, 442, 692, 882 };
    private static readonly string[] LatchNames = { "IF/ID", "ID/EX", "EX/MEM", "MEM/WB" };

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 16 };
    private readonly ThemedToolTip _toolTip = new();
    private static readonly Font FTiny = new(AppFonts.CodeTiny.FontFamily, 10f, GraphicsUnit.Pixel);
    private static readonly Font FCode = new(AppFonts.Code.FontFamily, 12f, GraphicsUnit.Pixel);
    private static readonly Font FCodeBold = new(AppFonts.Code.FontFamily, 13f, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font FUi = new("Segoe UI", 11.5f, GraphicsUnit.Pixel);
    private static readonly Font FHeader = new("Segoe UI Semibold", 10.5f, GraphicsUnit.Pixel);
    private readonly List<(RectangleF Rect, Func<string> Text)> _hotspots = new();
    private Palette _p = ThemeManager.Current;
    private CpuState? _state;
    private CycleRecord? _record;
    private CpuOptions _options = new();
    private DateTime _animationStart = DateTime.MinValue;
    private string? _lastTip;

    public DatapathView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        _timer.Tick += (_, _) =>
        {
            if (AnimationProgress >= 1f) _timer.Stop();
            Invalidate();
        };
    }

    /// <summary>Duration of the wire animation after each cycle.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int AnimationMilliseconds { get; set; } = 600;

    private float AnimationProgress =>
        AnimationMilliseconds <= 0 ? 1f : Math.Clamp((float)(DateTime.Now - _animationStart).TotalMilliseconds / AnimationMilliseconds, 0f, 1f);

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        BackColor = palette.Panel;
        Invalidate();
    }

    /// <summary>Shows the machine after a cycle and (optionally) starts the wire animation.</summary>
    public void ShowState(CpuState state, CycleRecord? record, CpuOptions options, bool animate)
    {
        _state = state;
        _record = record;
        _options = options;
        if (animate && record != null)
        {
            _animationStart = DateTime.Now;
            _timer.Start();
        }
        else
        {
            _animationStart = DateTime.MinValue;
        }

        Invalidate();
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

    // ------------------------------------------------------------------ Painting

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_p.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        float scale = Math.Min(Width / LogicalWidth, Height / LogicalHeight);
        if (scale <= 0.05f) return;
        float ox = (Width - LogicalWidth * scale) / 2f, oy = (Height - LogicalHeight * scale) / 2f;
        g.TranslateTransform(ox, oy);
        g.ScaleTransform(scale, scale);
        _hotspots.Clear();

        DrawStageColumns(g);
        DrawWires(g);
        DrawComponents(g);
        DrawLatches(g);
        DrawPackets(g);
        DrawBanner(g);
        g.ResetTransform();

        // Map hotspots to device coordinates for tooltips.
        for (int i = 0; i < _hotspots.Count; i++)
        {
            var r = _hotspots[i].Rect;
            _hotspots[i] = (new RectangleF(ox + r.X * scale, oy + r.Y * scale, r.Width * scale, r.Height * scale), _hotspots[i].Text);
        }
    }

    private StageSlot? SlotOf(PipelineStage stage) => _record?[stage];

    private void DrawStageColumns(Graphics g)
    {
        for (int s = 0; s < 5; s++)
        {
            var stage = (PipelineStage)s;
            var rect = new RectangleF(StageLeft[s], 8, StageRight[s] - StageLeft[s], 48);
            var slot = SlotOf(stage);
            Color stageColor = _p.StageColor(stage);

            // Column tint.
            var column = new RectangleF(StageLeft[s], 60, StageRight[s] - StageLeft[s], LogicalHeight - 68);
            if (slot is { IsBubble: true })
            {
                using var hatch = new HatchBrush(HatchStyle.WideDownwardDiagonal, _p.TextMuted.WithAlpha(38), Color.Transparent);
                g.FillRounded(hatch, column, 8);
            }
            else if (slot is { Instruction: not null })
            {
                using var tint = new SolidBrush(stageColor.WithAlpha(_p.IsDark ? 14 : 18));
                g.FillRounded(tint, column, 8);
            }

            // Header card.
            Color cardFill = slot switch
            {
                { Flushed: true } => _p.Hazard.WithAlpha(50),
                { Stalled: true } => _p.Warning.WithAlpha(45),
                { IsBubble: true } => _p.PanelAlt,
                { Instruction: not null } => stageColor.WithAlpha(40),
                _ => _p.PanelAlt,
            };
            using (var fill = new SolidBrush(cardFill)) g.FillRounded(fill, rect, 7);
            if (slot is { IsBubble: true })
            {
                using var hatch = new HatchBrush(HatchStyle.WideDownwardDiagonal, _p.TextMuted.WithAlpha(90), Color.Transparent);
                g.FillRounded(hatch, rect, 7);
            }

            using (var pen = new Pen(slot is { Instruction: not null } ? stageColor : _p.Border, 1.2f)) g.DrawRounded(pen, rect, 7);

            g.DrawLeft(stage.ToString(), FCodeBold, stageColor, new RectangleF(rect.X + 8, rect.Y + 3, 60, 18));
            string status = slot switch
            {
                { Flushed: true } => "FLUSHED",
                { Stalled: true } => "STALL",
                { IsBubble: true } => "BUBBLE",
                _ => string.Empty,
            };
            if (status.Length > 0)
            {
                Color statusColor = slot!.Flushed ? _p.Hazard : slot.Stalled ? _p.Warning : _p.TextMuted;
                using var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
                using var b = new SolidBrush(statusColor);
                g.DrawString(status, FHeader, b, new RectangleF(rect.X, rect.Y + 3, rect.Width - 8, 18), sf);
            }

            string text = slot switch
            {
                { Instruction: { } instr } => $"{instr.Label}  {instr.Text}",
                { IsBubble: true } => "— bubble —",
                null => "—",
                _ => "—",
            };
            g.DrawLeft(text, FCode, slot?.Instruction != null ? _p.Text : _p.TextMuted, new RectangleF(rect.X + 8, rect.Y + 24, rect.Width - 12, 20));

            var captured = slot;
            _hotspots.Add((rect, () => captured is null ? $"{stage}: idle" : $"{stage} — {captured.Note}"));
        }
    }

    // ------------------------------------------------------------------ Geometry

    private static readonly RectangleF PcRect = new(8, 205, 48, 64);
    private static readonly RectangleF PcAdder = new(70, 92, 34, 52);
    private static readonly RectangleF IMemRect = new(92, 182, 92, 116);
    private static readonly RectangleF RegFileRect = new(268, 172, 118, 138);
    private static readonly RectangleF SignExtRect = new(286, 338, 80, 30);
    private static readonly RectangleF HazardRect = new(250, 80, 150, 40);
    private static readonly RectangleF MuxARect = new(486, 178, 22, 56);
    private static readonly RectangleF MuxBRect = new(486, 258, 22, 56);
    private static readonly RectangleF ForwardRect = new(470, 378, 160, 36);
    private static readonly RectangleF BranchRect = new(540, 92, 110, 40);
    private static readonly RectangleF DMemRect = new(724, 190, 120, 130);
    private static readonly RectangleF WbMuxRect = new(930, 220, 22, 66);
    private static readonly PointF[] AluShape =
    {
        new(560, 168), new(626, 196), new(626, 296), new(560, 324), new(560, 262), new(574, 246), new(560, 230),
    };

    private List<Wire> BuildWires()
    {
        var wires = new List<Wire>();
        bool ifActive = SlotOf(PipelineStage.IF) is { Instruction: not null };
        bool idActive = SlotOf(PipelineStage.ID) is { Instruction: not null, Stalled: false, Flushed: false };
        var exSlot = SlotOf(PipelineStage.EX);
        bool exActive = exSlot is { Instruction: not null };
        var memSlot = SlotOf(PipelineStage.MEM);
        bool memActive = memSlot is { Instruction: not null };
        bool memAccess = memSlot?.Instruction?.IsMemoryAccess == true;
        var wbSlot = SlotOf(PipelineStage.WB);
        bool wbActive = wbSlot?.Instruction?.WritesRegister == true;

        // IF
        wires.Add(new Wire(PipelineStage.IF, ifActive, new PointF(56, 237), new PointF(92, 237)));
        wires.Add(new Wire(PipelineStage.IF, ifActive, new PointF(184, 240), new PointF(212, 240)));
        wires.Add(new Wire(PipelineStage.IF, ifActive, new PointF(60, 237), new PointF(60, 118), new PointF(70, 118)));
        wires.Add(new Wire(PipelineStage.IF, ifActive, new PointF(104, 118), new PointF(212, 118)));

        // ID
        wires.Add(new Wire(PipelineStage.ID, idActive, new PointF(222, 210), new PointF(268, 210)));
        wires.Add(new Wire(PipelineStage.ID, idActive, new PointF(222, 260), new PointF(268, 260)));
        wires.Add(new Wire(PipelineStage.ID, idActive, new PointF(386, 206), new PointF(442, 206)));
        wires.Add(new Wire(PipelineStage.ID, idActive, new PointF(386, 284), new PointF(442, 284)));
        wires.Add(new Wire(PipelineStage.ID, idActive, new PointF(246, 260), new PointF(246, 353), new PointF(286, 353)));
        wires.Add(new Wire(PipelineStage.ID, idActive, new PointF(366, 353), new PointF(442, 353)));
        wires.Add(new Wire(PipelineStage.ID, false, new PointF(222, 118), new PointF(442, 118)));

        // EX
        wires.Add(new Wire(PipelineStage.EX, exActive, new PointF(452, 206), new PointF(486, 206)));
        wires.Add(new Wire(PipelineStage.EX, exActive, new PointF(452, 284), new PointF(486, 284)));
        wires.Add(new Wire(PipelineStage.EX, exActive, new PointF(508, 206), new PointF(560, 206)));
        wires.Add(new Wire(PipelineStage.EX, exActive, new PointF(508, 286), new PointF(560, 286)));
        wires.Add(new Wire(PipelineStage.EX, exActive, new PointF(626, 246), new PointF(692, 246)));
        wires.Add(new Wire(PipelineStage.EX, exActive && exSlot!.Instruction!.IsStore, new PointF(474, 284), new PointF(474, 340), new PointF(692, 340)));
        wires.Add(new Wire(PipelineStage.EX, exActive && exSlot!.Instruction!.IsBranch, new PointF(452, 118), new PointF(540, 112)));

        // MEM
        wires.Add(new Wire(PipelineStage.MEM, memActive, new PointF(702, 246), new PointF(724, 246)));
        wires.Add(new Wire(PipelineStage.MEM, memSlot?.Instruction?.IsStore == true, new PointF(702, 340), new PointF(712, 340), new PointF(712, 296), new PointF(724, 296)));
        wires.Add(new Wire(PipelineStage.MEM, memAccess && memSlot!.Instruction!.IsLoad, new PointF(844, 240), new PointF(882, 240)));
        wires.Add(new Wire(PipelineStage.MEM, memActive && !memAccess, new PointF(712, 246), new PointF(712, 378), new PointF(870, 378), new PointF(870, 270), new PointF(882, 270)));

        // WB
        wires.Add(new Wire(PipelineStage.WB, wbActive, new PointF(892, 240), new PointF(930, 240)));
        wires.Add(new Wire(PipelineStage.WB, wbActive, new PointF(892, 270), new PointF(930, 270)));
        wires.Add(new Wire(PipelineStage.WB, wbActive, new PointF(952, 253), new PointF(972, 253), new PointF(972, 448), new PointF(256, 448), new PointF(256, 296), new PointF(268, 296)));
        return wires;
    }

    private IEnumerable<(Wire Wire, ForwardingEvent Event)> ForwardWires()
    {
        if (_record is null) yield break;
        foreach (var f in _record.Forwards)
        {
            float targetY = f.Operand == 'A' ? 196 : 274;
            Wire w = f.Source == ForwardSource.ExMem
                ? new Wire(PipelineStage.EX, true, new PointF(698, 246), new PointF(698, 160), new PointF(478, 160), new PointF(478, targetY), new PointF(486, targetY))
                : new Wire(PipelineStage.EX, true, new PointF(962, 253), new PointF(962, 428), new PointF(466, 428), new PointF(466, targetY + 20), new PointF(486, targetY + 20));
            yield return (w, f);
        }
    }

    private void DrawWires(Graphics g)
    {
        using var idle = new Pen(_p.Border, 1.6f);
        foreach (var wire in BuildWires())
        {
            if (wire.Active)
            {
                using var pen = new Pen(_p.StageColor(wire.Stage).WithAlpha(200), 2.2f);
                DrawPolyline(g, pen, wire.Points, true);
            }
            else
            {
                DrawPolyline(g, idle, wire.Points, true);
            }
        }

        // Forwarding paths: always drawn faintly, highlighted in violet when used.
        using (var faint = new Pen(_p.Secondary.WithAlpha(_options.Forwarding ? 55 : 0), 1.2f) { DashStyle = DashStyle.Dash })
        {
            if (_options.Forwarding)
            {
                DrawPolyline(g, faint, new[] { new PointF(698, 246), new PointF(698, 160), new PointF(478, 160), new PointF(478, 196), new PointF(486, 196) }, false);
                DrawPolyline(g, faint, new[] { new PointF(962, 253), new PointF(962, 428), new PointF(466, 428), new PointF(466, 294), new PointF(486, 294) }, false);
            }
        }

        foreach (var (wire, f) in ForwardWires())
        {
            using var glow = new Pen(_p.Secondary.WithAlpha(70), 7f) { LineJoin = LineJoin.Round };
            using var pen = new Pen(_p.Secondary, 2.6f) { LineJoin = LineJoin.Round };
            DrawPolyline(g, glow, wire.Points, false);
            DrawPolyline(g, pen, wire.Points, true);
            var mid = wire.Points[2];
            string label = $"R{f.Register}={f.Value} ({ForwardingUnit.Name(f.Source)})";
            var size = g.MeasureString(label, FTiny);
            float lx = f.Source == ForwardSource.ExMem ? 560 : 600;
            float ly = f.Source == ForwardSource.ExMem ? 146 + (f.Operand == 'B' ? -14 : 0) : 414 + (f.Operand == 'B' ? -14 : 0);
            var lr = new RectangleF(lx, ly, size.Width + 8, 14);
            using (var bg = new SolidBrush(_p.Panel)) g.FillRounded(bg, lr, 4);
            using (var b = new SolidBrush(_p.Secondary)) g.DrawString(label, FTiny, b, lr.X + 4, lr.Y + 1);
            _ = mid;
        }
    }

    private static void DrawPolyline(Graphics g, Pen pen, IReadOnlyList<PointF> pts, bool arrow)
    {
        if (pts.Count < 2) return;
        g.DrawLines(pen, pts.ToArray());
        if (arrow)
        {
            using var brush = new SolidBrush(pen.Color);
            g.DrawArrowHead(brush, pts[^2], pts[^1], 5f + pen.Width);
        }
    }

    private void DrawComponents(Graphics g)
    {
        var st = _state;
        var exInstr = SlotOf(PipelineStage.EX)?.Instruction;
        var memSlot = SlotOf(PipelineStage.MEM);

        Box(g, PcRect, "PC", st is null ? string.Empty : $"0x{st.Pc:X4}", PipelineStage.IF,
            () => st is null ? "Program counter" : $"Program counter: next fetch from 0x{st.Pc:X4}");
        Adder(g, PcAdder, "+4");
        Box(g, IMemRect, "Instr\nMemory", string.Empty, PipelineStage.IF, () => "Instruction memory: read-only, separate from data memory (Harvard)." +
            (_options.SingleMemoryPort ? "\nSingle-port mode: shares the port with data memory → structural hazards." : string.Empty));
        Box(g, RegFileRect, "Register\nFile", "R0–R15", PipelineStage.ID,
            () => "Register file: written in the first half of the cycle (WB), read in the second half (ID).");
        Ellipse(g, SignExtRect, "Sign ext", PipelineStage.ID);

        // Hazard detection unit.
        var idSlot = SlotOf(PipelineStage.ID);
        bool stall = idSlot?.Stalled == true;
        DrawUnit(g, HazardRect, "Hazard Detection", stall ? _p.Hazard : _p.TextMuted, stall,
            () => stall ? idSlot!.Note : "Hazard detection unit: stalls ID on load-use hazards" + (_options.Forwarding ? "." : " and on every RAW hazard (forwarding is off)."));

        // Muxes and ALU.
        var fwd = _record?.Forwards ?? (IReadOnlyList<ForwardingEvent>)Array.Empty<ForwardingEvent>();
        Mux(g, MuxARect, fwd.Any(f => f.Operand == 'A'));
        Mux(g, MuxBRect, fwd.Any(f => f.Operand == 'B'));

        using (var path = new GraphicsPath())
        {
            path.AddPolygon(AluShape);
            bool active = exInstr != null && _record?.Alu != null;
            using var fill = new SolidBrush(active ? _p.StageEx.WithAlpha(45) : _p.PanelAlt);
            using var pen = new Pen(active ? _p.StageEx : _p.Border, 1.6f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
            g.DrawCentered("ALU", FCodeBold, active ? _p.Text : _p.TextMuted, new RectangleF(574, 226, 50, 18));
            if (active)
            {
                var alu = _record!.Alu!;
                g.DrawCentered(alu.Symbol, FCode, _p.StageEx, new RectangleF(574, 244, 50, 16));
                g.DrawLeft(alu.Value.ToString(), FTiny, _p.Text, new RectangleF(630, 226, 60, 14));
            }

            _hotspots.Add((new RectangleF(560, 168, 66, 156), () =>
            {
                var a = _record?.Alu;
                return a is null ? "ALU: idle this cycle" : $"ALU ({_record!.AluInstruction?.Text}): {a.A} {a.Symbol} {a.B} = {a.Value}\n{Cpu.FlagsText(a.Flags)}\nOpen the ALU tab for the bit-level view.";
            }));
        }

        DrawUnit(g, ForwardRect, "Forwarding Unit", fwd.Count > 0 ? _p.Secondary : _p.TextMuted, fwd.Count > 0,
            () => !_options.Forwarding ? "Forwarding is disabled: dependent instructions wait in ID until the value is written back."
                : fwd.Count == 0 ? "Forwarding unit: compares EX source registers with the destinations in EX/MEM and MEM/WB."
                : string.Join("\n", fwd.Select(f => $"R{f.Register} → operand {f.Operand} from {ForwardingUnit.Name(f.Source)} (value {f.Value})")));
        if (!_options.Forwarding)
        {
            using var strike = new Pen(_p.TextMuted, 1.2f);
            g.DrawLine(strike, ForwardRect.Left + 8, ForwardRect.Bottom - 8, ForwardRect.Right - 8, ForwardRect.Top + 8);
        }

        bool branch = exInstr?.IsBranch == true;
        var hz = _record?.Hazards.FirstOrDefault(h => h.Kind == HazardKind.Control && h.Resolution == HazardResolution.Flush);
        DrawUnit(g, BranchRect, "Branch / PC sel", hz != null ? _p.Hazard : branch ? _p.StageEx : _p.TextMuted, branch || hz != null,
            () => hz?.Message ?? $"Branches resolve in EX. Policy: {CpuOptions.PolicyName(_options.BranchPolicy)}.");

        // Data memory + cache.
        bool memAccess = memSlot?.Instruction?.IsMemoryAccess == true;
        var access = _record?.CacheAccesses.FirstOrDefault();
        Color memColor = access is null ? _p.StageMem : access.Hit ? _p.Success : _p.Hazard;
        Box(g, DMemRect, "Data Memory", string.Empty, PipelineStage.MEM, () => access?.Description ?? "Data memory behind the L1 data cache.", memAccess);
        var cacheRect = new RectangleF(DMemRect.X + 12, DMemRect.Bottom - 46, DMemRect.Width - 24, 34);
        using (var cfill = new SolidBrush(memAccess ? memColor.WithAlpha(50) : _p.Panel)) g.FillRounded(cfill, cacheRect, 5);
        using (var cpen = new Pen(memAccess ? memColor : _p.Border)) g.DrawRounded(cpen, cacheRect, 5);
        g.DrawCentered(access is null ? "L1 D$" : access.Hit ? "L1 D$  HIT" : "L1 D$  MISS", FCode, memAccess ? memColor : _p.TextMuted, cacheRect);

        // WB mux.
        Mux(g, WbMuxRect, false, SlotOf(PipelineStage.WB)?.Instruction?.WritesRegister == true ? _p.StageWb : null);
    }

    private void DrawLatches(Graphics g)
    {
        var pipe = _state?.Pipeline;
        PipelineEntry?[] entries = { pipe?.IfId, pipe?.IdEx, pipe?.ExMem, pipe?.MemWb };
        for (int i = 0; i < 4; i++)
        {
            var r = new RectangleF(LatchX[i] - 6, 70, 18, 350);
            var e = entries[i];
            Color c = e is { IsBubble: false } ? _p.StageColor((PipelineStage)(i + 1)) : _p.Border;
            using (var fill = new SolidBrush(e is { IsBubble: false } ? c.WithAlpha(60) : _p.PanelAlt)) g.FillRounded(fill, r, 4);
            if (e is { IsBubble: true })
            {
                using var hatch = new HatchBrush(HatchStyle.WideDownwardDiagonal, _p.TextMuted.WithAlpha(110), Color.Transparent);
                g.FillRounded(hatch, r, 4);
            }

            using (var pen = new Pen(c, 1.4f)) g.DrawRounded(pen, r, 4);

            var state = g.Save();
            g.TranslateTransform(r.X + r.Width / 2, r.Y + r.Height / 2);
            g.RotateTransform(-90);
            g.DrawCentered(LatchNames[i], FHeader, e is { IsBubble: false } ? _p.Text : _p.TextMuted, new RectangleF(-r.Height / 2, -r.Width / 2, r.Height, r.Width));
            g.Restore(state);

            // Latch contents under the bar.
            string content = LatchContent(i, e);
            g.DrawCentered(content, FTiny, _p.TextMuted, new RectangleF(LatchX[i] - 55, 424, 112, 14));
            int index = i;
            _hotspots.Add((r, () => LatchTooltip(index, entries[index])));
        }
    }

    private static string LatchContent(int index, PipelineEntry? e)
    {
        if (e is null) return "empty";
        if (e.IsBubble) return "bubble";
        return index switch
        {
            0 => $"PC 0x{e.Instruction.Address:X4}",
            1 => $"A={e.RsValue} B={e.RtValue}",
            2 => e.Instruction.IsBranch ? (e.BranchTaken ? "taken" : "not taken") : $"ALU={e.AluResult}",
            _ => e.Instruction.WritesRegister ? $"R{e.Instruction.DestinationRegister}←{e.WriteValue}" : "no write",
        };
    }

    private static string LatchTooltip(int index, PipelineEntry? e)
    {
        string name = LatchNames[index];
        if (e is null) return $"{name}: empty";
        if (e.IsBubble) return $"{name}: bubble — {e.BubbleReason}";
        var i = e.Instruction;
        return index switch
        {
            0 => $"{name}: {i.Label} {i.Text}\nInstruction word 0x{i.Encode():X8} fetched from 0x{i.Address:X4}",
            1 => $"{name}: {i.Label} {i.Text}\nRs (R{i.Rs}) = {e.RsValue}, Rt (R{i.Rt}) = {e.RtValue}, imm = {i.Immediate}",
            2 => $"{name}: {i.Label} {i.Text}\nALU result = {e.AluResult} (0x{e.AluResult:X8})" + (i.IsStore ? $"\nStore data = {e.StoreValue}" : string.Empty),
            _ => $"{name}: {i.Label} {i.Text}\n" + (i.WritesRegister ? $"Will write R{i.DestinationRegister} = {e.WriteValue}" : "No register write"),
        };
    }

    private void DrawPackets(Graphics g)
    {
        if (_record is null || _animationStart == DateTime.MinValue) return;
        float t = AnimationProgress;
        if (t >= 1f) return;
        float eased = 1f - MathF.Pow(1f - t, 3f);
        foreach (var wire in BuildWires().Where(w => w.Active))
            DrawPacket(g, wire.Points, eased, _p.StageColor(wire.Stage));
        foreach (var (wire, _) in ForwardWires())
            DrawPacket(g, wire.Points, eased, _p.Secondary);
    }

    private static void DrawPacket(Graphics g, IReadOnlyList<PointF> pts, float t, Color color)
    {
        float total = 0;
        for (int i = 1; i < pts.Count; i++) total += Distance(pts[i - 1], pts[i]);
        float target = total * t, walked = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            float seg = Distance(pts[i - 1], pts[i]);
            if (walked + seg >= target || i == pts.Count - 1)
            {
                float u = seg <= 0 ? 0 : Math.Clamp((target - walked) / seg, 0, 1);
                var pos = new PointF(pts[i - 1].X + (pts[i].X - pts[i - 1].X) * u, pts[i - 1].Y + (pts[i].Y - pts[i - 1].Y) * u);
                using var glow = new SolidBrush(color.WithAlpha(70));
                using var core = new SolidBrush(color);
                g.FillEllipse(glow, pos.X - 7, pos.Y - 7, 14, 14);
                g.FillEllipse(core, pos.X - 3.5f, pos.Y - 3.5f, 7, 7);
                return;
            }

            walked += seg;
        }
    }

    private void DrawBanner(Graphics g)
    {
        var hazards = _record?.Hazards.Where(h => h.Resolution != HazardResolution.Forward).ToList();
        if (hazards is null || hazards.Count == 0) return;
        var h = hazards[0];
        string text = h.Kind switch
        {
            HazardKind.LoadUse => $"STALL · load-use on R{h.Register}",
            HazardKind.DataRaw => $"STALL · RAW on R{h.Register}",
            HazardKind.Control => h.Resolution == HazardResolution.Flush ? $"FLUSH · {h.PenaltyCycles} cycle{(h.PenaltyCycles == 1 ? string.Empty : "s")} lost" : "STALL · control",
            _ => "STALL · structural (memory port)",
        };
        var size = g.MeasureString(text, FHeader);
        var r = new RectangleF(HazardRect.X, HazardRect.Y - 20, size.Width + 16, 17);
        using (var b = new SolidBrush(_p.Hazard.WithAlpha(40))) g.FillRounded(b, r, 8);
        using (var pen = new Pen(_p.Hazard)) g.DrawRounded(pen, r, 8);
        g.DrawCentered(text, FHeader, _p.Hazard, r);
        _hotspots.Add((r, () => string.Join("\n", hazards.Select(x => x.Message))));
    }

    private void Box(Graphics g, RectangleF r, string title, string value, PipelineStage stage, Func<string> tip, bool? activeOverride = null)
    {
        bool active = activeOverride ?? SlotOf(stage) is { Instruction: not null };
        Color c = _p.StageColor(stage);
        using (var fill = new SolidBrush(active ? c.WithAlpha(32) : _p.PanelAlt)) g.FillRounded(fill, r, 6);
        using (var pen = new Pen(active ? c : _p.Border, 1.4f)) g.DrawRounded(pen, r, 6);
        var titleRect = value.Length > 0 ? new RectangleF(r.X, r.Y + 4, r.Width, r.Height / 2) : r;
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        using (var b = new SolidBrush(active ? _p.Text : _p.TextMuted))
            g.DrawString(title, FUi, b, titleRect, sf);
        if (value.Length > 0) g.DrawCentered(value, FTiny, c, new RectangleF(r.X, r.Y + r.Height / 2, r.Width, r.Height / 2 - 4));
        _hotspots.Add((r, tip));
    }

    private void Ellipse(Graphics g, RectangleF r, string text, PipelineStage stage)
    {
        bool active = SlotOf(stage) is { Instruction: not null };
        using (var fill = new SolidBrush(_p.PanelAlt)) g.FillEllipse(fill, r);
        using (var pen = new Pen(active ? _p.StageColor(stage) : _p.Border, 1.2f)) g.DrawEllipse(pen, r);
        g.DrawCentered(text, FUi, _p.TextMuted, r);
        _hotspots.Add((r, () => "Sign extension: widens the 16-bit immediate to 32 bits."));
    }

    private void Adder(Graphics g, RectangleF r, string label)
    {
        var pts = new[] { new PointF(r.X, r.Y), new PointF(r.Right, r.Y + r.Height * 0.25f), new PointF(r.Right, r.Y + r.Height * 0.75f), new PointF(r.X, r.Bottom) };
        using (var fill = new SolidBrush(_p.PanelAlt)) g.FillPolygon(fill, pts);
        using (var pen = new Pen(_p.Border, 1.2f)) g.DrawPolygon(pen, pts);
        g.DrawCentered(label, FTiny, _p.TextMuted, r);
    }

    private void Mux(Graphics g, RectangleF r, bool forwarded, Color? activeColor = null)
    {
        Color c = forwarded ? _p.Secondary : activeColor ?? _p.Border;
        using (var fill = new SolidBrush(forwarded ? _p.Secondary.WithAlpha(50) : _p.PanelAlt)) g.FillRounded(fill, r, 9);
        using (var pen = new Pen(c, 1.3f)) g.DrawRounded(pen, r, 9);
        g.DrawCentered("M", FTiny, forwarded ? _p.Secondary : _p.TextMuted, r);
    }

    private void DrawUnit(Graphics g, RectangleF r, string title, Color color, bool active, Func<string> tip)
    {
        using (var fill = new SolidBrush(active ? color.WithAlpha(40) : _p.PanelAlt)) g.FillRounded(fill, r, 6);
        using (var pen = new Pen(active ? color : _p.Border, active ? 1.6f : 1f) { DashStyle = active ? DashStyle.Solid : DashStyle.Dash })
            g.DrawRounded(pen, r, 6);
        g.DrawCentered(title, FUi, active ? color : _p.TextMuted, r);
        _hotspots.Add((r, tip));
    }

    private static float Distance(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // ------------------------------------------------------------------ Tooltips

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        string? tip = null;
        for (int i = _hotspots.Count - 1; i >= 0; i--)
        {
            if (_hotspots[i].Rect.Contains(e.Location))
            {
                tip = _hotspots[i].Text();
                break;
            }
        }

        if (tip == _lastTip) return;
        _lastTip = tip;
        if (tip is null) _toolTip.Hide(this);
        else _toolTip.ShowAt(tip, this, e.X + 16, e.Y + 18);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _lastTip = null;
        _toolTip.Hide(this);
    }

    private sealed record Wire(PipelineStage Stage, bool Active, params PointF[] Points);
}
