using System.Runtime.InteropServices;

namespace DosyaAra.Core.Index;

[Flags]
public enum IndexEntryFlags { None = 0, Directory = 1, Root = 2, Deleted = 4, AsciiName = 8 }

[StructLayout(LayoutKind.Sequential)]
public readonly record struct IndexRecord(int Parent, int NameOffset, int NameLength,
    IndexEntryFlags Flags, long Size, long ModifiedUtcTicks);

/// <summary>Immutable, compact, copy-on-write blocks. Offsets address a shared virtual UTF-16 pool.</summary>
public sealed class CompactFileIndex
{
    internal const int RecordShift = 10, RecordCapacity = 1 << RecordShift;
    internal const int NameShift = 16, NameCapacity = 1 << NameShift;
    internal readonly IndexRecord[][] RecordBlocks;
    internal readonly char[][] NameBlocks;
    internal readonly int LastNameUsed;
    private readonly object pathOrderGate = new();
    private IndexPathOrder? pathOrder;
    internal IndexPathOrder? CachedPathOrder => Volatile.Read(ref pathOrder);
    internal CompactFileIndex(IndexRecord[][] records, char[][] names, int count, int chars, int lastNameUsed, int searchable, int deleted = 0, IndexPathOrder? pathOrder = null)
        => (RecordBlocks, NameBlocks, Count, NameCharacterCount, LastNameUsed, SearchableCount, DeletedCount, this.pathOrder) = (records, names, count, chars, lastNameUsed, searchable, deleted, pathOrder);
    private object lineage = new();
    /// <summary>True when both snapshots come from the same scan, so an entry number means the same file in both.</summary>
    public bool SharesEntriesWith(CompactFileIndex other) => ReferenceEquals(lineage, other.lineage);
    internal object Lineage { get => lineage; init => lineage = value; }
    public int Count { get; }
    public int SearchableCount { get; }
    public int DeletedCount { get; }
    public int NameCharacterCount { get; }
    public long StorageBytes => (long)RecordBlocks.Length * RecordCapacity * 32 + (long)NameBlocks.Length * NameCapacity * 2
        + (RecordBlocks.LongLength + NameBlocks.LongLength) * IntPtr.Size + (CachedPathOrder?.StorageBytes ?? 0);
    public long SharedStorageBytes(CompactFileIndex other)
    {
        long total = 0;
        for (int i = 0; i < Math.Min(RecordBlocks.Length, other.RecordBlocks.Length); i++)
            if (ReferenceEquals(RecordBlocks[i], other.RecordBlocks[i])) total += RecordCapacity * 32;
        for (int i = 0; i < Math.Min(NameBlocks.Length, other.NameBlocks.Length); i++)
            if (ReferenceEquals(NameBlocks[i], other.NameBlocks[i])) total += NameCapacity * 2;
        var cached = CachedPathOrder;
        if (cached is not null && ReferenceEquals(cached, other.CachedPathOrder)) total += cached.StorageBytes;
        return total;
    }
    public void PrepareSearch(CancellationToken token = default, IUserStateProvider? userState = null) => GetPathOrder(userState, token, Environment.ProcessorCount);
    internal IndexPathOrder GetPathOrder(IUserStateProvider? state, CancellationToken token, int workers = 1)
    {
        BackgroundGate.Wait(state, token);
        var cached = CachedPathOrder;
        if (cached is not null && cached.Order.Length == Count) return cached;
        while (!Monitor.TryEnter(pathOrderGate, 50))
        {
            token.ThrowIfCancellationRequested();
            BackgroundGate.Wait(state, token);
            cached = CachedPathOrder;
            if (cached is not null && cached.Order.Length == Count) return cached;
        }
        try
        {
            token.ThrowIfCancellationRequested();
            cached = CachedPathOrder;
            if (cached is null || cached.Order.Length != Count)
            {
                cached = IndexPathOrder.Build(this, cached, state, token, workers);
                Volatile.Write(ref pathOrder, cached);
            }
            return cached;
        }
        finally { Monitor.Exit(pathOrderGate); }
    }
    /// <summary>First ID stored in each name block, plus Count. Names are appended contiguously in ID order.</summary>
    internal int[] NameBlockStarts()
    {
        var starts = new int[NameBlocks.Length + 1]; starts[^1] = Count;
        for (int block = 1; block < NameBlocks.Length; block++)
        {
            int lo = starts[block - 1], hi = Count, target = block << NameShift;
            while (lo < hi) { int mid = lo + (hi - lo) / 2; if (RecordUnchecked(mid).NameOffset < target) lo = mid + 1; else hi = mid; }
            starts[block] = lo;
        }
        return starts;
    }
    internal static bool IsAsciiName(ReadOnlySpan<char> name) => System.Text.Ascii.IsValid(name);
    public IndexRecord this[int id] => (uint)id < (uint)Count ? RecordBlocks[id >> RecordShift][id & (RecordCapacity - 1)] : throw new ArgumentOutOfRangeException(nameof(id));
    internal ref readonly IndexRecord RecordUnchecked(int id) => ref RecordBlocks[id >> RecordShift][id & (RecordCapacity - 1)];
    internal ReadOnlySpan<char> GetName(in IndexRecord record)
        => NameBlocks[record.NameOffset >> NameShift].AsSpan(record.NameOffset & (NameCapacity - 1), record.NameLength);
    public ReadOnlySpan<char> GetName(int id)
    {
        var r = this[id]; return NameBlocks[r.NameOffset >> NameShift].AsSpan(r.NameOffset & (NameCapacity - 1), r.NameLength);
    }
    public int GetPathLength(int id)
    {
        int length = 0;
        for (int node = id; node >= 0; node = this[node].Parent)
        {
            length = checked(length + GetName(node).Length);
            int parent = this[node].Parent;
            if (parent >= 0 && !Path.EndsInDirectorySeparator(GetName(parent))) length++;
        }
        return length;
    }
    public void CopyPath(int id, Span<char> destination)
    {
        int end = GetPathLength(id);
        if (destination.Length < end) throw new ArgumentException("Yol tamponu küçük.", nameof(destination));
        for (int node = id; node >= 0; node = this[node].Parent)
        {
            var name = GetName(node); end -= name.Length; name.CopyTo(destination[end..]);
            int parent = this[node].Parent;
            if (parent >= 0 && !Path.EndsInDirectorySeparator(GetName(parent))) destination[--end] = Path.DirectorySeparatorChar;
        }
    }
    public string GetPath(int id) => string.Create(GetPathLength(id), (Index: this, Id: id),
        static (span, state) => state.Index.CopyPath(state.Id, span));

