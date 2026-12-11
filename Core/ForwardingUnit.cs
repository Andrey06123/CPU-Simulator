namespace CpuSimulator.Core;

/// <summary>Result of the forwarding unit for one operand.</summary>
/// <param name="Source">Where the value comes from.</param>
/// <param name="Value">The forwarded value (undefined when <paramref name="Source"/> is None).</param>
/// <param name="Producer">The producing instruction, when forwarded.</param>
public readonly record struct ForwardDecision(ForwardSource Source, int Value, PipelineEntry? Producer);

/// <summary>
/// Forwarding (bypassing) unit: selects the ALU operand multiplexer inputs in EX.
/// </summary>
/// <remarks>
/// <para>For each source register of the instruction in EX it checks, in priority order:</para>
/// <list type="number">
/// <item><b>EX/MEM</b> — the instruction one ahead (now in MEM) writes the register: forward its
/// ALU result. This has priority because it is the most recent value.</item>
/// <item><b>MEM/WB</b> — the instruction two ahead (now in WB) writes the register: forward the
/// value it is writing back (an ALU result or a loaded word).</item>
/// </list>
/// <para>R0 is never forwarded. A load in EX/MEM is never a forwarding source because its value
/// does not exist yet; the <see cref="HazardDetectionUnit"/> prevents that case with a load-use stall.</para>
/// </remarks>
public static class ForwardingUnit
{
    /// <summary>Resolves the value of <paramref name="register"/> for the instruction in EX.</summary>
    /// <param name="register">Source register number.</param>
    /// <param name="exMem">EX/MEM latch at the start of the cycle.</param>
    /// <param name="memWb">MEM/WB latch at the start of the cycle.</param>
    public static ForwardDecision Resolve(int register, PipelineEntry? exMem, PipelineEntry? memWb)
    {
        if (register == 0) return default;

        if (Pipeline.Real(exMem) && exMem!.Instruction.DestinationRegister == register)
        {
            // The newest producer wins. A load here cannot supply its value yet (load-use stall).
            return exMem.Instruction.IsLoad ? default : new ForwardDecision(ForwardSource.ExMem, exMem.AluResult, exMem);
        }

        if (Pipeline.Real(memWb) && memWb!.Instruction.DestinationRegister == register)
            return new ForwardDecision(ForwardSource.MemWb, memWb.WriteValue, memWb);

        return default;
    }

    /// <summary>Display name of a forwarding source.</summary>
    public static string Name(ForwardSource source) => source switch
    {
        ForwardSource.ExMem => "EX/MEM",
        ForwardSource.MemWb => "MEM/WB",
        _ => "register file",
    };
}
