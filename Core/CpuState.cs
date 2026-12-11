namespace CpuSimulator.Core;

/// <summary>How conditional branches are handled. Branches are resolved in EX.</summary>
public enum BranchPolicy
{
    /// <summary>Stop fetching while a branch is in ID and EX: always 2 lost cycles.</summary>
    Stall,

    /// <summary>Keep fetching PC+4; flush 2 instructions when the branch turns out taken.</summary>
    PredictNotTaken,

    /// <summary>Redirect to the target from ID (1 lost cycle); flush 2 instructions when not taken.</summary>
    PredictTaken,
}

/// <summary>Configuration of the simulated machine.</summary>
public sealed class CpuOptions
{
    /// <summary>Enables the forwarding unit (EX/MEM → EX and MEM/WB → EX bypasses).</summary>
    public bool Forwarding { get; init; } = true;

    public BranchPolicy BranchPolicy { get; init; } = BranchPolicy.PredictNotTaken;

    /// <summary>
    /// When true, instruction fetch and data access share one memory port, so a load/store in MEM
    /// blocks IF for that cycle (structural hazard).
    /// </summary>
    public bool SingleMemoryPort { get; init; }

    public CacheConfig Cache { get; init; } = new();

    /// <summary>Safety limit; the simulation stops with an error after this many cycles.</summary>
    public int MaxCycles { get; init; } = 100_000;

    /// <summary>Short text such as "Forwarding · Predict not-taken".</summary>
    public string Describe() =>
        $"{(Forwarding ? "Forwarding" : "No forwarding")} · {PolicyName(BranchPolicy)}{(SingleMemoryPort ? " · 1 mem port" : string.Empty)}";

    /// <summary>Display name of a branch policy.</summary>
    public static string PolicyName(BranchPolicy policy) => policy switch
    {
        BranchPolicy.Stall => "Branch stall",
        BranchPolicy.PredictNotTaken => "Predict not-taken",
        BranchPolicy.PredictTaken => "Predict taken",
        _ => policy.ToString(),
    };

    /// <summary>Copy with different settings.</summary>
    public CpuOptions With(bool? forwarding = null, BranchPolicy? policy = null, bool? singlePort = null, CacheConfig? cache = null) => new()
    {
        Forwarding = forwarding ?? Forwarding,
        BranchPolicy = policy ?? BranchPolicy,
        SingleMemoryPort = singlePort ?? SingleMemoryPort,
        Cache = cache ?? Cache,
        MaxCycles = MaxCycles,
    };
}

/// <summary>Performance counters.</summary>
public sealed class Statistics
{
    public long Cycles { get; internal set; }
    public long InstructionsRetired { get; internal set; }

    /// <summary>Cycles ID was stalled by RAW hazards without forwarding.</summary>
    public long DataStallCycles { get; internal set; }

    /// <summary>Cycles ID was stalled by load-use hazards.</summary>
    public long LoadUseStallCycles { get; internal set; }

    /// <summary>Fetch cycles lost to branches and jumps (stalls plus flushed slots).</summary>
    public long ControlStallCycles { get; internal set; }

    /// <summary>Fetch cycles lost to the single memory port.</summary>
    public long StructuralStallCycles { get; internal set; }

    public long FlushedInstructions { get; internal set; }
    public long Branches { get; internal set; }
    public long BranchesTaken { get; internal set; }
    public long Mispredictions { get; internal set; }
    public long Jumps { get; internal set; }
    public long ForwardsFromExMem { get; internal set; }
    public long ForwardsFromMemWb { get; internal set; }
    public long Loads { get; internal set; }
    public long Stores { get; internal set; }

    /// <summary>Cycles per instruction (0 before anything retired).</summary>
    public double Cpi => InstructionsRetired == 0 ? 0 : (double)Cycles / InstructionsRetired;

    public long TotalStallCycles => DataStallCycles + LoadUseStallCycles + ControlStallCycles + StructuralStallCycles;

    public Statistics Clone() => (Statistics)MemberwiseClone();
}

/// <summary>
/// The complete architectural and micro-architectural state of the machine at a cycle boundary.
/// </summary>
/// <remarks>
/// Step-back works by pushing a <see cref="DeepClone"/> of this object before every cycle and
/// popping it again. Mutable parts (registers, memory, cache, counters) are copied; pipeline
/// entries and result records are immutable and therefore shared.
/// </remarks>
public sealed class CpuState
{
    public CpuState(CpuOptions options, int memorySize = Memory.DefaultSize)
    {
        Memory = new Memory(memorySize);
        Cache = new Cache(options.Cache);
    }

    private CpuState(CpuState other)
    {
        Cycle = other.Cycle;
        Pc = other.Pc;
        Registers = other.Registers.Clone();
        Flags = other.Flags;
        Memory = other.Memory.Clone();
        Cache = other.Cache.Clone();
        Pipeline = other.Pipeline.Clone();
        FetchHalted = other.FetchHalted;
        Halted = other.Halted;
        HaltReason = other.HaltReason;
        Error = other.Error;
        NextSeqId = other.NextSeqId;
        Stats = other.Stats.Clone();
        LastAlu = other.LastAlu;
        LastAluInstruction = other.LastAluInstruction;
        LastCacheAccess = other.LastCacheAccess;
        LastWriter = (Instruction?[])other.LastWriter.Clone();
    }

    /// <summary>Number of completed cycles.</summary>
    public long Cycle { get; internal set; }

    /// <summary>Address of the next instruction to fetch.</summary>
    public int Pc { get; internal set; }

    public RegisterFile Registers { get; private set; } = new();

    /// <summary>Architectural flags (updated when a flag-setting instruction retires).</summary>
    public StatusFlags Flags { get; internal set; }

    public Memory Memory { get; }

    public Cache Cache { get; }

    public Pipeline Pipeline { get; } = new();

    /// <summary>Set once HALT is decoded: no further instructions are fetched.</summary>
    public bool FetchHalted { get; internal set; }

    /// <summary>True when the simulation has finished (HALT retired, program ended, or error).</summary>
    public bool Halted { get; internal set; }

    public string? HaltReason { get; internal set; }

    /// <summary>Error that stopped the simulation (e.g. invalid memory address), if any.</summary>
    public string? Error { get; internal set; }

    /// <summary>Sequence number the next fetched instruction will get.</summary>
    public long NextSeqId { get; internal set; }

    public Statistics Stats { get; private set; } = new();

    /// <summary>Most recent ALU operation (shown in the ALU detail view).</summary>
    public AluResult? LastAlu { get; internal set; }

    public Instruction? LastAluInstruction { get; internal set; }

    /// <summary>Most recent cache access.</summary>
    public CacheAccessResult? LastCacheAccess { get; internal set; }

    /// <summary>For each register, the instruction that last wrote it (for tooltips).</summary>
    public Instruction?[] LastWriter { get; private set; } = new Instruction?[RegisterFile.Count];

    /// <summary>Copies every mutable part of the state.</summary>
    public CpuState DeepClone() => new(this);
}
