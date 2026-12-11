namespace CpuSimulator.Core;

/// <summary>The five pipeline stages.</summary>
public enum PipelineStage
{
    IF = 0,
    ID = 1,
    EX = 2,
    MEM = 3,
    WB = 4,
}

/// <summary>
/// One instruction in flight, carried from latch to latch. It accumulates the values each stage
/// produces (register operands in ID, ALU result in EX, loaded value in MEM).
/// </summary>
/// <remarks>
/// Entries are treated as immutable once they are stored in a pipeline latch: every stage works
/// on a <see cref="Copy"/>. This lets <see cref="CpuState.DeepClone"/> share entries between
/// snapshots safely, which keeps step-back cheap.
/// </remarks>
public sealed class PipelineEntry
{
    private PipelineEntry(long seqId, Instruction instruction, bool isBubble, string? bubbleReason)
    {
        SeqId = seqId;
        Instruction = instruction;
        IsBubble = isBubble;
        BubbleReason = bubbleReason;
    }

    private static readonly Instruction BubbleInstruction = new(Opcode.NOP, 0, 0, 0, 0, -4, -1);

    /// <summary>Dynamic sequence number in fetch order (-1 for bubbles).</summary>
    public long SeqId { get; }

    /// <summary>The static instruction (a NOP for bubbles).</summary>
    public Instruction Instruction { get; }

    /// <summary>True for a bubble inserted by a stall or flush.</summary>
    public bool IsBubble { get; }

    /// <summary>Why the bubble exists (stall/flush description).</summary>
    public string? BubbleReason { get; }

    /// <summary>Set in ID when the branch was predicted taken (predict-taken policy).</summary>
    public bool PredictedTaken { get; internal set; }

    /// <summary>Value of Rs read from the register file in ID.</summary>
    public int RsValue { get; internal set; }

    /// <summary>Value of Rt read from the register file in ID.</summary>
    public int RtValue { get; internal set; }

    /// <summary>ALU input A after forwarding.</summary>
    public int OperandA { get; internal set; }

    /// <summary>ALU input B (register operand) after forwarding.</summary>
    public int OperandB { get; internal set; }

    /// <summary>Where operand A came from in EX.</summary>
    public ForwardSource ForwardA { get; internal set; }

    /// <summary>Where operand B came from in EX.</summary>
    public ForwardSource ForwardB { get; internal set; }

    /// <summary>ALU output (result or effective address).</summary>
    public int AluResult { get; internal set; }

    /// <summary>Flags computed in EX (committed in WB when <see cref="FlagsValid"/>).</summary>
    public StatusFlags Flags { get; internal set; }

    public bool FlagsValid { get; internal set; }

    /// <summary>Branch outcome computed in EX.</summary>
    public bool BranchTaken { get; internal set; }

    /// <summary>Data to store (SW).</summary>
    public int StoreValue { get; internal set; }

    /// <summary>Value read from memory (LW).</summary>
    public int MemoryValue { get; internal set; }

    /// <summary>Value written to the destination register in WB.</summary>
    public int WriteValue { get; internal set; }

    /// <summary>True when the entry holds a real instruction (not a bubble).</summary>
    public bool IsReal => !IsBubble;

    /// <summary>Creates the entry for a freshly fetched instruction.</summary>
    public static PipelineEntry Fetch(long seqId, Instruction instruction) => new(seqId, instruction, false, null);

    /// <summary>Creates a bubble.</summary>
    public static PipelineEntry Bubble(string reason) => new(-1, BubbleInstruction, true, reason);

    /// <summary>Returns a copy that a stage may modify.</summary>
    public PipelineEntry Copy() => (PipelineEntry)MemberwiseClone();

    public override string ToString() => IsBubble ? $"bubble ({BubbleReason})" : $"#{SeqId} {Instruction.Label} {Instruction.Text}";
}

/// <summary>
/// The four pipeline registers (latches) between the stages, plus the instruction currently
/// held in IF while the front of the pipeline is stalled.
/// </summary>
/// <remarks>
/// A latch value of <c>null</c> means "empty" (e.g. while the pipeline fills); a
/// <see cref="PipelineEntry.IsBubble"/> entry means a bubble was inserted on purpose.
/// </remarks>
public sealed class Pipeline
{
    /// <summary>IF/ID: the fetched instruction waiting to be decoded.</summary>
    public PipelineEntry? IfId { get; internal set; }

    /// <summary>ID/EX: decoded instruction with its register operands.</summary>
    public PipelineEntry? IdEx { get; internal set; }

    /// <summary>EX/MEM: ALU result / effective address and store data.</summary>
    public PipelineEntry? ExMem { get; internal set; }

    /// <summary>MEM/WB: the value to be written back.</summary>
    public PipelineEntry? MemWb { get; internal set; }

    /// <summary>The instruction sitting in IF while the pipeline front is stalled (keeps its sequence number).</summary>
    public PipelineEntry? FetchHold { get; internal set; }

