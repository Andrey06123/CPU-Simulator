namespace CpuSimulator.Core;

/// <summary>
/// The 16 general purpose 32-bit registers. R0 is hard-wired to zero: writes to it are ignored.
/// </summary>
/// <remarks>
/// The register file is written in the first half of a clock cycle and read in the second half,
/// so an instruction in ID sees the value written by the instruction in WB during the same cycle.
/// The <see cref="Cpu"/> models this by executing WB before ID within one simulated cycle.
/// </remarks>
public sealed class RegisterFile
{
    /// <summary>Number of architectural registers.</summary>
    public const int Count = 16;

    private readonly int[] _values = new int[Count];

    /// <summary>Reads register <paramref name="index"/>.</summary>
    public int this[int index] => Read(index);

    /// <summary>Reads register <paramref name="index"/>.</summary>
    public int Read(int index)
    {
        if ((uint)index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
        return index == 0 ? 0 : _values[index];
    }

    /// <summary>Writes register <paramref name="index"/>; writes to R0 are discarded.</summary>
    public void Write(int index, int value)
    {
        if ((uint)index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (index != 0) _values[index] = value;
    }

    /// <summary>Copies all register values into a new array.</summary>
    public int[] ToArray() => (int[])_values.Clone();

    /// <summary>Returns a deep copy.</summary>
    public RegisterFile Clone()
    {
        var copy = new RegisterFile();
        Array.Copy(_values, copy._values, Count);
        return copy;
    }
}