    internal void WriteData(Stream stream, CancellationToken token = default, IUserStateProvider? userState = null)
    {
        var ordered = GetPathOrder(userState, token);
        using var header = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        header.Write(Count); header.Write(NameCharacterCount); header.Write(NameBlocks.Length); header.Write(LastNameUsed);
        for (int b = 0; b < RecordBlocks.Length; b++)
        {
            BackgroundGate.Wait(userState, token);
            stream.Write(MemoryMarshal.AsBytes(RecordBlocks[b].AsSpan(0, Math.Min(RecordCapacity, Count - b * RecordCapacity))));
        }
        for (int b = 0; b < NameBlocks.Length; b++)
        {
            BackgroundGate.Wait(userState, token);
            stream.Write(MemoryMarshal.AsBytes(NameBlocks[b].AsSpan(0, b == NameBlocks.Length - 1 ? LastNameUsed : NameCapacity)));
        }
        header.Write(ordered.Order.Length); header.Write(ordered.Groups?.Length ?? -1);
        WriteIntegers(stream, ordered.Order, token, userState);
        if (ordered.Groups is not null) WriteIntegers(stream, ordered.Groups, token, userState);
    }
    private static void WriteIntegers(Stream stream, int[] values, CancellationToken token, IUserStateProvider? userState)
    {
        for (int offset = 0; offset < values.Length; offset += 1024)
        {
            BackgroundGate.Wait(userState, token);
            stream.Write(MemoryMarshal.AsBytes(values.AsSpan(offset, Math.Min(1024, values.Length - offset))));
        }
    }
    private static int[] ReadIntegers(Stream stream, int count, CancellationToken token, IUserStateProvider? userState)
    {
        var values = new int[count];
        for (int offset = 0; offset < count; offset += 1024)
        {
            BackgroundGate.Wait(userState, token);
            stream.ReadExactly(MemoryMarshal.AsBytes(values.AsSpan(offset, Math.Min(1024, count - offset))));
        }
        return values;
    }
    private void Validate(int id)
    {
        var r = this[id]; int block = r.NameOffset >> NameShift, offset = r.NameOffset & (NameCapacity - 1);
        bool root = (r.Flags & IndexEntryFlags.Root) != 0;
        if (r.NameOffset < 0 || block >= NameBlocks.Length || r.NameLength < 1 || r.NameLength > NameCapacity ||
            (long)offset + r.NameLength > (block == NameBlocks.Length - 1 ? LastNameUsed : NameCapacity) || r.Size < 0 ||
            r.ModifiedUtcTicks < 0 || r.ModifiedUtcTicks > DateTime.MaxValue.Ticks ||
            (r.Flags & ~(IndexEntryFlags.Directory | IndexEntryFlags.Root | IndexEntryFlags.Deleted | IndexEntryFlags.AsciiName)) != 0 ||
            (root ? r.Parent != -1 || (r.Flags & IndexEntryFlags.Directory) == 0 : r.Parent < 0 || r.Parent >= id || (this[r.Parent].Flags & IndexEntryFlags.Directory) == 0))
            throw new InvalidDataException("Dizin kaydı geçersiz.");
        // Block scans rely on contiguous names; the only gap is the unused end of a full block.
        long expected = id == 0 ? 0 : (long)this[id - 1].NameOffset + this[id - 1].NameLength;
        if (r.NameOffset != expected && !(offset == 0 && block == (expected + NameCapacity - 1) >> NameShift))
            throw new InvalidDataException("Ad havuzu sırası geçersiz.");
        var name = GetName(in r);
        if (name.Contains('\0') || (root ? !Path.IsPathFullyQualified(name) || name.StartsWith(@"\\") : name.IndexOfAny('\\', '/') >= 0 || name.SequenceEqual(".") || name.SequenceEqual("..")))
            throw new InvalidDataException("Dizin adı geçersiz.");
        if (((r.Flags & IndexEntryFlags.AsciiName) != 0) != IsAsciiName(name))
            throw new InvalidDataException("Dizin adı ASCII bayrağı geçersiz.");
    }
    internal static CompactFileIndex ReadData(Stream stream, CancellationToken token = default, IUserStateProvider? userState = null)
    {
        using var header = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int count = header.ReadInt32(), chars = header.ReadInt32(), nameCount = header.ReadInt32(), lastUsed = header.ReadInt32();
        if (count < 0 || count > 8_000_000 || chars < 0 || nameCount < 0 || nameCount > 4096 || lastUsed < 0 || lastUsed > NameCapacity ||
            (count == 0 ? chars != 0 || nameCount != 0 || lastUsed != 0 : chars == 0 || nameCount == 0 || lastUsed == 0))
            throw new InvalidDataException("Dizin boyut başlığı geçersiz.");
        long bytes = (long)count * 36 + 8 + (nameCount == 0 ? 0 : (long)(nameCount - 1) * NameCapacity * 2 + lastUsed * 2L);
        if (bytes > 512_000_000 || (stream.CanSeek && bytes > stream.Length - stream.Position)) throw new InvalidDataException("Eksik veya aşırı büyük dizin.");
        var records = new IndexRecord[(count + RecordCapacity - 1) / RecordCapacity][];
        for (int b = 0; b < records.Length; b++)
        {
            BackgroundGate.Wait(userState, token); records[b] = new IndexRecord[RecordCapacity];
            stream.ReadExactly(MemoryMarshal.AsBytes(records[b].AsSpan(0, Math.Min(RecordCapacity, count - b * RecordCapacity))));
        }
        var names = new char[nameCount][];
        for (int b = 0; b < names.Length; b++)
        {
            BackgroundGate.Wait(userState, token); names[b] = new char[NameCapacity];
            stream.ReadExactly(MemoryMarshal.AsBytes(names[b].AsSpan(0, b == names.Length - 1 ? lastUsed : NameCapacity)));
        }
        long actualChars = 0; int searchable = 0, deleted = 0;
        var index = new CompactFileIndex(records, names, count, chars, lastUsed, 0);
        ParallelSorter.For(records.Length, count < 16_384 ? 1 : Environment.ProcessorCount, token, b =>
        {
            BackgroundGate.Wait(userState, token);
            int end = Math.Min(count, (b + 1) * RecordCapacity), found = 0, removed = 0; long characters = 0;
            for (int id = b * RecordCapacity; id < end; id++)
            {
                index.Validate(id);
                ref readonly var r = ref index.RecordUnchecked(id); characters += r.NameLength;
                if ((r.Flags & IndexEntryFlags.Deleted) != 0) removed++;
                if ((r.Flags & (IndexEntryFlags.Root | IndexEntryFlags.Deleted)) == 0) found++;
            }
            Interlocked.Add(ref actualChars, characters); Interlocked.Add(ref searchable, found); Interlocked.Add(ref deleted, removed);
        });
        if (actualChars != chars) throw new InvalidDataException("Ad havuzu sayacı geçersiz.");
        int orderCount = header.ReadInt32(), groupCount = header.ReadInt32();
        if (orderCount != count || (groupCount != -1 && groupCount != count))
            throw new InvalidDataException("Yol sıralama boyutu geçersiz.");
        long orderBytes = ((long)orderCount + Math.Max(0, groupCount)) * sizeof(int);
        if (bytes + Math.Max(0, groupCount) * 4L > 512_000_000 ||
            (stream.CanSeek && orderBytes > stream.Length - stream.Position))
            throw new InvalidDataException("Eksik veya aşırı büyük yol sıralaması.");
        int[] order = ReadIntegers(stream, orderCount, token, userState);
        int[]? groups = groupCount < 0 ? null : ReadIntegers(stream, groupCount, token, userState);
        var result = new CompactFileIndex(records, names, count, chars, lastUsed, searchable, deleted);
        result.pathOrder = IndexPathOrder.FromStored(result, order, groups, userState, token);
        return result;
    }
}