    /// <summary>True when no latch holds a real instruction.</summary>
    public bool IsDrained =>
        !Real(IfId) && !Real(IdEx) && !Real(ExMem) && !Real(MemWb) && FetchHold is null;

    /// <summary>The entry that entered the given stage this cycle's latch (IF/ID feeds ID, etc.).</summary>
    public PipelineEntry? EntryFeeding(PipelineStage stage) => stage switch
    {
        PipelineStage.ID => IfId,
        PipelineStage.EX => IdEx,
        PipelineStage.MEM => ExMem,
        PipelineStage.WB => MemWb,
        _ => null,
    };

    /// <summary>Shallow copy; safe because entries are immutable once latched.</summary>
    public Pipeline Clone() => (Pipeline)MemberwiseClone();

    internal static bool Real(PipelineEntry? e) => e is { IsBubble: false };
}

/// <summary>What occupied one stage during one cycle (for diagrams, tooltips and the datapath).</summary>
/// <param name="Stage">The stage.</param>
/// <param name="SeqId">Dynamic instruction number, or -1 for a bubble / empty stage.</param>
/// <param name="Instruction">The instruction, or null when empty or a bubble.</param>
/// <param name="IsBubble">True when a bubble occupied the stage.</param>
/// <param name="Stalled">True when the instruction could not advance this cycle.</param>
/// <param name="Flushed">True when the instruction was squashed at the end of this cycle.</param>
/// <param name="Note">Explanation of what the stage did and why.</param>
public sealed record StageSlot(
    PipelineStage Stage,
    long SeqId,
    Instruction? Instruction,
    bool IsBubble,
    bool Stalled,
    bool Flushed,
    string Note)
{
    /// <summary>True when the stage held nothing at all.</summary>
    public bool IsEmpty => Instruction is null && !IsBubble;
}

/// <summary>Kinds of pipeline hazards.</summary>
public enum HazardKind
{
    /// <summary>Read-after-write data dependency.</summary>
    DataRaw,

    /// <summary>An instruction needs a loaded value one cycle after the load.</summary>
    LoadUse,

    /// <summary>Branch / jump changes the instruction stream.</summary>
    Control,

    /// <summary>Two stages need the single memory port in the same cycle.</summary>
    Structural,
}

/// <summary>How a hazard was resolved.</summary>
public enum HazardResolution
{
    Stall,
    Forward,
    Flush,
}

/// <summary>Source of a forwarded operand.</summary>
public enum ForwardSource
{
    /// <summary>No forwarding: value comes from the register file read in ID.</summary>
    None,

    /// <summary>From the EX/MEM latch (producer one instruction ahead).</summary>
    ExMem,

    /// <summary>From the MEM/WB latch (producer two instructions ahead).</summary>
    MemWb,
}

/// <summary>A detected hazard, raised through <see cref="Cpu.HazardDetected"/>.</summary>
public sealed record HazardEvent(
    long Cycle,
    HazardKind Kind,
    HazardResolution Resolution,
    int Register,
    Instruction? Producer,
    long ProducerSeq,
    Instruction? Consumer,
    long ConsumerSeq,
    int PenaltyCycles,
    string Message);

/// <summary>An operand bypassed in EX; drawn as an arrow in the pipeline diagram.</summary>
public sealed record ForwardingEvent(
    long Cycle,
    int Register,
    ForwardSource Source,
    char Operand,
    long ProducerSeq,
    long ConsumerSeq,
    int Value);

/// <summary>A fetched dynamic instruction: one row of the pipeline diagram.</summary>
public sealed record DynamicInstruction(long SeqId, Instruction Instruction, long FetchCycle);

/// <summary>Everything that happened during one clock cycle.</summary>
public sealed class CycleRecord
{
    public CycleRecord(long cycle, StageSlot[] stages, IReadOnlyList<HazardEvent> hazards, IReadOnlyList<ForwardingEvent> forwards,
        IReadOnlyList<CacheAccessResult> cacheAccesses, AluResult? alu, Instruction? aluInstruction)
    {
        Cycle = cycle;
        Stages = stages;
        Hazards = hazards;
        Forwards = forwards;
        CacheAccesses = cacheAccesses;
        Alu = alu;
        AluInstruction = aluInstruction;
    }

    public long Cycle { get; }

    /// <summary>Indexed by <see cref="PipelineStage"/>.</summary>
    public IReadOnlyList<StageSlot> Stages { get; }

    public IReadOnlyList<HazardEvent> Hazards { get; }

    public IReadOnlyList<ForwardingEvent> Forwards { get; }

    public IReadOnlyList<CacheAccessResult> CacheAccesses { get; }

    /// <summary>The ALU operation performed in EX this cycle, if any.</summary>
    public AluResult? Alu { get; }

    public Instruction? AluInstruction { get; }

    public StageSlot this[PipelineStage stage] => Stages[(int)stage];
}
