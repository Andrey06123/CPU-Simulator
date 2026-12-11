namespace CpuSimulator.Core;

/// <summary>Operation codes of the simulated MIPS-like instruction set.</summary>
public enum Opcode
{
    NOP,
    ADD,
    SUB,
    AND,
    OR,
    XOR,
    SLT,
    ADDI,
    LW,
    SW,
    BEQ,
    BNE,
    J,
    HALT,
}

/// <summary>Encoding format of an instruction word.</summary>
public enum InstructionFormat
{
    /// <summary>Register format: <c>op rd, rs, rt</c>.</summary>
    R,

    /// <summary>Immediate format: <c>op rt, rs, imm16</c> (loads, stores, branches, ADDI).</summary>
    I,

    /// <summary>Jump format: <c>op target26</c>.</summary>
    J,

    /// <summary>No operands (NOP, HALT).</summary>
    None,
}

/// <summary>
/// One decoded, immutable machine instruction as produced by the <see cref="Assembler"/>.
/// </summary>
/// <remarks>
/// <para>
/// The register conventions follow MIPS: R-type instructions write <see cref="Rd"/> and read
/// <see cref="Rs"/> and <see cref="Rt"/>; I-type ALU instructions and loads write <see cref="Rt"/>
/// and read <see cref="Rs"/>; stores read <see cref="Rs"/> (base) and <see cref="Rt"/> (data);
/// branches compare <see cref="Rs"/> with <see cref="Rt"/>.
/// </para>
/// <para>
/// The 32-bit encoding (see <see cref="Encode"/>) uses a 6-bit opcode followed by 4-bit register
/// fields, because the machine has 16 registers:
/// R: <c>op[31:26] rd[25:22] rs[21:18] rt[17:14]</c>,
/// I: <c>op[31:26] rt[25:22] rs[21:18] imm[15:0]</c>,
/// J: <c>op[31:26] target[25:0]</c> (word address).
/// </para>
/// </remarks>
public sealed class Instruction
{
    public Instruction(Opcode op, int rd, int rs, int rt, int immediate, int address, int sourceLine, string? targetLabel = null)
    {
        Op = op;
        Rd = rd;
        Rs = rs;
        Rt = rt;
        Immediate = immediate;
        Address = address;
        SourceLine = sourceLine;
        TargetLabel = targetLabel;
        Text = BuildText();
    }

    /// <summary>The operation.</summary>
    public Opcode Op { get; }

    /// <summary>Destination register of R-type instructions.</summary>
    public int Rd { get; }

    /// <summary>First source register (base register for loads and stores).</summary>
    public int Rs { get; }

    /// <summary>Second source register, or the destination of ADDI / LW.</summary>
    public int Rt { get; }

    /// <summary>
    /// Sign-extended immediate. For branches it is the offset in instructions relative to PC+4;
    /// for J it is the absolute target word address.
    /// </summary>
    public int Immediate { get; }

    /// <summary>Byte address of the instruction in instruction memory.</summary>
    public int Address { get; }

    /// <summary>Static instruction index (Address / 4); shown as "I{n}" throughout the UI.</summary>
    public int Index => Address / 4;

    /// <summary>Zero-based source line the instruction was assembled from (-1 if synthetic).</summary>
    public int SourceLine { get; }

    /// <summary>Label used as branch/jump target, if any (for display only).</summary>
    public string? TargetLabel { get; }

    /// <summary>Canonical disassembly, e.g. <c>ADD R3, R1, R2</c>.</summary>
    public string Text { get; }

    /// <summary>A short label such as <c>I4</c>.</summary>
    public string Label => $"I{Index}";

    public InstructionFormat Format => Op switch
    {
        Opcode.ADD or Opcode.SUB or Opcode.AND or Opcode.OR or Opcode.XOR or Opcode.SLT => InstructionFormat.R,
        Opcode.ADDI or Opcode.LW or Opcode.SW or Opcode.BEQ or Opcode.BNE => InstructionFormat.I,
        Opcode.J => InstructionFormat.J,
        _ => InstructionFormat.None,
    };

