using CpuSimulator.Core;

namespace CpuSimulator.UI;

/// <summary>Simple themed dialog that shows read-only text (instruction set reference, about box).</summary>
public sealed class InfoDialog : Form
{
    public InfoDialog(string title, string text, Size size)
    {
        Text = title;
        Size = size;
        MinimumSize = new Size(480, 320);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = AppFonts.Ui;

        var header = new SectionHeader(title);
        var box = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            Font = AppFonts.CodeSmall,
            Text = text,
            WordWrap = true,
            DetectUrls = false,
        };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(12, 10, 12, 10) };
        var close = new ModernButton { Text = "Close", Accent = true, Dock = DockStyle.Right, Width = 100, DialogResult = DialogResult.OK };
        bottom.Controls.Add(close);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 8, 8, 8), Tag = "background" };
        body.Controls.Add(box);
        Controls.Add(body);
        Controls.Add(bottom);
        Controls.Add(header);
        AcceptButton = close;
        CancelButton = close;
        ThemeManager.Apply(this);
    }

    /// <summary>Reference text for the instruction set and assembler syntax.</summary>
    public static string InstructionSetReference()
    {
        var lines = new List<string>
        {
            "INSTRUCTIONS",
            "────────────",
        };
        foreach (var op in Enum.GetValues<Opcode>())
            lines.Add($"  {op,-5} 0x{Instruction.OpcodeBits(op):X2}   {Instruction.Describe(op)}");
        lines.AddRange(new[]
        {
            string.Empty,
            "PSEUDO-INSTRUCTIONS",
            "───────────────────",
            "  MOV rd, rs        → ADD rd, rs, R0",
            "  LI  rd, imm       → ADDI rd, R0, imm",
            "  B   label         → BEQ R0, R0, label",
            string.Empty,
            "SYNTAX",
            "──────",
            "  Comments          # ...   ; ...   // ...",
            "  Labels            loop:   (may share a line with an instruction)",
            "  Registers         R0–R15, $0–$15, zero (R0 always reads 0)",
            "  Numbers           42, -7, 0x2A, 0b101010",
            "  Sections          .text (default), .data (starts at address 0x0000)",
            "  Data              .word 1, 2, 3    .space 64",
            "  Constants         .equ SIZE, 16",
            "  Memory operands   LW R1, 8(R2)   SW R1, array(R0)   LW R1, array+4(R0)",
            string.Empty,
            "PIPELINE",
            "────────",
            "  IF  fetch the instruction at PC, PC += 4",
            "  ID  decode, read registers, hazard detection; jumps redirect the PC here",
            "  EX  ALU / address calculation, operand forwarding, branches resolve here",
            "  MEM data cache access for LW / SW",
            "  WB  write the register file (first half of the cycle)",
            string.Empty,
            "ENCODING",
            "────────",
            "  R: op[31:26] rd[25:22] rs[21:18] rt[17:14]",
            "  I: op[31:26] rt[25:22] rs[21:18] imm[15:0]",
            "  J: op[31:26] target[25:0]  (word address)",
            string.Empty,
            "SHORTCUTS",
            "─────────",
            "  F5 run / pause    F10 step    Shift+F10 step back    Ctrl+R reset",
            "  Ctrl+O open       Ctrl+S save Ctrl+T statistics report",
            "  Click the editor gutter to toggle a breakpoint (pauses when the line is fetched).",
        });
        return string.Join(Environment.NewLine, lines);
    }
}
