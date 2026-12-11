namespace CpuSimulator.Core;

/// <summary>Event data for <see cref="Cpu.CycleCompleted"/>.</summary>
public sealed class CycleCompletedEventArgs : EventArgs
{
    public CycleCompletedEventArgs(CycleRecord record) => Record = record;

    public CycleRecord Record { get; }
}

/// <summary>Event data for <see cref="Cpu.HazardDetected"/>.</summary>
public sealed class HazardEventArgs : EventArgs
{
    public HazardEventArgs(HazardEvent hazard) => Hazard = hazard;

    public HazardEvent Hazard { get; }
}

/// <summary>Event data for <see cref="Cpu.CacheAccessed"/>.</summary>
public sealed class CacheAccessEventArgs : EventArgs
{
    public CacheAccessEventArgs(CacheAccessResult access) => Access = access;

    public CacheAccessResult Access { get; }
}

/// <summary>Outcome of a headless simulation run (used for configuration comparisons).</summary>
public sealed record SimulationSummary(CpuOptions Options, Statistics Stats, double CacheHitRate, double Amat, bool Completed, string? Error);

/// <summary>
/// Cycle-accurate model of a classic 5-stage RISC pipeline (IF → ID → EX → MEM → WB).
/// </summary>
/// <remarks>
/// <para><b>How a cycle is simulated.</b> <see cref="Step"/> evaluates the stages from last to
/// first (WB, MEM, EX, ID, IF), each reading the pipeline latches as they were at the start of the
/// cycle and producing the new latch contents. Running WB before ID models the register file
/// being written in the first half of the cycle and read in the second half.</para>
/// <para><b>Data hazards.</b> ID asks the <see cref="HazardDetectionUnit"/> whether its instruction
/// may proceed; if not, the PC and IF/ID are held and a bubble enters ID/EX. In EX the
/// <see cref="ForwardingUnit"/> may replace the register operands with values from EX/MEM or
/// MEM/WB.</para>
/// <para><b>Control hazards.</b> Branches are resolved in EX (2-cycle penalty on a misprediction);
/// jump targets are known in ID (1-cycle penalty). The policy is chosen in
/// <see cref="CpuOptions.BranchPolicy"/>.</para>
/// <para><b>Structural hazards.</b> With <see cref="CpuOptions.SingleMemoryPort"/> a load or store in
/// MEM blocks the fetch in the same cycle.</para>
/// <para>The class has no UI dependencies. The UI subscribes to <see cref="CycleCompleted"/>,
/// <see cref="HazardDetected"/> and <see cref="CacheAccessed"/>.</para>
/// </remarks>
public sealed class Cpu
{
    /// <summary>Maximum number of step-back snapshots kept.</summary>
    public const int MaxSnapshots = 5000;

    private readonly bool _trackHistory;
    private readonly LinkedList<CpuState> _snapshots = new();
    private readonly List<CycleRecord> _history = new();
    private readonly List<DynamicInstruction> _dynamic = new();

    /// <summary>Creates a CPU.</summary>
    /// <param name="options">Machine configuration (defaults when null).</param>
    /// <param name="trackHistory">Keep snapshots, cycle records and dynamic instructions (disable for fast headless runs).</param>
    public Cpu(CpuOptions? options = null, bool trackHistory = true)
    {
        Options = options ?? new CpuOptions();
        _trackHistory = trackHistory;
        State = new CpuState(Options);
    }

    /// <summary>Raised after every simulated cycle.</summary>
    public event EventHandler<CycleCompletedEventArgs>? CycleCompleted;

    /// <summary>Raised for each hazard detected during a cycle (before <see cref="CycleCompleted"/>).</summary>
    public event EventHandler<HazardEventArgs>? HazardDetected;

    /// <summary>Raised for each data-cache access during a cycle (before <see cref="CycleCompleted"/>).</summary>
    public event EventHandler<CacheAccessEventArgs>? CacheAccessed;

    /// <summary>Raised when the state is replaced wholesale (reset, load, step back).</summary>
    public event EventHandler? StateRestored;

    public CpuOptions Options { get; private set; }

    /// <summary>The loaded program, if any.</summary>
    public AssembledProgram? Program { get; private set; }

    /// <summary>Current machine state.</summary>
    public CpuState State { get; private set; }

    /// <summary>One record per completed cycle (index = cycle − 1).</summary>
    public IReadOnlyList<CycleRecord> History => _history;