    public bool IsRType => Format == InstructionFormat.R;
    public bool IsLoad => Op == Opcode.LW;
    public bool IsStore => Op == Opcode.SW;
    public bool IsMemoryAccess => Op is Opcode.LW or Opcode.SW;
    public bool IsBranch => Op is Opcode.BEQ or Opcode.BNE;
    public bool IsJump => Op == Opcode.J;
    public bool IsControl => IsBranch || IsJump;
    public bool IsHalt => Op == Opcode.HALT;

    /// <summary>True when the instruction produces a register result in WB.</summary>
    public bool WritesRegister => DestinationRegister > 0;

    /// <summary>The register written in WB, or -1. Writes to R0 are discarded and reported as -1.</summary>
    public int DestinationRegister
    {
        get
        {
            int r = Op switch
            {
                Opcode.ADD or Opcode.SUB or Opcode.AND or Opcode.OR or Opcode.XOR or Opcode.SLT => Rd,
                Opcode.ADDI or Opcode.LW => Rt,
                _ => -1,
            };
            return r == 0 ? -1 : r;
        }
    }

    /// <summary>True when <see cref="Rs"/> is a source operand.</summary>
    public bool ReadsRs => Op is Opcode.ADD or Opcode.SUB or Opcode.AND or Opcode.OR or Opcode.XOR or Opcode.SLT
        or Opcode.ADDI or Opcode.LW or Opcode.SW or Opcode.BEQ or Opcode.BNE;

    /// <summary>True when <see cref="Rt"/> is a source operand.</summary>
    public bool ReadsRt => Op is Opcode.ADD or Opcode.SUB or Opcode.AND or Opcode.OR or Opcode.XOR or Opcode.SLT
        or Opcode.SW or Opcode.BEQ or Opcode.BNE;

    /// <summary>True for instructions whose ALU result updates the Z/N/C/V flags in WB.</summary>
    public bool SetsFlags => Op is Opcode.ADD or Opcode.SUB or Opcode.AND or Opcode.OR or Opcode.XOR or Opcode.SLT or Opcode.ADDI;

    /// <summary>Source registers actually read (R0 excluded because it never causes a hazard).</summary>
    public IEnumerable<int> SourceRegisters()
    {
        if (ReadsRs && Rs != 0) yield return Rs;
        if (ReadsRt && Rt != 0 && !(ReadsRs && Rt == Rs)) yield return Rt;
    }

    /// <summary>Branch target byte address (PC + 4 + offset·4) or jump target.</summary>
    public int ControlTarget => Op switch
    {
        Opcode.J => Immediate * 4,
        Opcode.BEQ or Opcode.BNE => Address + 4 + Immediate * 4,
        _ => Address + 4,
    };

    /// <summary>Returns the 6-bit opcode field value.</summary>
    public static uint OpcodeBits(Opcode op) => op switch
    {
        Opcode.NOP => 0x00,
        Opcode.ADD => 0x01,
        Opcode.SUB => 0x02,
        Opcode.AND => 0x03,
        Opcode.OR => 0x04,
        Opcode.XOR => 0x05,
        Opcode.SLT => 0x06,
        Opcode.ADDI => 0x08,
        Opcode.LW => 0x23,
        Opcode.SW => 0x2B,
        Opcode.BEQ => 0x0C,
        Opcode.BNE => 0x0D,
        Opcode.J => 0x0E,
        Opcode.HALT => 0x3F,
        _ => 0,
    };

