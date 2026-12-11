using System.Globalization;
using System.Text.RegularExpressions;

namespace CpuSimulator.Core;

/// <summary>An error found while assembling, tied to a zero-based source line.</summary>
public sealed record AssemblerError(int Line, string Message)
{
    public override string ToString() => $"Line {Line + 1}: {Message}";
}

/// <summary>The output of the <see cref="Assembler"/>: instructions, initial data and symbols.</summary>
public sealed class AssembledProgram
{
    private readonly Dictionary<int, Instruction> _byLine;
    private readonly byte[] _dataImage;

    internal AssembledProgram(
        string source,
        IReadOnlyList<Instruction> instructions,
        IReadOnlyList<AssemblerError> errors,
        IReadOnlyDictionary<string, int> codeLabels,
        IReadOnlyDictionary<string, int> dataLabels,
        IReadOnlyDictionary<string, int> constants,
        byte[] dataImage,
        int dataSize)
    {
        Source = source;
        Instructions = instructions;
        Errors = errors;
        CodeLabels = codeLabels;
        DataLabels = dataLabels;
        Constants = constants;
        _dataImage = dataImage;
        DataSize = dataSize;
        _byLine = instructions.Where(i => i.SourceLine >= 0).ToDictionary(i => i.SourceLine);
    }

    /// <summary>The assembly source this program was built from.</summary>
    public string Source { get; }

    /// <summary>Instructions in program order; instruction i lives at byte address 4·i.</summary>
    public IReadOnlyList<Instruction> Instructions { get; }

    /// <summary>Assembly errors; the program can only be loaded when this is empty.</summary>
    public IReadOnlyList<AssemblerError> Errors { get; }

    /// <summary>True when there are no errors.</summary>
    public bool Success => Errors.Count == 0;

    /// <summary>Labels in the .text section mapped to byte addresses.</summary>
    public IReadOnlyDictionary<string, int> CodeLabels { get; }

    /// <summary>Labels in the .data section mapped to data-memory byte addresses.</summary>
    public IReadOnlyDictionary<string, int> DataLabels { get; }

    /// <summary>Constants defined with <c>.equ</c>.</summary>
    public IReadOnlyDictionary<string, int> Constants { get; }

    /// <summary>Bytes of data memory used by the .data section.</summary>
    public int DataSize { get; }

    /// <summary>Returns the instruction at byte address <paramref name="pc"/>, or null when outside the program.</summary>
    public Instruction? InstructionAt(int pc)
    {
        if (pc < 0 || pc % 4 != 0) return null;
        int index = pc / 4;
        return index < Instructions.Count ? Instructions[index] : null;
    }

    /// <summary>Returns the instruction assembled from source line <paramref name="line"/>, if any.</summary>
    public Instruction? InstructionForLine(int line) => _byLine.TryGetValue(line, out var i) ? i : null;

    /// <summary>The data label at exactly <paramref name="address"/>, if any.</summary>
    public string? DataLabelAt(int address) =>
        DataLabels.FirstOrDefault(kv => kv.Value == address).Key;

    /// <summary>Copies the initial .data image into <paramref name="memory"/>.</summary>
    public void InitializeMemory(Memory memory)
    {
        int length = Math.Min(_dataImage.Length, memory.Size);
        memory.WriteBlock(0, _dataImage.AsSpan(0, length));
    }
}

/// <summary>
/// Two-pass assembler for the simulator's MIPS-like assembly language.
/// </summary>
/// <remarks>
/// <para>Syntax summary:</para>
/// <list type="bullet">
/// <item>Comments start with <c>#</c>, <c>;</c> or <c>//</c>.</item>
/// <item>Labels: <c>name:</c> (optionally followed by an instruction on the same line).</item>
/// <item>Sections: <c>.text</c> (default) and <c>.data</c>; data starts at address 0.</item>
/// <item>Directives: <c>.word a, b, ...</c>, <c>.space n</c>, <c>.equ NAME, value</c>.</item>
/// <item>Registers: <c>R0</c>–<c>R15</c> (also <c>$0</c>–<c>$15</c>, <c>zero</c>).</item>
/// <item>Numbers: decimal, <c>0x</c> hex, <c>0b</c> binary; symbols may carry <c>+n</c>/<c>-n</c>.</item>
/// <item>Pseudo-instructions: <c>MOV rd, rs</c>, <c>LI rd, imm</c>, <c>B label</c>.</item>
/// </list>
/// <para>
/// Pass 1 assigns addresses to every label and lays out the data section; pass 2 parses the
/// operands now that every symbol is known, so forward references work.
/// </para>
/// </remarks>
public static class Assembler
{
    /// <summary>Maximum number of instructions (size of instruction memory / 4).</summary>
    public const int MaxInstructions = 1024;

