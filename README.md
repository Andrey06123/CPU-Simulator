# CPU//SIM

An interactive, educational simulator for a 5-stage pipelined 32-bit RISC (MIPS-like) CPU,
built with C# / Windows Forms on .NET 8. Write assembly, step through it cycle by cycle, and
watch hazards, forwarding, branch flushes and the L1 data cache at work.

## Requirements

- Windows 10/11
- .NET 8 SDK (or a newer SDK with the .NET 8 Windows Desktop targeting pack)

No NuGet packages are used.

## Build and run

```powershell
git clone https://github.com/Andrey06123/CPU-Simulator.git
cd CPU-Simulator
dotnet run
```

Or open `CPUSimulator.csproj` in Visual Studio / Rider / VS Code and press F5.
To produce a standalone build: `dotnet publish -c Release -r win-x64 --self-contained false`.

## Using it

1. Pick an example from the **Examples** combo (or write your own program in the editor).
2. Press **F10** to step one clock cycle, **F5** to run, **Shift+F10** to step back.
3. Click the gutter of the editor to toggle a breakpoint; Run pauses when that instruction is fetched.
4. Change *Forwarding*, *Branch policy* or the cache configuration and re-run to compare.
5. When the program halts a statistics report opens, comparing CPI with and without forwarding
   under every branch policy.

### Keyboard shortcuts

| Key | Action |
| --- | --- |
| F5 | Run / pause |
| F10 | Step one cycle |
| Shift+F10 | Step back one cycle |
| Ctrl+R | Reset |
| Ctrl+F5 | Run to end |
| Ctrl+T | Statistics report |
| Ctrl+Shift+T | Toggle dark / light theme |
| Ctrl+N / Ctrl+O / Ctrl+S | New / open / save `.asm` file |
| Ctrl+Z / Ctrl+Y | Undo / redo in the editor |
| F1 | Instruction set reference |

## Features

- **CPU**: 32-bit words, 16 registers (`R0` hardwired to 0), PC, flags Z/N/C/V, 4 KiB data memory.
- **Instruction set**: `ADD SUB AND OR XOR SLT ADDI LW SW BEQ BNE J NOP HALT`
  (+ pseudo-instructions `MOV`, `LI`, `B`).
- **5-stage pipeline** IF / ID / EX / MEM / WB with:
  - data forwarding on/off,
  - branch policies *stall*, *predict not-taken*, *predict taken*,
  - detection of RAW, load-use, control and structural (single memory port) hazards.
- **L1 data cache**: configurable size, block size, associativity (direct-mapped, 2-way, 4-way,
  fully associative), replacement (LRU / FIFO / Random), write-back or write-through,
  write-allocate or no-write-allocate. Each access shows the address split into
  TAG | INDEX | OFFSET with HIT/MISS; hits, misses, hit rate and AMAT are tracked live.
- **Views**: animated datapath, pipeline diagram (instruction × cycle, stalls `S`, flushes `✕`,
  forwarding arrows), registers, memory hex dump, cache contents, bit-level ALU view with carry
  chain and flag derivation, statistics and a color-coded event log.
- **Number formats**: hex, unsigned, signed, binary, float.
- **Time travel**: every cycle is snapshotted, so you can step backwards.

### Code editor

The editor is a `RichTextBox` subclass (no external editor control): regex syntax highlighting
with redraw suspended, a custom gutter with line numbers, breakpoints, error markers and
pipeline-stage badges, its own undo stack and plain-text paste.

## Assembly syntax

```asm
# comments start with #, ; or //
.data
array:  .word 5, 12, -3, 7      # initialised words
buf:    .space 64               # 64 zero bytes
.equ    N, 4                    # constant

.text
        ADDI R1, R0, array      # immediates: decimal, 0x.., 0b.., labels, label+4
        ADDI R2, R0, N
loop:   LW   R3, 0(R1)
        ADD  R4, R4, R3
        ADDI R1, R1, 4
        ADDI R2, R2, -1
        BNE  R2, R0, loop
        SW   R4, 0(R0)
        HALT
```

Registers can be written `R0`–`R15`, `$0`–`$15` or `zero`. Immediates are 16-bit signed.

## How hazard detection works

Instructions are evaluated each cycle from the back of the pipeline to the front
(WB, MEM, EX, ID, IF), using the pipeline latches as they were at the start of the cycle.
Running WB first models a register file that writes in the first half of the cycle and reads in
the second, so an instruction in ID always sees a value being written back in the same cycle.

The hazard detection unit inspects the instruction in **ID** against the producers ahead of it:

- **With forwarding** only a *load-use* hazard stalls: if the instruction in ID/EX is a `LW`
  whose destination is a source of the instruction in ID, the loaded value does not exist until
  the end of MEM, so ID and IF are frozen for one cycle and a bubble enters EX.
- **Without forwarding** ID stalls as long as any producer of one of its sources is still in
  ID/EX or EX/MEM (a *RAW* hazard). It proceeds once the producer reaches WB.
- **Control hazards**: branches resolve in EX. With *predict not-taken* fetching continues
  sequentially; a taken branch flushes the two younger instructions (2-cycle penalty).
  *Predict taken* redirects in ID (1-cycle cost) and flushes if the branch turns out not taken.
  The *stall* policy blocks fetch until the branch resolves. `J` is resolved in ID and costs one
  squashed fetch.
- **Structural hazard**: with the single memory port option enabled, a `LW`/`SW` in MEM uses
  the port, so IF cannot fetch that cycle.

Each stall, flush and forward is recorded per cycle, shown in the pipeline diagram and logged.

## How forwarding works

When an instruction enters **EX**, the forwarding unit checks each source register against the
destination of the instructions in the EX/MEM and MEM/WB latches:

1. **EX/MEM** has priority (it is the newest value). An ALU result there is forwarded directly;
   a load in EX/MEM is never forwarded from there because its data is not read yet. That is
   exactly the load-use case, which was already stalled by the hazard unit.
2. Otherwise **MEM/WB** supplies the ALU result or the loaded word.
3. Otherwise the value read from the register file in ID is used.

`R0` is never forwarded. Forwarding paths are drawn in violet in the datapath and as arrows
in the pipeline diagram.

## Project structure

```text
Core/   simulation engine, no UI dependencies
  Assembler.cs           two-pass assembler, labels, .data directives, errors
  Instruction.cs         decoded instruction, encoding, register usage
  Cpu.cs                 cycle engine, events, snapshots / step back
  Pipeline.cs            latches, pipeline entries, per-cycle records
  HazardDetectionUnit.cs stall decisions
  ForwardingUnit.cs      forwarding source selection
  Alu.cs                 ripple-carry ALU with carry chain and flags
  Cache.cs               configurable set-associative data cache
  Memory.cs, RegisterFile.cs, CpuState.cs, NumberFormatter.cs, ExamplePrograms.cs
UI/     WinForms views, built entirely in code (no designer files)
  MainForm.cs, CodeEditor.cs, DatapathView.cs, PipelineDiagramView.cs,
  RegisterPanel.cs, MemoryPanel.cs, CachePanel.cs, AluView.cs, StatsView.cs,
  EventLogView.cs, StatsReportDialog.cs, ThemeManager.cs, Palette.cs, ...
```

`Cpu` raises `CycleCompleted`, `HazardDetected` and `CacheAccessed` events that the UI
subscribes to.
