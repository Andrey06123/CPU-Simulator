namespace CpuSimulator.Core;

/// <summary>Condition flags produced by the ALU.</summary>
[Flags]
public enum StatusFlags
{
    None = 0,

    /// <summary>Zero: the result is 0.</summary>
    Z = 1,

    /// <summary>Negative: bit 31 of the result is 1.</summary>
    N = 2,

    /// <summary>Carry: unsigned carry out of bit 31 (for SUB: 1 means "no borrow").</summary>
    C = 4,

    /// <summary>Overflow: the signed (two's complement) result does not fit in 32 bits.</summary>
    V = 8,
}

/// <summary>Operations the ALU can perform.</summary>
public enum AluOperation
{
    Add,
    Sub,
    And,
    Or,
    Xor,
    Slt,
}

/// <summary>
/// The complete trace of one ALU operation, detailed enough to draw it bit by bit:
/// the operands, the (possibly inverted) second operand, every carry and the resulting flags.
/// </summary>
/// <param name="Operation">The operation performed.</param>
/// <param name="A">First operand.</param>
/// <param name="B">Second operand as supplied.</param>
/// <param name="AdderB">What actually enters the adder: B for ADD, ~B for SUB/SLT, B for logic ops.</param>
/// <param name="CarryIn">Carry into bit 0 (1 for SUB/SLT, which compute A + ~B + 1).</param>
/// <param name="Value">The value the instruction produces.</param>
/// <param name="AdderOutput">The raw adder/logic output (for SLT: A − B).</param>
/// <param name="Flags">Resulting condition flags.</param>
/// <param name="Carries">Bit i = carry INTO bit i (bit 0 = carry-in), bit 32 = carry out of bit 31.</param>
public sealed record AluResult(
    AluOperation Operation,
    int A,
    int B,
    int AdderB,
    int CarryIn,
    int Value,
    int AdderOutput,
    StatusFlags Flags,
    ulong Carries)
{
    /// <summary>True for operations that go through the adder (ADD, SUB, SLT).</summary>
    public bool UsesAdder => Operation is AluOperation.Add or AluOperation.Sub or AluOperation.Slt;

    /// <summary>Carry into bit <paramref name="bit"/> (0–32).</summary>
    public int CarryInto(int bit) => (int)((Carries >> bit) & 1UL);

    /// <summary>The operator symbol for display.</summary>
    public string Symbol => Operation switch
    {
        AluOperation.Add => "+",
        AluOperation.Sub => "−",
        AluOperation.And => "AND",
        AluOperation.Or => "OR",
        AluOperation.Xor => "XOR",
        AluOperation.Slt => "<",
        _ => "?",
    };

    /// <summary>Human readable explanation of how each flag was set.</summary>
    public IReadOnlyList<string> ExplainFlags()
    {
        var list = new List<string>();
        bool z = Flags.HasFlag(StatusFlags.Z), n = Flags.HasFlag(StatusFlags.N);
        bool c = Flags.HasFlag(StatusFlags.C), v = Flags.HasFlag(StatusFlags.V);
        string subject = Operation == AluOperation.Slt ? "A − B" : "the result";
        list.Add($"Z = {(z ? 1 : 0)}: {subject} {(z ? "is" : "is not")} zero.");
        list.Add($"N = {(n ? 1 : 0)}: bit 31 of {subject} is {(n ? 1 : 0)}.");
        if (UsesAdder)
        {
            list.Add($"C = {(c ? 1 : 0)}: carry out of bit 31 is {(c ? 1 : 0)}" +
                     (Operation == AluOperation.Add ? "." : (c ? " (no borrow: A ≥ B unsigned)." : " (borrow: A < B unsigned).")));
            int c31 = CarryInto(31), c32 = CarryInto(32);
            list.Add($"V = {(v ? 1 : 0)}: carry into bit 31 ({c31}) XOR carry out of bit 31 ({c32}) = {c31 ^ c32}" +
                     (v ? " → signed overflow." : " → no signed overflow."));
        }
        else
        {
            list.Add("C = 0, V = 0: logic operations never carry or overflow.");
        }

        if (Operation == AluOperation.Slt)
            list.Add($"SLT result = N XOR V = {(n ? 1 : 0)} XOR {(v ? 1 : 0)} = {Value} (signed A < B is {(Value == 1 ? "true" : "false")}).");
        return list;
    }
}

/// <summary>
/// Combinational 32-bit ALU. Addition is modelled as a ripple-carry adder so every carry can be
/// shown; subtraction is A + ~B + 1, exactly like hardware.
/// </summary>
public static class Alu
{
    /// <summary>Executes <paramref name="op"/> on <paramref name="a"/> and <paramref name="b"/>.</summary>
    public static AluResult Execute(AluOperation op, int a, int b)
    {
        switch (op)
        {
            case AluOperation.Add:
                return Adder(op, a, b, b, 0);
            case AluOperation.Sub:
                return Adder(op, a, b, ~b, 1);
            case AluOperation.Slt:
                return Adder(op, a, b, ~b, 1);
            default:
                int value = op switch
                {
                    AluOperation.And => a & b,
                    AluOperation.Or => a | b,
                    AluOperation.Xor => a ^ b,
                    _ => 0,
                };
                var flags = StatusFlags.None;
                if (value == 0) flags |= StatusFlags.Z;
                if (value < 0) flags |= StatusFlags.N;
                return new AluResult(op, a, b, b, 0, value, value, flags, 0UL);
        }
    }

    /// <summary>Maps an opcode to the ALU operation it uses in EX.</summary>
    public static AluOperation ForOpcode(Opcode op) => op switch
    {
        Opcode.SUB or Opcode.BEQ or Opcode.BNE => AluOperation.Sub,
        Opcode.AND => AluOperation.And,
        Opcode.OR => AluOperation.Or,
        Opcode.XOR => AluOperation.Xor,
        Opcode.SLT => AluOperation.Slt,
        _ => AluOperation.Add,
    };

    private static AluResult Adder(AluOperation op, int a, int b, int adderB, int carryIn)
    {
        uint ua = (uint)a, ub = (uint)adderB;
        ulong carries = (ulong)carryIn;
        uint carry = (uint)carryIn;
        uint sum = 0;
        for (int i = 0; i < 32; i++)
        {
            uint ai = (ua >> i) & 1, bi = (ub >> i) & 1;
            uint s = ai ^ bi ^ carry;
            carry = (ai & bi) | (ai & carry) | (bi & carry);
            sum |= s << i;
            carries |= (ulong)carry << (i + 1);
        }

        int raw = (int)sum;
        var flags = StatusFlags.None;
        if (raw == 0) flags |= StatusFlags.Z;
        if (raw < 0) flags |= StatusFlags.N;
        if (carry == 1) flags |= StatusFlags.C;
        uint c31 = (uint)((carries >> 31) & 1);
        if ((c31 ^ carry) == 1) flags |= StatusFlags.V;

        int value = raw;
        if (op == AluOperation.Slt)
        {
            bool less = flags.HasFlag(StatusFlags.N) ^ flags.HasFlag(StatusFlags.V);
            value = less ? 1 : 0;
        }

        return new AluResult(op, a, b, adderB, carryIn, value, raw, flags, carries);
    }
}