internal readonly record struct PendingEntry(int NameStart, int NameLength, IndexEntryFlags Flags, long Size, long ModifiedUtcTicks);

/// <summary>Append or edit staging. Unchanged blocks stay shared with immutable readers.</summary>
public sealed class IndexSnapshotBuilder
{
    private readonly List<IndexRecord[]> records;
    private readonly List<char[]> names;
    private readonly HashSet<int> ownedRecords = new(), ownedNames = new();
    private int count, chars, lastNameUsed, searchable, deleted;
    private bool sealedSnapshot;
    /// <summary>Read at Build: the basis often gets its order only after this builder was created.</summary>
    private readonly CompactFileIndex? basis;
    private readonly object lineage;
    private readonly object gate = new();
    public IndexSnapshotBuilder() { records = new(); names = new(); lineage = new(); }
    public IndexSnapshotBuilder(CompactFileIndex basis)
    {
        ArgumentNullException.ThrowIfNull(basis);
        records = new(basis.RecordBlocks); names = new(basis.NameBlocks);
        (count, chars, lastNameUsed, searchable) = (basis.Count, basis.NameCharacterCount, basis.LastNameUsed, basis.SearchableCount);
        deleted = basis.DeletedCount;
        this.basis = basis; lineage = basis.Lineage;
    }
    internal int Count => Volatile.Read(ref count);
    internal IndexRecord Record(int id) => (uint)id < (uint)count ? records[id >> CompactFileIndex.RecordShift][id & (CompactFileIndex.RecordCapacity - 1)] : throw new ArgumentOutOfRangeException(nameof(id));
    internal ReadOnlySpan<char> Name(int id) { var r = Record(id); return names[r.NameOffset >> CompactFileIndex.NameShift].AsSpan(r.NameOffset & (CompactFileIndex.NameCapacity - 1), r.NameLength); }
    public int AddRoot(string path, DateTime modifiedUtc = default)
        => Add(-1, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), 0, modifiedUtc, IndexEntryFlags.Directory | IndexEntryFlags.Root);
    public int Add(int parent, ReadOnlySpan<char> name, long size, DateTime modifiedUtc, IndexEntryFlags flags = IndexEntryFlags.None)
    {
        lock (gate)
        {
            CheckOpen();
            if (name.IsEmpty || name.Length > CompactFileIndex.NameCapacity || size < 0) throw new ArgumentException("Ad/boyut geçersiz.");
            flags &= ~IndexEntryFlags.AsciiName;
            if (CompactFileIndex.IsAsciiName(name)) flags |= IndexEntryFlags.AsciiName;
            bool root = (flags & IndexEntryFlags.Root) != 0;
            if (root ? parent != -1 || (flags & IndexEntryFlags.Directory) == 0 : (uint)parent >= (uint)count ||
                (Record(parent).Flags & (IndexEntryFlags.Directory | IndexEntryFlags.Deleted)) != IndexEntryFlags.Directory ||
                name.IndexOfAny('\\', '/') >= 0 || name.SequenceEqual(".") || name.SequenceEqual("..")) throw new ArgumentException("Geçersiz üst dizin veya girdi adı.");
            if (names.Count == 0 || lastNameUsed + name.Length > CompactFileIndex.NameCapacity)
            {
                names.Add(new char[CompactFileIndex.NameCapacity]); ownedNames.Add(names.Count - 1); lastNameUsed = 0;
            }
            int nb = names.Count - 1;
            if (ownedNames.Add(nb)) names[nb] = (char[])names[nb].Clone();
            int offset = checked((nb << CompactFileIndex.NameShift) + lastNameUsed);
            name.CopyTo(names[nb].AsSpan(lastNameUsed)); lastNameUsed += name.Length; chars = checked(chars + name.Length);
            int id = count++;
            int rb = id >> CompactFileIndex.RecordShift;
            if (rb == records.Count) { records.Add(new IndexRecord[CompactFileIndex.RecordCapacity]); ownedRecords.Add(rb); }
            Write(id, new(parent, offset, name.Length, flags, size, modifiedUtc.ToUniversalTime().Ticks));
            if ((flags & (IndexEntryFlags.Root | IndexEntryFlags.Deleted)) == 0) searchable++;
            if ((flags & IndexEntryFlags.Deleted) != 0) deleted++;
            return id;
        }
    }
    /// <summary>Adds one directory listing under a single lock; returned IDs are consecutive.</summary>
    internal int AddChildren(int parent, List<PendingEntry> entries, ReadOnlySpan<char> names)
    {
        lock (gate)
        {
            int first = count;
            foreach (var entry in entries)
                Add(parent, names.Slice(entry.NameStart, entry.NameLength), entry.Size, new DateTime(entry.ModifiedUtcTicks, DateTimeKind.Utc), entry.Flags);
            return first;
        }
    }
    public void Update(int id, long size, DateTime modifiedUtc)
    {
        lock (gate) { CheckOpen(); if (size < 0) throw new ArgumentOutOfRangeException(nameof(size)); Write(id, Record(id) with { Size = size, ModifiedUtcTicks = modifiedUtc.ToUniversalTime().Ticks }); }
    }
    public void Delete(int id)
    {
        lock (gate)
        {
            CheckOpen(); var r = Record(id);
            if ((r.Flags & IndexEntryFlags.Deleted) != 0) return;
            if ((r.Flags & IndexEntryFlags.Root) == 0) searchable--;
            deleted++;
            Write(id, r with { Flags = r.Flags | IndexEntryFlags.Deleted });
        }
    }
    private void Write(int id, IndexRecord value)
    {
        int block = id >> CompactFileIndex.RecordShift;
        if (ownedRecords.Add(block)) records[block] = (IndexRecord[])records[block].Clone();
        records[block][id & (CompactFileIndex.RecordCapacity - 1)] = value;
    }
    private void CheckOpen() { if (sealedSnapshot) throw new InvalidOperationException("Anlık görüntü kapatıldı."); }
    internal string GetPath(int id)
    {
        lock (gate)
        {
            int length = 0;
            for (int node = id; node >= 0; node = Record(node).Parent)
            {
                length += Name(node).Length; int parent = Record(node).Parent;
                if (parent >= 0 && !Path.EndsInDirectorySeparator(Name(parent))) length++;
            }
            return string.Create(length, (Builder: this, Id: id), static (span, state) =>
            {
                int end = span.Length;
                for (int node = state.Id; node >= 0; node = state.Builder.Record(node).Parent)
                {
                    var name = state.Builder.Name(node); end -= name.Length; name.CopyTo(span[end..]);
                    int parent = state.Builder.Record(node).Parent;
                    if (parent >= 0 && !Path.EndsInDirectorySeparator(state.Builder.Name(parent))) span[--end] = Path.DirectorySeparatorChar;
                }
            });
        }
    }
    public CompactFileIndex Build()
    {
        lock (gate) { CheckOpen(); sealedSnapshot = true; return new(records.ToArray(), names.ToArray(), count, chars, lastNameUsed, searchable, deleted, basis?.CachedPathOrder) { Lineage = lineage }; }
    }
}