    private static readonly Regex LabelRegex = new(@"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*:", RegexOptions.Compiled);
    private static readonly Regex MemOperandRegex = new(@"^(.*)\(\s*([^)]+?)\s*\)\s*$", RegexOptions.Compiled);
    private static readonly Regex SymbolExprRegex = new(@"^([A-Za-z_][A-Za-z0-9_]*)\s*(?:([+-])\s*(.+))?$", RegexOptions.Compiled);
    private static readonly Regex IdentifierRegex = new(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    /// <summary>Every mnemonic the assembler accepts, including pseudo-instructions.</summary>
    public static readonly IReadOnlyList<string> Mnemonics = new[]
    {
        "ADD", "SUB", "AND", "OR", "XOR", "SLT", "ADDI", "LW", "SW", "BEQ", "BNE", "J", "NOP", "HALT", "MOV", "LI", "B",
    };

    private enum Section
    {
        Text,
        Data,
    }

    private sealed record PendingInstruction(int Line, string Mnemonic, string Operands, int Address);

    /// <summary>Assembles <paramref name="source"/>. Never throws; problems are reported in <see cref="AssembledProgram.Errors"/>.</summary>
    public static AssembledProgram Assemble(string source, int dataMemorySize = Memory.DefaultSize)
    {
        var errors = new List<AssemblerError>();
        var codeLabels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var dataLabels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var constants = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<PendingInstruction>();
        var pendingWords = new List<(int Line, int Address, string Expr)>();
        var data = new byte[dataMemorySize];

        string[] lines = source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var section = Section.Text;
        int textPtr = 0, dataPtr = 0;

        // ---------------- Pass 1: layout and symbols ----------------
        for (int lineNo = 0; lineNo < lines.Length; lineNo++)
        {
            string text = StripComment(lines[lineNo]).Trim();
            if (text.Length == 0) continue;

            var labels = new List<string>();
            Match m;
            while ((m = LabelRegex.Match(text)).Success)
            {
                labels.Add(m.Groups[1].Value);
                text = text[m.Length..].Trim();
            }

            string head = text.Length == 0 ? string.Empty : text.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0];
            string rest = text.Length > head.Length ? text[head.Length..].Trim() : string.Empty;
            bool isDirective = head.StartsWith('.');
            string directive = head.ToLowerInvariant();

            // Switch sections before binding labels so "label: .data" is not ambiguous.
            if (directive == ".text") { section = Section.Text; BindLabels(); continue; }
            if (directive == ".data") { section = Section.Data; BindLabels(); continue; }
            if (section == Section.Data && directive == ".word") dataPtr = Align4(dataPtr);

            BindLabels();
            if (text.Length == 0) continue;

            if (isDirective)
            {
                switch (directive)
                {
                    case ".word":
                        if (section != Section.Data) { errors.Add(new(lineNo, ".word is only allowed in the .data section.")); break; }
                        foreach (string expr in SplitOperands(rest))
                        {
                            if (expr.Length == 0) { errors.Add(new(lineNo, "Empty value in .word list.")); continue; }
                            if (dataPtr + 4 > dataMemorySize) { errors.Add(new(lineNo, $"Data section exceeds data memory ({dataMemorySize} bytes).")); break; }
                            pendingWords.Add((lineNo, dataPtr, expr));
                            dataPtr += 4;
                        }

                        if (rest.Length == 0) errors.Add(new(lineNo, ".word needs at least one value."));
                        break;

                    case ".space":
                        if (section != Section.Data) { errors.Add(new(lineNo, ".space is only allowed in the .data section.")); break; }
                        if (!TryEvaluate(rest, constants, null, null, out int bytes, out string? spaceError))
                            errors.Add(new(lineNo, spaceError ?? "Invalid .space size."));
                        else if (bytes < 0)
                            errors.Add(new(lineNo, ".space size cannot be negative."));
                        else if (dataPtr + bytes > dataMemorySize)
                            errors.Add(new(lineNo, $"Data section exceeds data memory ({dataMemorySize} bytes)."));
                        else
                            dataPtr += bytes;
                        break;

                    case ".equ":
                    case ".eqv":
                    case ".set":
                        {
                            var parts = rest.Split(new[] { ',', ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                            if (parts.Length != 2 || !IdentifierRegex.IsMatch(parts[0]))
                            {
                                errors.Add(new(lineNo, $"{directive} expects: {directive} NAME, value"));
                                break;
                            }

                            if (!TryEvaluate(parts[1], constants, dataLabels, null, out int value, out string? eqError))
                                errors.Add(new(lineNo, eqError ?? "Invalid constant value."));
                            else if (!constants.TryAdd(parts[0], value))
                                errors.Add(new(lineNo, $"Constant '{parts[0]}' is already defined."));
                            break;
                        }

                    default:
                        errors.Add(new(lineNo, $"Unknown directive '{head}'. Supported: .text .data .word .space .equ"));
                        break;
                }

                continue;
            }

            if (section == Section.Data)
            {
                errors.Add(new(lineNo, $"Instruction '{head}' found in the .data section (add .text before code)."));
                continue;
            }

            if (pending.Count >= MaxInstructions)
            {
                errors.Add(new(lineNo, $"Program exceeds instruction memory ({MaxInstructions} instructions)."));
                continue;
            }

            pending.Add(new PendingInstruction(lineNo, head.ToUpperInvariant(), rest, textPtr));
            textPtr += 4;

            void BindLabels()
            {
                foreach (string label in labels)
                {
                    if (codeLabels.ContainsKey(label) || dataLabels.ContainsKey(label) || constants.ContainsKey(label))
                        errors.Add(new(lineNo, $"Label '{label}' is defined more than once."));
                    else if (Mnemonics.Contains(label.ToUpperInvariant()))
                        errors.Add(new(lineNo, $"'{label}' is an instruction name and cannot be used as a label."));
                    else if (section == Section.Text)
                        codeLabels[label] = textPtr;
                    else
                        dataLabels[label] = dataPtr;
                }

                labels.Clear();
            }
        }

        // ---------------- Pass 2: data values and instruction operands ----------------
        foreach (var (line, address, expr) in pendingWords)
        {
            if (TryEvaluate(expr, constants, dataLabels, codeLabels, out int value, out string? error))
                BitConverter.TryWriteBytes(data.AsSpan(address, 4), value);
            else
                errors.Add(new(line, error ?? $"Invalid value '{expr}'."));
        }

        var instructions = new List<Instruction>(pending.Count);
        foreach (var p in pending)
        {
            var instruction = ParseInstruction(p, constants, dataLabels, codeLabels, errors);
            instructions.Add(instruction ?? new Instruction(Opcode.NOP, 0, 0, 0, 0, p.Address, p.Line));
        }

        errors.Sort((a, b) => a.Line.CompareTo(b.Line));
        return new AssembledProgram(source, instructions, errors, codeLabels, dataLabels, constants, data, dataPtr);
    }

    private static Instruction? ParseInstruction(
        PendingInstruction p,
        Dictionary<string, int> constants,
        Dictionary<string, int> dataLabels,
        Dictionary<string, int> codeLabels,
        List<AssemblerError> errors)
    {
        var ops = SplitOperands(p.Operands);
        string mnemonic = p.Mnemonic;

        bool Fail(string message)
        {
            errors.Add(new AssemblerError(p.Line, message));
            return false;
        }

        bool Expect(int count, string usage)
        {
            if (ops.Count == count && ops.All(o => o.Length > 0)) return true;
            return Fail($"{mnemonic} expects {count} operand{(count == 1 ? string.Empty : "s")}: {usage}");
        }

        bool Reg(string text, out int reg)
        {
            if (TryParseRegister(text, out reg)) return true;
            return Fail($"'{text}' is not a register (use R0–R15).");
        }

        bool Imm16(string text, out int value)
        {
            if (!TryEvaluate(text, constants, dataLabels, codeLabels, out value, out string? error))
                return Fail(error ?? $"Invalid immediate '{text}'.");
            if (value < short.MinValue || value > short.MaxValue)
                return Fail($"Immediate {value} does not fit in 16 signed bits (−32768…32767).");
            return true;
        }

        switch (mnemonic)
        {
            case "ADD":
            case "SUB":
            case "AND":
            case "OR":
            case "XOR":
            case "SLT":
                {
                    if (!Expect(3, $"{mnemonic} rd, rs, rt")) return null;
                    if (!Reg(ops[0], out int rd) | !Reg(ops[1], out int rs) | !Reg(ops[2], out int rt)) return null;
                    return new Instruction(Enum.Parse<Opcode>(mnemonic), rd, rs, rt, 0, p.Address, p.Line);
                }

            case "ADDI":
                {
                    if (!Expect(3, "ADDI rt, rs, imm")) return null;
                    if (!Reg(ops[0], out int rt) | !Reg(ops[1], out int rs)) return null;
                    if (!Imm16(ops[2], out int imm)) return null;
                    return new Instruction(Opcode.ADDI, 0, rs, rt, imm, p.Address, p.Line);
                }

            case "LI":
                {
                    if (!Expect(2, "LI rd, imm")) return null;
                    if (!Reg(ops[0], out int rt) || !Imm16(ops[1], out int imm)) return null;
                    return new Instruction(Opcode.ADDI, 0, 0, rt, imm, p.Address, p.Line);
                }

            case "MOV":
                {
                    if (!Expect(2, "MOV rd, rs")) return null;
                    if (!Reg(ops[0], out int rd) | !Reg(ops[1], out int rs)) return null;
                    return new Instruction(Opcode.ADD, rd, rs, 0, 0, p.Address, p.Line);
                }

            case "LW":
            case "SW":
                {
                    if (!Expect(2, $"{mnemonic} rt, offset(rs)")) return null;
                    if (!Reg(ops[0], out int rt)) return null;
                    string offsetText = ops[1];
                    int baseReg = 0;
                    var mm = MemOperandRegex.Match(ops[1]);
                    if (mm.Success)
                    {
                        offsetText = mm.Groups[1].Value.Trim();
                        if (!Reg(mm.Groups[2].Value, out baseReg)) return null;
                    }

                    int offset = 0;
                    if (offsetText.Length > 0 && !Imm16(offsetText, out offset)) return null;
                    return new Instruction(Enum.Parse<Opcode>(mnemonic), 0, baseReg, rt, offset, p.Address, p.Line);
                }

            case "BEQ":
            case "BNE":
                {
                    if (!Expect(3, $"{mnemonic} rs, rt, label")) return null;
                    if (!Reg(ops[0], out int rs) | !Reg(ops[1], out int rt)) return null;
                    if (!BranchOffset(ops[2], out int offset, out string? label)) return null;
                    return new Instruction(Enum.Parse<Opcode>(mnemonic), 0, rs, rt, offset, p.Address, p.Line, label);
                }

            case "B":
                {
                    if (!Expect(1, "B label")) return null;
                    if (!BranchOffset(ops[0], out int offset, out string? label)) return null;
                    return new Instruction(Opcode.BEQ, 0, 0, 0, offset, p.Address, p.Line, label);
                }

            case "J":
                {
                    if (!Expect(1, "J label")) return null;
                    string target = ops[0];
                    int address;
                    string? label = null;
                    if (codeLabels.TryGetValue(target, out int labelAddress))
                    {
                        address = labelAddress;
                        label = target;
                    }
                    else if (!TryEvaluate(target, constants, null, codeLabels, out address, out string? error))
                    {
                        Fail(error ?? $"Unknown jump target '{target}'.");
                        return null;
                    }

                    if (address % 4 != 0 || address < 0) { Fail($"Jump target 0x{address:X} must be a non-negative multiple of 4."); return null; }
                    return new Instruction(Opcode.J, 0, 0, 0, address / 4, p.Address, p.Line, label);
                }

            case "NOP":
            case "HALT":
                if (ops.Count != 0) { Fail($"{mnemonic} takes no operands."); return null; }
                return new Instruction(Enum.Parse<Opcode>(mnemonic), 0, 0, 0, 0, p.Address, p.Line);

            default:
                Fail($"Unknown instruction '{mnemonic}'.");
                return null;
        }

        bool BranchOffset(string target, out int offset, out string? label)
        {
            label = null;
            offset = 0;
            if (codeLabels.TryGetValue(target, out int address))
            {
                label = target;
                offset = (address - (p.Address + 4)) / 4;
                return true;
            }

            if (IdentifierRegex.IsMatch(target) && !constants.ContainsKey(target))
                return Fail($"Unknown label '{target}'.");

            // A numeric operand is an offset in instructions relative to PC + 4.
            if (!TryEvaluate(target, constants, null, null, out offset, out string? error))
                return Fail(error ?? $"Invalid branch target '{target}'.");
            if (offset < short.MinValue || offset > short.MaxValue)
                return Fail("Branch offset out of range.");
            return true;
        }
    }

    /// <summary>Parses <c>R0</c>–<c>R15</c>, <c>$0</c>–<c>$15</c> or <c>zero</c>.</summary>
    public static bool TryParseRegister(string text, out int register)
    {
        register = -1;
        text = text.Trim();
        if (text.Equals("zero", StringComparison.OrdinalIgnoreCase)) { register = 0; return true; }
        if (text.Length < 2 || (text[0] != 'R' && text[0] != 'r' && text[0] != '$')) return false;
        if (!int.TryParse(text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return false;
        if (n < 0 || n >= RegisterFile.Count) return false;
        register = n;
        return true;
    }

    /// <summary>Parses a decimal, 0x-hex or 0b-binary literal (with optional sign).</summary>
    public static bool TryParseNumber(string text, out int value)
    {
        value = 0;
        text = text.Trim().Replace("_", string.Empty);
        if (text.Length == 0) return false;
        bool negative = false;
        if (text[0] is '-' or '+')
        {
            negative = text[0] == '-';
            text = text[1..].TrimStart();
        }

        long result;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!long.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out result)) return false;
        }
        else if (text.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
        {
            if (text.Length == 2 || text.Length > 34) return false;
            result = 0;
            foreach (char c in text.AsSpan(2))
            {
                if (c is not ('0' or '1')) return false;
                result = (result << 1) | (long)(c - '0');
            }
        }
        else if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out result))
        {
            return false;
        }

        if (negative) result = -result;
        if (result < int.MinValue || result > uint.MaxValue) return false;
        value = unchecked((int)result);
        return true;
    }

