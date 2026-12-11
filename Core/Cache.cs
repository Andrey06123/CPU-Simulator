using System.Buffers.Binary;

namespace CpuSimulator.Core;

/// <summary>Which line of a full set is evicted on a miss.</summary>
public enum ReplacementPolicy
{
    /// <summary>Least recently used.</summary>
    LRU,

    /// <summary>First in, first out (oldest fill).</summary>
    FIFO,

    /// <summary>Pseudo-random (deterministic xorshift so stepping back replays identically).</summary>
    Random,
}

/// <summary>What happens to memory on a store hit.</summary>
public enum WritePolicy
{
    /// <summary>Update only the cache and mark the line dirty; memory is updated on eviction.</summary>
    WriteBack,

    /// <summary>Update the cache (if present) and memory on every store.</summary>
    WriteThrough,
}

/// <summary>What happens on a store miss.</summary>
public enum WriteMissPolicy
{
    /// <summary>Fetch the block into the cache, then perform the write as a hit.</summary>
    WriteAllocate,

    /// <summary>Write straight to memory and leave the cache unchanged.</summary>
    NoWriteAllocate,
}

/// <summary>
/// Geometry and policies of the L1 data cache. All sizes must be powers of two.
/// </summary>
public sealed class CacheConfig
{
    /// <summary>Total data capacity in bytes.</summary>
    public int SizeBytes { get; init; } = 256;

    /// <summary>Block (line) size in bytes.</summary>
    public int BlockSizeBytes { get; init; } = 16;

    /// <summary>Ways per set; 0 means fully associative.</summary>
    public int Associativity { get; init; } = 1;

    public ReplacementPolicy Replacement { get; init; } = ReplacementPolicy.LRU;

    public WritePolicy WritePolicy { get; init; } = WritePolicy.WriteBack;

    public WriteMissPolicy WriteMissPolicy { get; init; } = WriteMissPolicy.WriteAllocate;

    /// <summary>Hit time in cycles (used for AMAT).</summary>
    public int HitTimeCycles { get; init; } = 1;

    /// <summary>Miss penalty in cycles (used for AMAT).</summary>
    public int MissPenaltyCycles { get; init; } = 20;

    /// <summary>Total number of blocks.</summary>
    public int BlockCount => SizeBytes / BlockSizeBytes;

    /// <summary>Effective number of ways.</summary>
    public int Ways => Associativity <= 0 ? BlockCount : Math.Min(Associativity, BlockCount);

    /// <summary>Number of sets.</summary>
    public int SetCount => BlockCount / Ways;

    /// <summary>Bits selecting the byte inside a block.</summary>
    public int OffsetBits => Log2(BlockSizeBytes);

    /// <summary>Bits selecting the set.</summary>
    public int IndexBits => Log2(SetCount);

    /// <summary>Remaining high address bits stored as the tag.</summary>
    public int TagBits => 32 - OffsetBits - IndexBits;

    /// <summary>Short description such as "256 B, 16 B blocks, 2-way, LRU, write-back".</summary>
    public string Describe()
    {
        string assoc = Ways == 1 ? "direct-mapped" : Ways == BlockCount ? "fully associative" : $"{Ways}-way";
        string write = WritePolicy == WritePolicy.WriteBack ? "write-back" : "write-through";
        string alloc = WriteMissPolicy == WriteMissPolicy.WriteAllocate ? "write-allocate" : "no-write-allocate";
        return $"{SizeBytes} B, {BlockSizeBytes} B blocks, {assoc}, {Replacement}, {write}, {alloc}";
    }

    /// <summary>Returns an error message when the configuration is invalid, otherwise null.</summary>
    public string? Validate()
    {
        if (!IsPowerOfTwo(SizeBytes) || SizeBytes < 16) return "Cache size must be a power of two ≥ 16 bytes.";
        if (!IsPowerOfTwo(BlockSizeBytes) || BlockSizeBytes < 4) return "Block size must be a power of two ≥ 4 bytes.";
        if (BlockSizeBytes > SizeBytes) return "Block size cannot exceed the cache size.";
        if (Associativity < 0 || (Associativity > 0 && !IsPowerOfTwo(Associativity))) return "Associativity must be 1, 2, 4, 8 … or 0 (fully associative).";
        if (Associativity > BlockCount) return $"A {SizeBytes} B cache with {BlockSizeBytes} B blocks only has {BlockCount} blocks.";
        if (HitTimeCycles < 1 || MissPenaltyCycles < 0) return "Hit time must be ≥ 1 and miss penalty ≥ 0.";
        return null;
    }

