using System.Buffers.Binary;

namespace CpuSimulator.Core;

/// <summary>Raised when a load or store uses an invalid address.</summary>
public sealed class MemoryAccessException : Exception
{
    public MemoryAccessException(string message) : base(message) { }
}

/// <summary>
/// Byte-addressable, little-endian main data memory (the backing store behind the L1 cache).
/// </summary>
/// <remarks>
/// Instructions live in a separate instruction memory (a Harvard organisation), so this class
/// only stores data. With a write-back cache the contents here can be stale until a dirty
/// block is evicted, which the memory panel visualises.
/// </remarks>
public sealed class Memory
{
    /// <summary>Default data memory size in bytes (4 KiB).</summary>
    public const int DefaultSize = 4096;

    private readonly byte[] _bytes;

    public Memory(int size = DefaultSize)
    {
        if (size <= 0 || size % 4 != 0) throw new ArgumentOutOfRangeException(nameof(size));
        _bytes = new byte[size];
    }

    /// <summary>Size in bytes.</summary>
    public int Size => _bytes.Length;

    /// <summary>Reads an aligned 32-bit word.</summary>
    public int ReadWord(uint address)
    {
        CheckWord(address);
        return BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan((int)address, 4));
    }

    /// <summary>Writes an aligned 32-bit word.</summary>
    public void WriteWord(uint address, int value)
    {
        CheckWord(address);
        BinaryPrimitives.WriteInt32LittleEndian(_bytes.AsSpan((int)address, 4), value);
    }

    /// <summary>Copies <paramref name="destination"/>.Length bytes starting at <paramref name="address"/>.</summary>
    public void ReadBlock(uint address, Span<byte> destination)
    {
        CheckRange(address, destination.Length);
        _bytes.AsSpan((int)address, destination.Length).CopyTo(destination);
    }

    /// <summary>Writes a whole block (used for cache write-backs).</summary>
    public void WriteBlock(uint address, ReadOnlySpan<byte> source)
    {
        CheckRange(address, source.Length);
        source.CopyTo(_bytes.AsSpan((int)address, source.Length));
    }

    /// <summary>Returns true when <paramref name="address"/> is an aligned word inside memory.</summary>
    public bool IsValidWordAddress(uint address) => address % 4 == 0 && address <= (uint)(_bytes.Length - 4);

    /// <summary>Returns a deep copy.</summary>
    public Memory Clone()
    {
        var copy = new Memory(_bytes.Length);
        Buffer.BlockCopy(_bytes, 0, copy._bytes, 0, _bytes.Length);
        return copy;
    }

    private void CheckWord(uint address)
    {
        if (address % 4 != 0)
            throw new MemoryAccessException($"Unaligned word access at 0x{address:X8} (addresses must be multiples of 4).");
        CheckRange(address, 4);
    }

    private void CheckRange(uint address, int length)
    {
        if ((ulong)address + (ulong)length > (ulong)_bytes.Length)
            throw new MemoryAccessException($"Address 0x{address:X8} is outside data memory (0x0000–0x{_bytes.Length - 1:X4}).");
    }
}