    /// <summary>Every fetched instruction in fetch order (index = sequence number).</summary>
    public IReadOnlyList<DynamicInstruction> DynamicInstructions => _dynamic;

    public bool CanStepBack => _snapshots.Count > 0;

    public bool IsHalted => State.Halted;

    /// <summary>Applies new options and resets the machine.</summary>
    public void Configure(CpuOptions options)
    {
        string? error = options.Cache.Validate();
        if (error != null) throw new ArgumentException(error, nameof(options));
        Options = options;
        Reset();
    }

    /// <summary>Loads a successfully assembled program and resets the machine.</summary>
    public void Load(AssembledProgram program)
    {
        if (!program.Success) throw new ArgumentException("Cannot load a program with assembly errors.", nameof(program));
        Program = program;
        Reset();
    }

    /// <summary>Returns to cycle 0 with the program's initial data.</summary>
    public void Reset()
    {
        State = new CpuState(Options);
        Program?.InitializeMemory(State.Memory);
        _snapshots.Clear();
        _history.Clear();
        _dynamic.Clear();
        StateRestored?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Restores the state from before the last <see cref="Step"/>.</summary>
    public bool StepBack()
    {
        if (_snapshots.Count == 0) return false;
        State = _snapshots.Last!.Value;
        _snapshots.RemoveLast();
        int keep = (int)Math.Min(State.Cycle, _history.Count);
        _history.RemoveRange(keep, _history.Count - keep);
        int keepDynamic = (int)Math.Min(State.NextSeqId, _dynamic.Count);
        _dynamic.RemoveRange(keepDynamic, _dynamic.Count - keepDynamic);
        StateRestored?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Runs until the machine halts or <paramref name="maxCycles"/> more cycles elapse.</summary>
    public void Run(int maxCycles = int.MaxValue)
    {
        for (int i = 0; i < maxCycles && !State.Halted; i++)
            Step();
    }

    /// <summary>Runs <paramref name="program"/> headlessly with <paramref name="options"/> and returns the statistics.</summary>
    public static SimulationSummary Simulate(AssembledProgram program, CpuOptions options)
    {
        var cpu = new Cpu(options, trackHistory: false);
        cpu.Load(program);
        cpu.Run();
        var s = cpu.State;
        return new SimulationSummary(options, s.Stats.Clone(), s.Cache.HitRate, s.Cache.Amat, s.Error is null, s.Error);
    }

    /// <summary>Simulates one clock cycle. Returns the cycle record, or null when halted or nothing is loaded.</summary>
    public CycleRecord? Step()
    {
        if (Program is null || State.Halted) return null;

        CpuState? before = null;
        if (_trackHistory)
        {
            before = State.DeepClone();
            _snapshots.AddLast(before);
            if (_snapshots.Count > MaxSnapshots) _snapshots.RemoveFirst();
        }

        try
        {
            return ExecuteCycle();
        }
        catch (MemoryAccessException ex)
        {
            // Roll back the partially executed cycle and stop with the error.
            if (before != null)
            {
                _snapshots.RemoveLast();
                State = before.DeepClone();
                TrimDynamic();
            }

            State.Halted = true;
            State.Error = $"Cycle {State.Cycle + 1}: {ex.Message}";
            State.HaltReason = "Memory access error";
            StateRestored?.Invoke(this, EventArgs.Empty);
            return null;
        }
    }

    private void TrimDynamic()
    {
        int keep = (int)Math.Min(State.NextSeqId, _dynamic.Count);
        _dynamic.RemoveRange(keep, _dynamic.Count - keep);
    }

    private CycleRecord ExecuteCycle()
    {
        var s = State;
        var program = Program!;
        var p = s.Pipeline;
        long cycle = s.Cycle + 1;
        var options = Options;

        PipelineEntry? ifId = p.IfId, idEx = p.IdEx, exMem = p.ExMem, memWb = p.MemWb;
        var slots = new StageSlot[5];
        var hazards = new List<HazardEvent>();
        var forwards = new List<ForwardingEvent>();
        var cacheAccesses = new List<CacheAccessResult>();
        AluResult? alu = null;
        Instruction? aluInstruction = null;

        // =============================== WB ===============================
        bool haltRetired = false;
        if (Pipeline.Real(memWb))
        {
            var instr = memWb!.Instruction;
            string note;
            if (instr.WritesRegister)
            {
                int dest = instr.DestinationRegister;
                s.Registers.Write(dest, memWb.WriteValue);
                s.LastWriter[dest] = instr;
                note = $"Writes R{dest} = {memWb.WriteValue} (first half of the cycle, so ID can read it in the second half).";
            }
            else
            {
                note = instr.IsHalt ? "HALT retires: the program is finished." : "No register result to write back.";
            }

            if (memWb.FlagsValid)
            {
                s.Flags = memWb.Flags;
                note += $" Flags ← {FlagsText(memWb.Flags)}.";
            }

            s.Stats.InstructionsRetired++;
            haltRetired = instr.IsHalt;
            slots[(int)PipelineStage.WB] = Slot(PipelineStage.WB, memWb, note);
        }
        else
        {
            slots[(int)PipelineStage.WB] = Idle(PipelineStage.WB, memWb);
        }

        // =============================== MEM ==============================
        PipelineEntry? newMemWb;
        if (Pipeline.Real(exMem))
        {
            var m = exMem!.Copy();
            var instr = m.Instruction;
            string note;
            if (instr.IsLoad)
            {
                var r = s.Cache.Read(cycle, (uint)m.AluResult, s.Memory);
                m.MemoryValue = r.Value;
                m.WriteValue = r.Value;
                s.Stats.Loads++;
                s.LastCacheAccess = r;
                cacheAccesses.Add(r);
                note = $"Loads Mem[0x{m.AluResult:X4}] = {r.Value} — cache {(r.Hit ? "HIT" : "MISS")} (set {r.Index}).";
            }
            else if (instr.IsStore)
            {
                var r = s.Cache.Write(cycle, (uint)m.AluResult, m.StoreValue, s.Memory);
                s.Stats.Stores++;
                s.LastCacheAccess = r;
                cacheAccesses.Add(r);
                note = $"Stores {m.StoreValue} to Mem[0x{m.AluResult:X4}] — cache {(r.Hit ? "HIT" : "MISS")} (set {r.Index}).";
            }
            else
            {
                m.WriteValue = m.AluResult;
                note = instr.WritesRegister ? $"No memory access; passes ALU result {m.AluResult} on to WB." : "No memory access.";
            }

            newMemWb = m;
            slots[(int)PipelineStage.MEM] = Slot(PipelineStage.MEM, exMem, note);
        }
        else
        {
            newMemWb = exMem;
            slots[(int)PipelineStage.MEM] = Idle(PipelineStage.MEM, exMem);
        }

        bool memPortBusy = HazardDetectionUnit.MemoryPortConflict(exMem, options.SingleMemoryPort);

        // =============================== EX ===============================
        PipelineEntry? newExMem;
        int? exRedirect = null;
        bool flushYoung = false;
        string flushReason = string.Empty;
        PipelineEntry? branchInEx = null;
        if (Pipeline.Real(idEx))
        {
            var e = idEx!.Copy();
            var instr = e.Instruction;
            int a = e.RsValue, b = e.RtValue;
            var notes = new List<string>();

            if (options.Forwarding)
            {
                if (instr.ReadsRs && instr.Rs != 0)
                {
                    var f = ForwardingUnit.Resolve(instr.Rs, exMem, memWb);
                    if (f.Source != ForwardSource.None)
                    {
                        a = f.Value;
                        e.ForwardA = f.Source;
                        RecordForward(instr.Rs, f, 'A', e);
                    }
                }

                if (instr.ReadsRt && instr.Rt != 0)
                {
                    var f = ForwardingUnit.Resolve(instr.Rt, exMem, memWb);
                    if (f.Source != ForwardSource.None)
                    {
                        b = f.Value;
                        e.ForwardB = f.Source;
                        if (!(instr.ReadsRs && instr.Rs == instr.Rt)) RecordForward(instr.Rt, f, 'B', e);
                        else forwards.Add(new ForwardingEvent(cycle, instr.Rt, f.Source, 'B', f.Producer!.SeqId, e.SeqId, f.Value));
                    }
                }
            }

            e.OperandA = a;
            e.OperandB = b;

            switch (instr.Op)
            {
                case Opcode.ADD or Opcode.SUB or Opcode.AND or Opcode.OR or Opcode.XOR or Opcode.SLT:
                    {
                        var r = Alu.Execute(Alu.ForOpcode(instr.Op), a, b);
                        e.AluResult = r.Value;
                        e.Flags = r.Flags;
                        e.FlagsValid = true;
                        alu = r;
                        notes.Insert(0, $"ALU: {a} {r.Symbol} {b} = {r.Value} (flags {FlagsText(r.Flags)}).");
                        break;
                    }

                case Opcode.ADDI:
                    {
                        var r = Alu.Execute(AluOperation.Add, a, instr.Immediate);
                        e.AluResult = r.Value;
                        e.Flags = r.Flags;
                        e.FlagsValid = true;
                        alu = r;
                        notes.Insert(0, $"ALU: {a} + {instr.Immediate} = {r.Value}.");
                        break;
                    }

                case Opcode.LW or Opcode.SW:
                    {
                        var r = Alu.Execute(AluOperation.Add, a, instr.Immediate);
                        e.AluResult = r.Value;
                        e.StoreValue = b;
                        alu = r;
                        notes.Insert(0, $"Effective address = {a} + {instr.Immediate} = 0x{r.Value:X4}" +
                                        (instr.IsStore ? $"; store data = {b}." : "."));
                        break;
                    }

                case Opcode.BEQ or Opcode.BNE:
                    {
                        var r = Alu.Execute(AluOperation.Sub, a, b);
                        alu = r;
                        bool equal = r.Flags.HasFlag(StatusFlags.Z);
                        bool taken = instr.Op == Opcode.BEQ ? equal : !equal;
                        e.BranchTaken = taken;
                        branchInEx = e;
                        s.Stats.Branches++;
                        if (taken) s.Stats.BranchesTaken++;
                        int target = taken ? instr.ControlTarget : instr.Address + 4;
                        string outcome = $"Branch compares {a} − {b} = {r.Value}: {(taken ? "TAKEN" : "NOT taken")} → next PC 0x{target:X4}.";
                        notes.Insert(0, outcome);

                        switch (options.BranchPolicy)
                        {
                            case BranchPolicy.Stall:
                                exRedirect = target;
                                break;
                            case BranchPolicy.PredictNotTaken when taken:
                            case BranchPolicy.PredictTaken when !taken:
                                exRedirect = target;
                                flushYoung = true;
                                flushReason = $"{instr.Label} {instr.Op} was {(taken ? "taken" : "not taken")} but predicted {(taken ? "not taken" : "taken")}";
                                notes.Add("Misprediction: the two younger instructions are flushed.");
                                break;
                        }

                        break;
                    }

                case Opcode.J:
                    notes.Insert(0, "Jump already redirected the PC in ID; nothing to compute.");
                    break;
                case Opcode.HALT:
                    notes.Insert(0, "HALT passes through EX.");
                    break;
                default:
                    notes.Insert(0, "NOP: the ALU is idle.");
                    break;
            }

            if (alu != null) aluInstruction = instr;
            newExMem = e;
            slots[(int)PipelineStage.EX] = Slot(PipelineStage.EX, idEx, string.Join(" ", notes));
        }
        else
        {
            newExMem = idEx;
            slots[(int)PipelineStage.EX] = Idle(PipelineStage.EX, idEx);
        }

        if (alu != null)
        {
            s.LastAlu = alu;
            s.LastAluInstruction = aluInstruction;
        }

        // =============================== ID ===============================
        PipelineEntry? newIdEx;
        bool stallId = false;
        int? idRedirect = null;
        string redirectReason = string.Empty;
        bool blockFetch = false;
        string blockReason = string.Empty;

        if (flushYoung)
        {
            newIdEx = PipelineEntry.Bubble("flushed (branch misprediction)");
            slots[(int)PipelineStage.ID] = Pipeline.Real(ifId)
                ? Slot(PipelineStage.ID, ifId!, $"Flushed: {flushReason}.", flushed: true)
                : Idle(PipelineStage.ID, ifId);
        }
        else if (Pipeline.Real(ifId))
        {
            var instr = ifId!.Instruction;
            var hazard = HazardDetectionUnit.Check(instr, idEx, exMem, options.Forwarding);
            if (hazard != null)
            {
                stallId = true;
                var producer = hazard.Producer.Instruction;
                string why = hazard.Kind == HazardKind.LoadUse
                    ? $"load-use hazard on R{hazard.Register}: {producer.Label} LW is in {hazard.ProducerStage}, its data is only ready after MEM"
                    : $"RAW hazard on R{hazard.Register}: {producer.Label} ({producer.Op}) is in {hazard.ProducerStage} and forwarding is off";
                newIdEx = PipelineEntry.Bubble(hazard.Kind == HazardKind.LoadUse ? "load-use stall" : "RAW stall");
                if (hazard.Kind == HazardKind.LoadUse) s.Stats.LoadUseStallCycles++;
                else s.Stats.DataStallCycles++;
                slots[(int)PipelineStage.ID] = Slot(PipelineStage.ID, ifId, $"Stalled: {why}. A bubble is inserted into EX.", stalled: true);
                string label = hazard.Kind == HazardKind.LoadUse ? "Load-use hazard" : "RAW hazard";
                hazards.Add(new HazardEvent(cycle, hazard.Kind, HazardResolution.Stall, hazard.Register, producer, hazard.Producer.SeqId,
                    instr, ifId.SeqId, 1,
                    $"{label} on R{hazard.Register} between {producer.Label} and {instr.Label}: stall 1 cycle, bubble inserted into ID/EX" +
                    (hazard.Kind == HazardKind.LoadUse && options.Forwarding ? " (value will be forwarded MEM/WB → EX)" : options.Forwarding ? string.Empty : " (no forwarding)")));
            }
            else
            {
                var d = ifId.Copy();
                d.RsValue = s.Registers.Read(instr.Rs);
                d.RtValue = s.Registers.Read(instr.Rt);
                var reads = new List<string>();
                if (instr.ReadsRs) reads.Add($"R{instr.Rs} = {d.RsValue}");
                if (instr.ReadsRt) reads.Add($"R{instr.Rt} = {d.RtValue}");
                string note = "Decoded" + (reads.Count > 0 ? $"; reads {string.Join(", ", reads)}." : ".");

                if (instr.IsJump)
                {
                    idRedirect = instr.ControlTarget;
                    redirectReason = $"{instr.Label} J redirects fetch to 0x{instr.ControlTarget:X4}";
                    s.Stats.Jumps++;
                    s.Stats.ControlStallCycles++;
                    note += $" Jump target 0x{instr.ControlTarget:X4} known in ID: PC redirected, the instruction fetched this cycle is squashed.";
                }
                else if (instr.IsBranch && options.BranchPolicy == BranchPolicy.PredictTaken)
                {
                    d.PredictedTaken = true;
                    idRedirect = instr.ControlTarget;
                    redirectReason = $"{instr.Label} {instr.Op} predicted taken → fetch redirected to 0x{instr.ControlTarget:X4}";
                    s.Stats.ControlStallCycles++;
                    note += $" Predicted taken: fetch continues at 0x{instr.ControlTarget:X4}.";
                }
                else if (instr.IsBranch && options.BranchPolicy == BranchPolicy.Stall)
                {
                    blockFetch = true;
                    blockReason = $"control stall: {instr.Label} {instr.Op} is being decoded";
                    s.Stats.ControlStallCycles++;
                    note += " Branch policy = stall: fetch is frozen until the branch resolves in EX.";
                    hazards.Add(new HazardEvent(cycle, HazardKind.Control, HazardResolution.Stall, -1, instr, ifId.SeqId, null, -1, 2,
                        $"Control hazard: {instr.Label} {instr.Op} decoded, fetch stalled until it resolves in EX (2 cycles)"));
                }
                else if (instr.IsHalt)
                {
                    s.FetchHalted = true;
                    blockFetch = true;
                    blockReason = "HALT decoded: fetching stopped";
                    note += " HALT decoded: no more instructions are fetched.";
                }

                newIdEx = d;
                slots[(int)PipelineStage.ID] = Slot(PipelineStage.ID, ifId, note);
            }
        }
        else
        {
            newIdEx = ifId;
            slots[(int)PipelineStage.ID] = Idle(PipelineStage.ID, ifId);
        }

        // In stall mode the fetch also waits while the branch is in EX.
        if (!flushYoung && branchInEx != null && options.BranchPolicy == BranchPolicy.Stall)
        {
            blockFetch = true;
            blockReason = $"control stall: {branchInEx.Instruction.Label} {branchInEx.Instruction.Op} resolving in EX";
            s.Stats.ControlStallCycles++;
        }

        // =============================== IF ===============================
        int pc = s.Pc;
        var next = program.InstructionAt(pc);
        bool canFetchNew = next != null && !s.FetchHalted && !memPortBusy;
        var hold = p.FetchHold is { } h && h.Instruction.Address == pc ? h : null;
        PipelineEntry? newIfId;

        PipelineEntry? Occupant()
        {
            if (hold != null) return hold;
            if (!canFetchNew) return null;
            var entry = PipelineEntry.Fetch(s.NextSeqId++, next!);
            if (_trackHistory) _dynamic.Add(new DynamicInstruction(entry.SeqId, next!, cycle));
            return entry;
        }

        if (flushYoung)
        {
            var wrong = Occupant();
            int flushed = (Pipeline.Real(ifId) ? 1 : 0) + (wrong != null ? 1 : 0);
            slots[(int)PipelineStage.IF] = wrong != null
                ? Slot(PipelineStage.IF, wrong, $"Flushed: {flushReason}.", flushed: true)
                : Idle(PipelineStage.IF, null, "Fetch slot lost to the branch misprediction.");
            newIfId = PipelineEntry.Bubble("flushed (branch misprediction)");
            s.Pc = exRedirect!.Value;
            s.FetchHalted = false;
            p.FetchHold = null;
            s.Stats.Mispredictions++;
            // Predict-taken already charged the first lost slot when it redirected in ID.
            s.Stats.ControlStallCycles += options.BranchPolicy == BranchPolicy.PredictTaken ? 1 : 2;
            s.Stats.FlushedInstructions += flushed;
            var branch = idEx!;
            hazards.Add(new HazardEvent(cycle, HazardKind.Control, HazardResolution.Flush, -1, branch.Instruction, branch.SeqId, null, -1, 2,
                $"Control hazard: {flushReason} → flushed {flushed} instruction{(flushed == 1 ? string.Empty : "s")} (2 wasted cycles), PC ← 0x{s.Pc:X4}"));
        }
        else if (stallId)
        {
            newIfId = ifId;
            var held = memPortBusy ? hold : Occupant();
            p.FetchHold = held;
            slots[(int)PipelineStage.IF] = held != null
                ? Slot(PipelineStage.IF, held, "Held in IF: the instruction in ID is stalled, so PC and IF/ID are not updated.", stalled: true)
                : Idle(PipelineStage.IF, null, memPortBusy ? "Memory port busy and front end stalled." : "Nothing to fetch.");
        }
        else if (idRedirect.HasValue)
        {
            var wrong = memPortBusy ? hold : Occupant();
            if (wrong != null) s.Stats.FlushedInstructions++;
            slots[(int)PipelineStage.IF] = wrong != null
                ? Slot(PipelineStage.IF, wrong, $"Squashed: {redirectReason}.", flushed: true)
                : Idle(PipelineStage.IF, null, $"Fetch slot lost: {redirectReason}.");
            newIfId = PipelineEntry.Bubble("squashed (control redirect)");
            s.Pc = idRedirect.Value;
            p.FetchHold = null;
            hazards.Add(new HazardEvent(cycle, HazardKind.Control, HazardResolution.Flush, -1, ifId!.Instruction, ifId.SeqId, wrong?.Instruction, wrong?.SeqId ?? -1, 1,
                $"Control hazard: {redirectReason}; {(wrong != null ? $"squashed {wrong.Instruction.Label}" : "fetch slot lost")} (1 wasted cycle)"));
        }
        else if (blockFetch)
        {
            newIfId = PipelineEntry.Bubble(blockReason);
            slots[(int)PipelineStage.IF] = hold != null
                ? Slot(PipelineStage.IF, hold, $"Squashed: {blockReason}.", flushed: true)
                : Idle(PipelineStage.IF, null, char.ToUpperInvariant(blockReason[0]) + blockReason[1..] + ".", bubble: true);
            p.FetchHold = null;

            // Stall policy: the branch resolved in EX this cycle, fetch resumes at the right address next cycle.
            if (exRedirect.HasValue) s.Pc = exRedirect.Value;
        }
        else if (memPortBusy && (hold != null || (next != null && !s.FetchHalted)))
        {
            newIfId = PipelineEntry.Bubble("structural stall (memory port busy)");
            var mem = exMem!.Instruction;
            s.Stats.StructuralStallCycles++;
            slots[(int)PipelineStage.IF] = hold != null
                ? Slot(PipelineStage.IF, hold, $"Waiting: {mem.Label} {mem.Op} is using the single memory port.", stalled: true)
                : Idle(PipelineStage.IF, null, $"Structural hazard: {mem.Label} {mem.Op} in MEM uses the single memory port.", bubble: true);
            hazards.Add(new HazardEvent(cycle, HazardKind.Structural, HazardResolution.Stall, -1, mem, exMem.SeqId, next, -1, 1,
                $"Structural hazard: memory port busy ({mem.Label} {mem.Op} in MEM), fetch of 0x{pc:X4} delayed 1 cycle"));
        }
        else
        {
            var fetched = Occupant();
            if (fetched != null)
            {
                newIfId = fetched;
                s.Pc = pc + 4;
                slots[(int)PipelineStage.IF] = Slot(PipelineStage.IF, fetched, $"Fetched from 0x{pc:X4} (word 0x{fetched.Instruction.Encode():X8}); PC ← 0x{pc + 4:X4}.");
            }
            else
            {
                newIfId = null;
                slots[(int)PipelineStage.IF] = Idle(PipelineStage.IF, null, s.FetchHalted ? "Fetch stopped by HALT." : $"PC 0x{pc:X4} is past the end of the program.");
            }

            p.FetchHold = null;
        }

        // ========================= Latch update ===========================
        p.IfId = newIfId;
        p.IdEx = newIdEx;
        p.ExMem = newExMem;
        p.MemWb = newMemWb;
        s.Cycle = cycle;
        s.Stats.Cycles = cycle;

        if (haltRetired)
        {
            s.Halted = true;
            s.HaltReason = "HALT reached WB";
        }
        else if (p.IsDrained && (s.FetchHalted || program.InstructionAt(s.Pc) is null))
        {
            s.Halted = true;
            s.HaltReason = "The program ran past its last instruction";
        }
        else if (cycle >= options.MaxCycles)
        {
            s.Halted = true;
            s.HaltReason = "Cycle limit reached";
            s.Error = $"Stopped after {options.MaxCycles} cycles (infinite loop?).";
        }

        var record = new CycleRecord(cycle, slots, hazards, forwards, cacheAccesses, alu, aluInstruction);
        if (_trackHistory) _history.Add(record);

        foreach (var hz in hazards) HazardDetected?.Invoke(this, new HazardEventArgs(hz));
        foreach (var ca in cacheAccesses) CacheAccessed?.Invoke(this, new CacheAccessEventArgs(ca));
        CycleCompleted?.Invoke(this, new CycleCompletedEventArgs(record));
        return record;

        void RecordForward(int register, ForwardDecision f, char operand, PipelineEntry consumer)
        {
            var producer = f.Producer!;
            if (f.Source == ForwardSource.ExMem) s.Stats.ForwardsFromExMem++;
            else s.Stats.ForwardsFromMemWb++;
            forwards.Add(new ForwardingEvent(cycle, register, f.Source, operand, producer.SeqId, consumer.SeqId, f.Value));
            string from = ForwardingUnit.Name(f.Source);
            hazards.Add(new HazardEvent(cycle, HazardKind.DataRaw, HazardResolution.Forward, register, producer.Instruction, producer.SeqId,
                consumer.Instruction, consumer.SeqId, 0,
                $"RAW hazard on R{register} between {producer.Instruction.Label} and {consumer.Instruction.Label}, forwarded {from} → EX (value {f.Value})"));
        }
    }

    private static StageSlot Slot(PipelineStage stage, PipelineEntry entry, string note, bool stalled = false, bool flushed = false) =>
        new(stage, entry.SeqId, entry.Instruction, false, stalled, flushed, note);

    private static StageSlot Idle(PipelineStage stage, PipelineEntry? entry, string? note = null, bool bubble = false)
    {
        bool isBubble = bubble || entry is { IsBubble: true };
        string text = note ?? (entry is { IsBubble: true } ? $"Bubble: {entry.BubbleReason}." : "Empty.");
        return new StageSlot(stage, -1, null, isBubble, false, false, text);
    }

    /// <summary>Formats flags as e.g. "Z=0 N=1 C=0 V=0".</summary>
    public static string FlagsText(StatusFlags f) =>
        $"Z={(f.HasFlag(StatusFlags.Z) ? 1 : 0)} N={(f.HasFlag(StatusFlags.N) ? 1 : 0)} C={(f.HasFlag(StatusFlags.C) ? 1 : 0)} V={(f.HasFlag(StatusFlags.V) ? 1 : 0)}";
}
