namespace CpuSimulator.Core;

/// <summary>A built-in demo program.</summary>
public sealed record ExampleProgram(string Name, string Description, string Source)
{
    public override string ToString() => Name;
}

/// <summary>Built-in example programs that demonstrate the pipeline, hazards and the cache.</summary>
public static class ExamplePrograms
{
    public static IReadOnlyList<ExampleProgram> All { get; } = new[]
    {
        new ExampleProgram("Array sum", "Loop over 8 words; shows a load-use stall every iteration and branch flushes.", """
            # ---------------------------------------------------------------
            # Array sum: adds the 8 words of 'array' and stores the total in
            # 'sum' (expected 70). The LW → ADD pair is a load-use hazard and
            # the BNE at the bottom of the loop is a control hazard.
            # ---------------------------------------------------------------
            .data
            array:  .word 5, 12, -3, 7, 21, 9, 4, 15
            sum:    .word 0

            .text
                    ADDI R1, R0, array    # R1 = pointer to array[0]
                    ADDI R2, R0, 8        # R2 = elements left
                    ADD  R3, R0, R0       # R3 = running sum
            loop:   LW   R4, 0(R1)        # R4 = *R1
                    ADD  R3, R3, R4       # load-use: needs R4 right away
                    ADDI R1, R1, 4        # advance pointer
                    ADDI R2, R2, -1       # one element done
                    BNE  R2, R0, loop     # taken 7 times
                    SW   R3, sum(R0)      # store the result
                    HALT
            """),

        new ExampleProgram("Factorial loop", "5! = 120 using nested loops (multiplication by repeated addition).", """
            # ---------------------------------------------------------------
            # Factorial of N by repeated addition (there is no MUL).
            # acc = 1; while (n > 1) { acc = acc * n; n--; }  → result = 120
            # ---------------------------------------------------------------
            .equ N, 5
            .data
            result: .word 0

            .text
                    ADDI R1, R0, N        # R1 = n
                    ADDI R2, R0, 1        # R2 = acc
                    ADDI R5, R0, 1        # R5 = constant 1
            outer:  SLT  R6, R5, R1       # R6 = (1 < n)
                    BEQ  R6, R0, done     # n <= 1 → finished
                    ADD  R3, R0, R0       # R3 = product = 0
                    ADD  R4, R1, R0       # R4 = n additions to do
            mul:    ADD  R3, R3, R2       # product += acc
                    ADDI R4, R4, -1
                    BNE  R4, R0, mul
                    ADD  R2, R3, R0       # acc = product
                    ADDI R1, R1, -1       # n--
                    J    outer            # jump: 1 squashed fetch
            done:   SW   R2, result(R0)
                    HALT
            """),

        new ExampleProgram("Bubble sort", "Sorts 8 signed words in place; many loads, stores and data-dependent branches.", """
            # ---------------------------------------------------------------
            # Bubble sort of 8 signed words (ascending).
            # Watch memory at address 0x0000 change as elements are swapped.
            # ---------------------------------------------------------------
            .data
            arr:    .word 29, 3, 17, -8, 42, 0, 11, 5

            .text
                    ADDI R1, R0, 7        # R1 = passes left (n - 1)
            outer:  ADDI R2, R0, arr      # R2 = &arr[0]
                    ADD  R3, R1, R0       # R3 = comparisons this pass
            inner:  LW   R4, 0(R2)        # a = arr[j]
                    LW   R5, 4(R2)        # b = arr[j+1]
                    SLT  R6, R5, R4       # load-use on R5: R6 = (b < a)
                    BEQ  R6, R0, noswap
                    SW   R5, 0(R2)        # swap a and b
                    SW   R4, 4(R2)
            noswap: ADDI R2, R2, 4
                    ADDI R3, R3, -1
                    BNE  R3, R0, inner
                    ADDI R1, R1, -1
                    BNE  R1, R0, outer
                    HALT
            """),

        new ExampleProgram("Load-use hazard demo", "Every kind of data dependency next to a load, plus plain RAW chains.", """
            # ---------------------------------------------------------------
            # Load-use hazard demo. Step with F10 and watch the hazard
            # detection unit (ID) and the forwarding paths (EX).
            # Toggle forwarding off to see how many more stalls appear.
            # ---------------------------------------------------------------
            .data
            vals:   .word 10, 20, 30, 40

            .text
                    ADDI R1, R0, vals
                    LW   R2, 0(R1)        # load ...
                    ADD  R3, R2, R2       # ... used immediately: 1 bubble even with forwarding
                    LW   R4, 4(R1)        # load ...
                    NOP                   # independent slot filler: no stall
                    ADD  R5, R4, R3       # R4 forwarded MEM/WB → EX, R3 from register file
                    LW   R6, 8(R1)
                    SW   R6, 12(R1)       # store data depends on the load: stall + forward
                    SUB  R7, R5, R6       # R6 forwarded MEM/WB → EX
                    ADD  R8, R7, R7       # back-to-back RAW: EX/MEM → EX
                    XOR  R9, R8, R7       # R8 from EX/MEM, R7 from MEM/WB
                    HALT
            """),

        new ExampleProgram("Cache stress (strided)", "Stride-64 accesses conflict in a direct-mapped cache; try 4-way or fully associative.", """
            # ---------------------------------------------------------------
            # Cache stress: 16 accesses with a 64-byte stride, done twice.
            # With the default 256 B direct-mapped cache (16 B blocks, 16 sets)
            # every address maps to sets 0, 4, 8 or 12 → constant conflict
            # misses. Switch to 4-way or fully associative and the second
            # pass hits every time. Also compare write-back vs write-through.
            # ---------------------------------------------------------------
            .equ STRIDE, 64
            .equ COUNT, 16
            .data
            buf:    .space 1024

            .text
                    ADDI R1, R0, buf      # fill pass: buf[i * STRIDE] = i
                    ADDI R2, R0, COUNT
                    ADD  R6, R0, R0
            fill:   SW   R6, 0(R1)
                    ADDI R6, R6, 1
                    ADDI R1, R1, STRIDE
                    ADDI R2, R2, -1
                    BNE  R2, R0, fill
                    ADDI R5, R0, 2        # two read passes
            pass:   ADDI R1, R0, buf
                    ADDI R2, R0, COUNT
                    ADD  R4, R0, R0
            walk:   LW   R3, 0(R1)
                    ADD  R4, R4, R3       # R4 = 0 + 1 + ... + 15 = 120
                    ADDI R1, R1, STRIDE
                    ADDI R2, R2, -1
                    BNE  R2, R0, walk
                    ADDI R5, R5, -1
                    BNE  R5, R0, pass
                    HALT
            """),

        new ExampleProgram("Forwarding chain", "A chain of back-to-back dependencies; compare forwarding on and off.", """
            # ---------------------------------------------------------------
            # Every instruction depends on the one before it.
            # With forwarding: CPI close to 1. Without: 2 stalls per pair.
            # ---------------------------------------------------------------
                    ADDI R1, R0, 3
                    ADD  R2, R1, R1       # 6
                    ADD  R3, R2, R1       # 9
                    SUB  R4, R3, R2       # 3
                    AND  R5, R4, R3       # 1
                    OR   R6, R5, R4       # 3
                    XOR  R7, R6, R3       # 10
                    SLT  R8, R4, R7       # 1  (3 < 10)
                    SUB  R9, R0, R7       # -10
                    SLT  R10, R9, R0      # 1  (negative)
                    HALT
            """),

        new ExampleProgram("Branch prediction", "A loop with an if-else: compare stall, predict not-taken and predict taken.", """
            # ---------------------------------------------------------------
            # Counts even and odd numbers in 0..15 with an if/else in a loop.
            # The loop branch is mostly taken, the inner branch alternates.
            # Compare the three branch policies in the statistics report.
            # ---------------------------------------------------------------
                    ADDI R1, R0, 16       # i = 16
                    ADD  R2, R0, R0       # evens
                    ADD  R3, R0, R0       # odds
                    ADDI R5, R0, 1        # mask
            loop:   ADDI R1, R1, -1
                    AND  R4, R1, R5       # R4 = i & 1
                    BEQ  R4, R0, even
                    ADDI R3, R3, 1        # odd++
                    J    next
            even:   ADDI R2, R2, 1        # even++
            next:   BNE  R1, R0, loop
                    HALT
            """),

        new ExampleProgram("ALU flags & overflow", "Signed overflow, carries and the flags; open the ALU tab while stepping.", """
            # ---------------------------------------------------------------
            # Interesting ALU cases. Open the ALU tab and step with F10 to see
            # the carry chain and how Z, N, C and V are produced.
            # ---------------------------------------------------------------
                    ADDI R1, R0, 1
                    ADDI R2, R0, 30       # 30 doublings → R1 = 2^30 = 0x40000000
            dbl:    ADD  R1, R1, R1
                    ADDI R2, R2, -1
                    BNE  R2, R0, dbl
                    ADD  R3, R1, R1       # 0x40000000 + 0x40000000 = 0x80000000: V = 1, N = 1
                    ADDI R4, R0, -1       # 0xFFFFFFFF
                    ADDI R5, R0, 1
                    ADD  R6, R4, R5       # carry out of bit 31: C = 1, Z = 1
                    SUB  R7, R5, R4       # 1 - (-1) = 2, borrow → C = 0
                    SUB  R8, R3, R5       # 0x80000000 - 1: signed overflow, V = 1
                    SLT  R9, R3, R5       # 0x80000000 is negative → 1
                    XOR  R10, R4, R5      # 0xFFFFFFFE
                    HALT
            """),
    };
}