    private static bool IsPowerOfTwo(int v) => v > 0 && (v & (v - 1)) == 0;

    private static int Log2(int v)
    {
        int bits = 0;
        while ((1 << bits) < v) bits++;
        return bits;
    }
}

/// <summary>One cache line (block frame).</summary>
public sealed class CacheLine
{
    public CacheLine(int blockSize) => Data = new byte[blockSize];

    public bool Valid { get; internal set; }

    public bool Dirty { get; internal set; }

    public uint Tag { get; internal set; }

    /// <summary>Block contents.</summary>
    public byte[] Data { get; }

    /// <summary>Access stamp of the last use (LRU).</summary>
    public long LastUsed { get; internal set; }

    /// <summary>Access stamp of the fill (FIFO).</summary>
    public long FilledAt { get; internal set; }

    /// <summary>Reads the word at byte <paramref name="offset"/> of the block.</summary>
    public int ReadWord(int offset) => BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(offset, 4));

    internal void WriteWord(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(Data.AsSpan(offset, 4), value);

    internal CacheLine Clone()
    {
        var c = new CacheLine(Data.Length) { Valid = Valid, Dirty = Dirty, Tag = Tag, LastUsed = LastUsed, FilledAt = FilledAt };
        Buffer.BlockCopy(Data, 0, c.Data, 0, Data.Length);
        return c;
    }
}

/// <summary>Everything that happened during one cache access (immutable, for the UI and the log).</summary>
public sealed record CacheAccessResult(
    long Cycle,
    uint Address,
    bool IsWrite,
    bool Hit,
    uint Tag,
    int Index,
    int Offset,
    int Way,
    int TagBits,
    int IndexBits,
    int OffsetBits,
    int Value,
    bool Allocated,
    bool Evicted,
    uint EvictedTag,
    bool WroteBack,
    bool WroteMemory,
    string Description);

/// <summary>
/// Set-associative L1 data cache that really holds data, so write-back caches produce stale
/// main-memory contents until dirty blocks are evicted.
/// </summary>
/// <remarks>
/// An address is split as <c>TAG | INDEX | OFFSET</c>: the offset selects the byte in the block,
/// the index selects the set and the tag identifies which memory block occupies a way.
/// Direct-mapped is 1 way per set; fully associative is one set containing every block.
/// Timing is not stalled in the pipeline; instead the cache reports an AMAT based on
/// <see cref="CacheConfig.HitTimeCycles"/> and <see cref="CacheConfig.MissPenaltyCycles"/>.
/// </remarks>
public sealed class Cache
{
    private readonly CacheLine[][] _sets;
    private long _stamp;
    private uint _rng = 0x9E3779B9;

    public Cache(CacheConfig config)
    {
        string? error = config.Validate();
        if (error != null) throw new ArgumentException(error, nameof(config));
        Config = config;
        _sets = new CacheLine[config.SetCount][];
        for (int s = 0; s < _sets.Length; s++)
        {
            _sets[s] = new CacheLine[config.Ways];
            for (int w = 0; w < config.Ways; w++) _sets[s][w] = new CacheLine(config.BlockSizeBytes);
        }
    }

    private Cache(CacheConfig config, CacheLine[][] sets)
    {
        Config = config;
        _sets = sets;
    }

    public CacheConfig Config { get; }

    public long ReadHits { get; private set; }
    public long ReadMisses { get; private set; }
    public long WriteHits { get; private set; }
    public long WriteMisses { get; private set; }
    public long WriteBacks { get; private set; }
    public long BlockFetches { get; private set; }
    public long MemoryWrites { get; private set; }

    public long Hits => ReadHits + WriteHits;
    public long Misses => ReadMisses + WriteMisses;
    public long Accesses => Hits + Misses;

    /// <summary>Hit rate in [0, 1]; 0 when there were no accesses.</summary>
    public double HitRate => Accesses == 0 ? 0 : (double)Hits / Accesses;

    /// <summary>Average memory access time = hit time + miss rate × miss penalty.</summary>
    public double Amat => Config.HitTimeCycles + (1 - HitRate) * Config.MissPenaltyCycles * (Accesses == 0 ? 0 : 1);

    /// <summary>Lines of set <paramref name="set"/>.</summary>
    public IReadOnlyList<CacheLine> GetSet(int set) => _sets[set];

