using System.Runtime.InteropServices;

namespace DosyaAra.Core.Index;

[Flags]
public enum IndexEntryFlags { None = 0, Directory = 1, Root = 2 }

[StructLayout(LayoutKind.Sequential)]
public readonly record struct IndexRecord(int Parent, int NameOffset, int NameLength,
    IndexEntryFlags Flags, long Size, long ModifiedUtcTicks);

/// <summary>Immutable records and a single UTF-16 pool. Only root records contain a path.</summary>
public sealed class CompactFileIndex
{
    private readonly IndexRecord[] records;
    private readonly char[] names;
    internal CompactFileIndex(IndexRecord[] records, char[] names, int count, int chars)
        => (this.records, this.names, Count, NameCharacterCount) = (records, names, count, chars);
    public int Count { get; }
    public int NameCharacterCount { get; }
    public long StorageBytes => (long)records.Length * Marshal.SizeOf<IndexRecord>() + (long)names.Length * sizeof(char);
    public IndexRecord this[int id] => (uint)id < (uint)Count ? records[id] : throw new ArgumentOutOfRangeException(nameof(id));
    public ReadOnlySpan<char> GetName(int id) { var r = this[id]; return names.AsSpan(r.NameOffset, r.NameLength); }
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
}

/// <summary>Append-only staging; ownership of its arrays transfers once, without a second index-sized copy.</summary>
public sealed class IndexSnapshotBuilder
{
    private IndexRecord[] records = new IndexRecord[256];
    private char[] names = new char[4096];
    private int count, chars;
    private bool sealedSnapshot;
    private readonly object gate = new();
    public int AddRoot(string path, DateTime modifiedUtc = default)
        => Add(-1, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), 0, modifiedUtc,
            IndexEntryFlags.Directory | IndexEntryFlags.Root);
    public int Add(int parent, ReadOnlySpan<char> name, long size, DateTime modifiedUtc, IndexEntryFlags flags = IndexEntryFlags.None)
    {
        lock (gate)
        {
            if (sealedSnapshot) throw new InvalidOperationException("Anlık görüntü kapatıldı.");
            if (name.IsEmpty || size < 0) throw new ArgumentException("Ad/boyut geçersiz.");
            bool root = (flags & IndexEntryFlags.Root) != 0;
            if (root ? parent != -1 || (flags & IndexEntryFlags.Directory) == 0 :
                (uint)parent >= (uint)count || (records[parent].Flags & IndexEntryFlags.Directory) == 0 ||
                name.IndexOfAny('\\', '/') >= 0 || name.SequenceEqual(".") || name.SequenceEqual(".."))
                throw new ArgumentException("Geçersiz üst dizin veya girdi adı.");
            if (count == records.Length) Array.Resize(ref records, checked(records.Length + records.Length / 2));
            int needed = checked(chars + name.Length);
            if (needed > names.Length) Array.Resize(ref names, Math.Max(needed, checked(names.Length + names.Length / 2)));
            name.CopyTo(names.AsSpan(chars));
            records[count] = new(parent, chars, name.Length, flags, size, modifiedUtc.ToUniversalTime().Ticks);
            chars = needed;
            return count++;
        }
    }
    internal string GetPath(int id)
    {
        lock (gate) return new CompactFileIndex(records, names, count, chars).GetPath(id);
    }
    public CompactFileIndex Build()
    {
        lock (gate)
        {
            if (sealedSnapshot) throw new InvalidOperationException("Anlık görüntü kapatıldı.");
            sealedSnapshot = true;
            return new(records, names, count, chars);
        }
    }
}