    private static bool TryEvaluate(
        string text,
        Dictionary<string, int>? constants,
        Dictionary<string, int>? dataLabels,
        Dictionary<string, int>? codeLabels,
        out int value,
        out string? error)
    {
        error = null;
        text = text.Trim();
        if (TryParseNumber(text, out value)) return true;

        var m = SymbolExprRegex.Match(text);
        if (!m.Success)
        {
            error = $"Invalid number or symbol '{text}'.";
            return false;
        }

        string name = m.Groups[1].Value;
        if (constants != null && constants.TryGetValue(name, out value)) { }
        else if (dataLabels != null && dataLabels.TryGetValue(name, out value)) { }
        else if (codeLabels != null && codeLabels.TryGetValue(name, out value)) { }
        else
        {
            error = $"Unknown symbol '{name}'.";
            return false;
        }

        if (m.Groups[2].Success)
        {
            if (!TryParseNumber(m.Groups[3].Value, out int delta))
            {
                error = $"Invalid offset '{m.Groups[3].Value}' after '{name}'.";
                return false;
            }

            value = m.Groups[2].Value == "+" ? value + delta : value - delta;
        }

        return true;
    }

    private static List<string> SplitOperands(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<string>();
        return text.Split(',').Select(s => s.Trim()).ToList();
    }

    private static string StripComment(string line)
    {
        int cut = line.Length;
        int hash = line.IndexOf('#');
        int semi = line.IndexOf(';');
        int slash = line.IndexOf("//", StringComparison.Ordinal);
        if (hash >= 0) cut = Math.Min(cut, hash);
        if (semi >= 0) cut = Math.Min(cut, semi);
        if (slash >= 0) cut = Math.Min(cut, slash);
        return line[..cut];
    }

    private static int Align4(int value) => (value + 3) & ~3;
}