    /// <summary>Splits an address into tag, index and offset.</summary>
    public (uint Tag, int Index, int Offset) Split(uint address)
    {
        int offset = (int)(address & (uint)(Config.BlockSizeBytes - 1));
        int index = (int)((address >> Config.OffsetBits) & (uint)(Config.SetCount - 1));
        uint tag = Config.TagBits >= 32 ? address : address >> (Config.OffsetBits + Config.IndexBits);
        return (tag, index, offset);
    }

    /// <summary>
    /// Recency rank of a way within its set: 0 = most recently used, Ways−1 = next victim.
    /// For FIFO the rank is by fill age. Invalid lines return -1.
    /// </summary>
    public int ReplacementRank(int set, int way)
    {
        var line = _sets[set][way];
        if (!line.Valid) return -1;
        bool fifo = Config.Replacement == ReplacementPolicy.FIFO;
        long key = fifo ? line.FilledAt : line.LastUsed;
        return _sets[set].Count(l => l.Valid && (fifo ? l.FilledAt : l.LastUsed) > key);
    }

    /// <summary>Returns the word cached for <paramref name="address"/> if its block is present.</summary>
    public bool TryPeek(uint address, out int value, out bool dirty)
    {
        var (tag, index, offset) = Split(address);
        foreach (var line in _sets[index])
        {
            if (line.Valid && line.Tag == tag)
            {
                value = line.ReadWord(offset & ~3);
                dirty = line.Dirty;
                return true;
            }
        }

        value = 0;
        dirty = false;
        return false;
    }

    /// <summary>Performs a word load through the cache.</summary>
    public CacheAccessResult Read(long cycle, uint address, Memory memory)
    {
        if (!memory.IsValidWordAddress(address)) memory.ReadWord(address); // throws a descriptive exception
        var (tag, index, offset) = Split(address);
        int way = FindWay(index, tag);
        bool hit = way >= 0;
        bool evicted = false, wroteBack = false;
        uint evictedTag = 0;
        if (hit)
        {
            ReadHits++;
        }
        else
        {
            ReadMisses++;
            way = Fill(index, tag, address, memory, out evicted, out evictedTag, out wroteBack);
        }

        var line = _sets[index][way];
        line.LastUsed = ++_stamp;
        int value = line.ReadWord(offset & ~3);
        string description = hit
            ? $"LW 0x{address:X4}: HIT in set {index}, way {way}"
            : $"LW 0x{address:X4}: MISS in set {index} → block fetched into way {way}" + EvictionText(evicted, evictedTag, wroteBack);
        return Result(cycle, address, false, hit, tag, index, offset, way, value, !hit, evicted, evictedTag, wroteBack, false, description);
    }

    /// <summary>Performs a word store through the cache according to the write policies.</summary>
    public CacheAccessResult Write(long cycle, uint address, int value, Memory memory)
    {
        if (!memory.IsValidWordAddress(address)) memory.WriteWord(address, value); // throws a descriptive exception
        var (tag, index, offset) = Split(address);
        int way = FindWay(index, tag);
        bool hit = way >= 0;
        bool evicted = false, wroteBack = false, allocated = false, wroteMemory = false;
        uint evictedTag = 0;
        bool writeBack = Config.WritePolicy == WritePolicy.WriteBack;

        if (hit)
        {
            WriteHits++;
        }
        else
        {
            WriteMisses++;
            if (Config.WriteMissPolicy == WriteMissPolicy.WriteAllocate)
            {
                way = Fill(index, tag, address, memory, out evicted, out evictedTag, out wroteBack);
                allocated = true;
            }
        }

        if (way >= 0)
        {
            var line = _sets[index][way];
            line.WriteWord(offset & ~3, value);
            line.LastUsed = ++_stamp;
            if (writeBack) line.Dirty = true;
        }

        if (!writeBack || way < 0)
        {
            memory.WriteWord(address, value);
            MemoryWrites++;
            wroteMemory = true;
        }

        string policy = writeBack ? "write-back" : "write-through";
        string description;
        if (hit)
            description = $"SW 0x{address:X4}: HIT in set {index}, way {way} ({policy}{(writeBack ? ", line marked dirty" : ", memory updated")})";
        else if (allocated)
            description = $"SW 0x{address:X4}: MISS in set {index} → write-allocate into way {way}" + EvictionText(evicted, evictedTag, wroteBack) +
                          (writeBack ? ", line dirty" : ", memory updated");
        else
            description = $"SW 0x{address:X4}: MISS in set {index} → no-write-allocate, written to memory only";

        return Result(cycle, address, true, hit, tag, index, offset, way, value, allocated, evicted, evictedTag, wroteBack, wroteMemory, description);
    }