    /// <summary>Encodes the instruction into its 32-bit machine word.</summary>
    public uint Encode()
    {
        uint op = OpcodeBits(Op) << 26;
        return Format switch
        {
            InstructionFormat.R => op | ((uint)Rd << 22) | ((uint)Rs << 18) | ((uint)Rt << 14),
            InstructionFormat.I => op | ((uint)Rt << 22) | ((uint)Rs << 18) | ((uint)Immediate & 0xFFFF),
            InstructionFormat.J => op | ((uint)Immediate & 0x03FF_FFFF),
            _ => op,
        };
    }

    /// <summary>A one-line description of what the opcode does (used in tooltips).</summary>
    public static string Describe(Opcode op) => op switch
    {
        Opcode.ADD => "ADD rd, rs, rt — rd = rs + rt (sets Z N C V)",
        Opcode.SUB => "SUB rd, rs, rt — rd = rs − rt, computed as rs + ~rt + 1 (sets Z N C V)",
        Opcode.AND => "AND rd, rs, rt — bitwise AND (sets Z N, clears C V)",
        Opcode.OR => "OR rd, rs, rt — bitwise OR (sets Z N, clears C V)",
        Opcode.XOR => "XOR rd, rs, rt — bitwise exclusive OR (sets Z N, clears C V)",
        Opcode.SLT => "SLT rd, rs, rt — rd = 1 if rs < rt (signed) else 0; flags come from rs − rt",
        Opcode.ADDI => "ADDI rt, rs, imm — rt = rs + sign-extended 16-bit immediate",
        Opcode.LW => "LW rt, off(rs) — rt = Mem[rs + off] (goes through the L1 data cache)",
        Opcode.SW => "SW rt, off(rs) — Mem[rs + off] = rt (goes through the L1 data cache)",
        Opcode.BEQ => "BEQ rs, rt, label — branch if rs == rt (resolved in EX)",
        Opcode.BNE => "BNE rs, rt, label — branch if rs != rt (resolved in EX)",
        Opcode.J => "J label — unconditional jump (target known in ID, 1 wasted fetch)",
        Opcode.NOP => "NOP — does nothing; useful to fill a load delay slot by hand",
        Opcode.HALT => "HALT — stops fetching; the program ends when HALT reaches WB",
        _ => op.ToString(),
    };

    /// <summary>A multi-line explanation for tooltips over this instruction.</summary>
    public string Explain()
    {
        var lines = new List<string>
        {
            $"{Label}  @ 0x{Address:X4}   {Text}",
            Describe(Op),
            $"Encoding: 0x{Encode():X8}  ({Format}-type)",
        };
        var src = SourceRegisters().Select(r => $"R{r}").ToList();
        if (src.Count > 0) lines.Add("Reads: " + string.Join(", ", src));
        if (WritesRegister) lines.Add($"Writes: R{DestinationRegister} in WB");
        if (IsLoad) lines.Add("A dependent instruction right after a load must stall 1 cycle (load-use) even with forwarding.");
        if (IsBranch) lines.Add($"Target: 0x{ControlTarget:X4}" + (TargetLabel is null ? string.Empty : $" ({TargetLabel})"));
        if (IsJump) lines.Add($"Target: 0x{ControlTarget:X4}" + (TargetLabel is null ? string.Empty : $" ({TargetLabel})"));
        return string.Join(Environment.NewLine, lines);
    }

    public override string ToString() => Text;

    private string BuildText()
    {
        string target = TargetLabel ?? Immediate.ToString();
        return Op switch
        {
            Opcode.ADD or Opcode.SUB or Opcode.AND or Opcode.OR or Opcode.XOR or Opcode.SLT => $"{Op} R{Rd}, R{Rs}, R{Rt}",
            Opcode.ADDI => $"ADDI R{Rt}, R{Rs}, {Immediate}",
            Opcode.LW or Opcode.SW => $"{Op} R{Rt}, {Immediate}(R{Rs})",
            Opcode.BEQ or Opcode.BNE => $"{Op} R{Rs}, R{Rt}, {target}",
            Opcode.J => $"J {target}",
            _ => Op.ToString(),
        };
    }
}
