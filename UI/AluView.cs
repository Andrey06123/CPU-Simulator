using System.Drawing.Drawing2D;
using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>
/// Bit-level view of the most recent ALU operation: both operands in binary, the carry chain of
/// the ripple-carry adder, the result, overflow detection and how each flag is derived.
/// </summary>
public sealed class AluView : Control, IThemeable
{
    private Palette _p = ThemeManager.Current;
    private AluResult? _alu;
    private Instruction? _instruction;
    private bool _current;
    private BitGrid _layout;

    public AluView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
    }

    public void ApplyTheme(Palette palette)
    {
        _p = palette;
        Invalidate();
    }

    /// <summary>Shows <paramref name="alu"/>; <paramref name="thisCycle"/> marks whether it happened in the latest cycle.</summary>
    public void ShowOperation(AluResult? alu, Instruction? instruction, bool thisCycle)
    {
        _alu = alu;
        _instruction = instruction;
        _current = thisCycle;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_p.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        float pad = 12 * DeviceDpi / 96f;

        if (_alu is null)
        {
            g.DrawCentered("The ALU has not executed anything yet.\nStep the CPU (F10) to see the bit-level operation.", AppFonts.Ui, _p.TextMuted, ClientRectangle);
            return;
        }

        var a = _alu;
        string head = (_instruction is null ? "ALU" : $"{_instruction.Label}  {_instruction.Text}") + (_current ? "   · this cycle" : "   · most recent");
        g.DrawLeft(head, AppFonts.CodeBold, _current ? _p.Accent : _p.TextMuted, new RectangleF(pad, 6 * DeviceDpi / 96f, Width - 2 * pad, 20 * DeviceDpi / 96f));
        string how = a.Operation switch
        {
            AluOperation.Add => "Addition: A + B through a 32-bit ripple-carry adder.",
            AluOperation.Sub => "Subtraction in two's complement: A − B = A + ~B + 1 (invert B, carry-in 1).",
            AluOperation.Slt => "SLT: compute A − B = A + ~B + 1, then result = N XOR V (signed less-than).",
            AluOperation.And => "Bitwise AND: each result bit is 1 only when both bits are 1.",
            AluOperation.Or => "Bitwise OR: each result bit is 1 when either bit is 1.",
            _ => "Bitwise XOR: each result bit is 1 when the bits differ.",
        };
        g.DrawLeft(how, AppFonts.UiSmall, _p.TextMuted, new RectangleF(pad, 28 * DeviceDpi / 96f, Width - 2 * pad, 18 * DeviceDpi / 96f));

        float s = DeviceDpi / 96f;
        float labelW = Math.Max(54 * s, g.MeasureString("result", AppFonts.CodeSmall).Width + 4 * s);
        _layout = new BitGrid(pad, labelW, 4 * s, s, Width);
        float cell = _layout.Cell, h = _layout.RowHeight, x0 = _layout.X0;
        float y = 50 * s;

        float BitX(int bit) => _layout.BitX(bit);

        // Bit index header: one label per nibble, left-aligned over its first bit.
        float headH = AppFonts.CodeTiny.GetHeight(g) + 2;
        using (var tiny = new SolidBrush(_p.TextMuted))
            for (int bit = 31; bit >= 0; bit -= 4)
                g.DrawString(bit.ToString(), AppFonts.CodeTiny, tiny, BitX(bit) - 1, y);
        y += headH;
        bool overflowBit = a.UsesAdder && (a.CarryInto(31) ^ a.CarryInto(32)) == 1;
        if (overflowBit)
        {
            var col = new RectangleF(BitX(31) - 2, y - 2, cell + 3, h * 4 + 12);
            using var pen = new Pen(_p.Hazard, 1.5f) { DashStyle = DashStyle.Dash };
            g.DrawRounded(pen, col, 4);
        }

        if (a.UsesAdder)
        {
            g.DrawLeft("carry", AppFonts.Header, _p.Warning, new RectangleF(pad, y, labelW, h));
            var outRect = new RectangleF(x0 - 16 * s, y + 1, cell - 1, h - 2);
            DrawBit(g, outRect, a.CarryInto(32), _p.Warning, strong: true);
            for (int bit = 31; bit >= 0; bit--)
                DrawBit(g, new RectangleF(BitX(bit), y + 1, cell - 1, h - 2), a.CarryInto(bit), _p.Warning, strong: false);
            y += h + 2;
        }
        else
        {
            g.DrawLeft("no carry chain for logic operations", AppFonts.UiSmall, _p.TextMuted, new RectangleF(pad, y, Width - 2 * pad, h));
            y += h + 2;
        }

        DrawRow(g, "A", a.A, _p.StageId, ref y);
        bool inverted = a.AdderB != a.B;
        DrawRow(g, inverted ? "~B" : "B", a.AdderB, _p.StageIf, ref y);

        using (var sep = new Pen(_p.Border, 1.5f)) g.DrawLine(sep, x0, y + 1, BitX(0) + cell, y + 1);
        g.DrawLeft(a.Symbol, AppFonts.CodeBold, _p.TextMuted, new RectangleF(x0 - 18 * s, y - h, 18 * s, h));
        y += 5;
        DrawRow(g, a.Operation == AluOperation.Slt ? "A−B" : "result", a.AdderOutput, _p.StageEx, ref y);

        // Decimal / hex interpretation.
        y += 6;
        var lines = new List<(string Text, Color Color)>
        {
            ($"A      = {a.A,12}   0x{(uint)a.A:X8}", _p.Text),
            ($"B      = {a.B,12}   0x{(uint)a.B:X8}" + (inverted ? $"   (~B = 0x{(uint)a.AdderB:X8}, carry-in = {a.CarryIn})" : string.Empty), _p.Text),
            ($"result = {a.Value,12}   0x{(uint)a.Value:X8}   unsigned {(uint)a.Value}", _p.Accent),
        };
        float lineH = AppFonts.CodeSmall.GetHeight(g) + 3;
        foreach (var (text, color) in lines)
        {
            g.DrawLeft(text, AppFonts.CodeSmall, color, new RectangleF(pad, y, Width - 2 * pad, lineH));
            y += lineH;
        }

        // Flags.
        y += 8;
        (string Name, StatusFlags Flag, Color Color)[] flags =
        {
            ("Z", StatusFlags.Z, _p.Accent),
            ("N", StatusFlags.N, _p.Secondary),
            ("C", StatusFlags.C, _p.Warning),
            ("V", StatusFlags.V, _p.Hazard),
        };
        float fx = pad;
        foreach (var f in flags)
        {
            bool on = a.Flags.HasFlag(f.Flag);
            var r = new RectangleF(fx, y, 46 * s, 26 * s);
            using (var b = new SolidBrush(on ? f.Color.WithAlpha(70) : _p.PanelAlt)) g.FillRounded(b, r, 6);
            using (var pen = new Pen(on ? f.Color : _p.Border)) g.DrawRounded(pen, r, 6);
            g.DrawCentered($"{f.Name} {(on ? 1 : 0)}", AppFonts.CodeBold, on ? _p.Text : _p.TextMuted, r);
            fx += 54 * s;
        }

        if (overflowBit)
            g.DrawLeft("Signed overflow!", AppFonts.UiBold, _p.Hazard, new RectangleF(fx + 6 * s, y, Width - fx - pad, 26 * s));
        y += 34 * s;

        foreach (string line in a.ExplainFlags())
        {
            var size = g.MeasureString(line, AppFonts.UiSmall, (int)(Width - 2 * pad));
            using var brush = new SolidBrush(_p.Text);
            g.DrawString(line, AppFonts.UiSmall, brush, new RectangleF(pad, y, Width - 2 * pad, size.Height + 2));
            y += size.Height + 3;
        }

        if (_instruction is { } instr && !instr.SetsFlags)
        {
            y += 4;
            string note = instr.IsBranch
                ? "Branches use the ALU to compare (Z = equal) but do not change the architectural flags."
                : "Address calculation: the flags are not written back for loads and stores.";
            g.DrawLeft(note, AppFonts.UiSmall, _p.TextMuted, new RectangleF(pad, y, Width - 2 * pad, 18 * DeviceDpi / 96f));
        }
    }

    private void DrawRow(Graphics g, string label, int value, Color color, ref float y)
    {
        var l = _layout;
        g.DrawLeft(label, AppFonts.CodeSmall, color, new RectangleF(l.Pad, y, l.LabelWidth, l.RowHeight));
        for (int bit = 31; bit >= 0; bit--)
            DrawBit(g, new RectangleF(l.BitX(bit), y + 1, l.Cell - 1, l.RowHeight - 2), (value >> bit) & 1, color, strong: bit == 31);
        y += l.RowHeight + 2;
    }

    /// <summary>Geometry of the bit grid, scaled for the current DPI.</summary>
    private readonly record struct BitGrid(float Pad, float LabelWidth, float Gap, float Scale, int Width)
    {
        public float X0 => Pad + LabelWidth + 18 * Scale;
        public float Cell => Math.Clamp((Width - X0 - Pad - 7 * Gap) / 32f, 7f * Scale, 18f * Scale);
        public float RowHeight => Math.Max(14 * Scale, Cell + 2);
        public float BitX(int bit) => X0 + (31 - bit) * Cell + (31 - bit) / 4 * Gap;
    }
    private void DrawBit(Graphics g, RectangleF r, int bit, Color color, bool strong)
    {
        using (var b = new SolidBrush(bit == 1 ? color.WithAlpha(strong ? 150 : 95) : _p.PanelAlt)) g.FillRounded(b, r, 2.5f);
        if (r.Width >= AppFonts.CodeTiny.GetHeight(g) * 0.6f) g.DrawCentered(bit.ToString(), AppFonts.CodeTiny, bit == 1 ? _p.Text : _p.TextMuted, r);
    }
}