    /// <summary>Writes every dirty line back to memory (used to show final memory contents).</summary>
    public int FlushDirty(Memory memory)
    {
        int count = 0;
        for (int s = 0; s < _sets.Length; s++)
        {
            foreach (var line in _sets[s])
            {
                if (!line.Valid || !line.Dirty) continue;
                memory.WriteBlock(BlockAddress(line.Tag, s), line.Data);
                line.Dirty = false;
                WriteBacks++;
                count++;
            }
        }

        return count;
    }

    /// <summary>Returns a deep copy (used for step-back snapshots).</summary>
    public Cache Clone()
    {
        var sets = new CacheLine[_sets.Length][];
        for (int s = 0; s < sets.Length; s++) sets[s] = _sets[s].Select(l => l.Clone()).ToArray();
        return new Cache(Config, sets)
        {
            _stamp = _stamp,
            _rng = _rng,
            ReadHits = ReadHits,
            ReadMisses = ReadMisses,
            WriteHits = WriteHits,
            WriteMisses = WriteMisses,
            WriteBacks = WriteBacks,
            BlockFetches = BlockFetches,
            MemoryWrites = MemoryWrites,
        };
    }

    /// <summary>First byte address of the block with <paramref name="tag"/> in set <paramref name="set"/>.</summary>
    public uint BlockAddress(uint tag, int set)
    {
        int shift = Config.OffsetBits + Config.IndexBits;
        uint high = shift >= 32 ? 0 : tag << shift;
        return high | ((uint)set << Config.OffsetBits);
    }

    private int FindWay(int index, uint tag)
    {
        var set = _sets[index];
        for (int w = 0; w < set.Length; w++)
            if (set[w].Valid && set[w].Tag == tag) return w;
        return -1;
    }

    private int Fill(int index, uint tag, uint address, Memory memory, out bool evicted, out uint evictedTag, out bool wroteBack)
    {
        var set = _sets[index];
        int victim = ChooseVictim(set);
        var line = set[victim];
        evicted = line.Valid;
        evictedTag = line.Tag;
        wroteBack = false;
        if (line.Valid && line.Dirty)
        {
            memory.WriteBlock(BlockAddress(line.Tag, index), line.Data);
            WriteBacks++;
            wroteBack = true;
        }

        uint blockAddress = address & ~(uint)(Config.BlockSizeBytes - 1);
        memory.ReadBlock(blockAddress, line.Data);
        BlockFetches++;
        line.Valid = true;
        line.Dirty = false;
        line.Tag = tag;
        line.FilledAt = ++_stamp;
        line.LastUsed = _stamp;
        return victim;
    }

    private int ChooseVictim(CacheLine[] set)
    {
        for (int w = 0; w < set.Length; w++)
            if (!set[w].Valid) return w;

        switch (Config.Replacement)
        {
            case ReplacementPolicy.FIFO:
                return MinBy(set, l => l.FilledAt);
            case ReplacementPolicy.Random:
                _rng ^= _rng << 13;
                _rng ^= _rng >> 17;
                _rng ^= _rng << 5;
                return (int)(_rng % (uint)set.Length);
            default:
                return MinBy(set, l => l.LastUsed);
        }
    }

    private static int MinBy(CacheLine[] set, Func<CacheLine, long> key)
    {
        int best = 0;
        for (int w = 1; w < set.Length; w++)
            if (key(set[w]) < key(set[best])) best = w;
        return best;
    }

    private static string EvictionText(bool evicted, uint tag, bool wroteBack) =>
        !evicted ? string.Empty : $", evicted tag 0x{tag:X}" + (wroteBack ? " (dirty → written back)" : string.Empty);

    private CacheAccessResult Result(long cycle, uint address, bool isWrite, bool hit, uint tag, int index, int offset, int way, int value,
        bool allocated, bool evicted, uint evictedTag, bool wroteBack, bool wroteMemory, string description) =>
        new(cycle, address, isWrite, hit, tag, index, offset, way, Config.TagBits, Config.IndexBits, Config.OffsetBits, value,
            allocated, evicted, evictedTag, wroteBack, wroteMemory, description);
}
