namespace CpuSimulator.Core;

/// <summary>A data hazard that forces the instruction in ID to stall for this cycle.</summary>
/// <param name="Kind"><see cref="HazardKind.LoadUse"/> or <see cref="HazardKind.DataRaw"/>.</param>
/// <param name="Register">The register carrying the dependency.</param>
/// <param name="Producer">The older instruction that has not produced the value yet.</param>
/// <param name="ProducerStage">Stage the producer is in during this cycle.</param>
public sealed record StallDecision(HazardKind Kind, int Register, PipelineEntry Producer, PipelineStage ProducerStage);

/// <summary>
/// Hazard detection unit: decides in ID whether the instruction there may proceed to EX.
/// </summary>
/// <remarks>
/// <para><b>With forwarding</b> the only data hazard that still needs a stall is the
/// <i>load-use</i> hazard: when the instruction in EX (latch ID/EX) is a load whose destination
/// is a source of the instruction in ID. The loaded value only exists at the end of MEM, one
/// cycle too late for the dependent instruction's EX, so one bubble is inserted and the value is
/// then forwarded MEM/WB → EX.</para>
/// <para><b>Without forwarding</b> a dependent instruction must wait in ID until its producer
/// reaches WB, because the register file is written in the first half of the cycle and read in
/// the second half. So ID stalls while the producer is in EX (ID/EX) or MEM (EX/MEM): two bubbles
/// for back-to-back dependencies, one bubble at distance two.</para>
/// <para>Control and structural hazards are handled by the <see cref="Cpu"/> because they depend on
/// the branch policy and memory-port configuration rather than on register numbers.</para>
/// </remarks>
public static class HazardDetectionUnit
{
    /// <summary>
    /// Checks the instruction in ID against the older instructions in EX and MEM.
    /// Returns null when it may proceed.
    /// </summary>
    /// <param name="consumer">The instruction being decoded.</param>
    /// <param name="inEx">Content of the ID/EX latch (instruction in EX this cycle).</param>
    /// <param name="inMem">Content of the EX/MEM latch (instruction in MEM this cycle).</param>
    /// <param name="forwarding">Whether the forwarding unit is enabled.</param>
    public static StallDecision? Check(Instruction consumer, PipelineEntry? inEx, PipelineEntry? inMem, bool forwarding)
    {
        var sources = consumer.SourceRegisters().ToList();
        if (sources.Count == 0) return null;

        if (Pipeline.Real(inEx) && inEx!.Instruction.WritesRegister)
        {
            int dest = inEx.Instruction.DestinationRegister;
            if (sources.Contains(dest))
            {
                if (inEx.Instruction.IsLoad)
                    return new StallDecision(HazardKind.LoadUse, dest, inEx, PipelineStage.EX);
                if (!forwarding)
                    return new StallDecision(HazardKind.DataRaw, dest, inEx, PipelineStage.EX);
            }
        }

        if (!forwarding && Pipeline.Real(inMem) && inMem!.Instruction.WritesRegister)
        {
            int dest = inMem.Instruction.DestinationRegister;
            if (sources.Contains(dest))
                return new StallDecision(inMem.Instruction.IsLoad ? HazardKind.LoadUse : HazardKind.DataRaw, dest, inMem, PipelineStage.MEM);
        }

        return null;
    }

    /// <summary>
    /// Structural hazard with a single shared memory port: IF cannot fetch while the instruction
    /// in MEM is a load or store.
    /// </summary>
    public static bool MemoryPortConflict(PipelineEntry? inMem, bool singleMemoryPort) =>
        singleMemoryPort && Pipeline.Real(inMem) && inMem!.Instruction.IsMemoryAccess;
}
