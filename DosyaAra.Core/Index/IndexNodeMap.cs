namespace DosyaAra.Core.Index;

/// <summary>Worker-owned numeric lookup/adjacency; no per-entry strings. Readers never touch this table.</summary>
internal sealed class IndexNodeMap
{
    private readonly IUserStateProvider? userState;
    private readonly CancellationToken token;
    private IndexSnapshotBuilder builder;
    private int[] slots, firstChild, nextSibling;
    private readonly List<int> roots = new();
    private int occupied, live;
    internal bool Changed { get; private set; }
    internal int Count => builder.Count;
    internal IndexNodeMap(CompactFileIndex snapshot, IUserStateProvider? userState = null, CancellationToken token = default)
    {
        builder = new(snapshot);
        this.userState = userState; this.token = token;
        int capacity = 16; while (capacity < snapshot.Count * 2L) capacity = checked(capacity * 2);
        slots = new int[capacity]; firstChild = new int[Math.Max(16, snapshot.Count)]; nextSibling = new int[firstChild.Length];
        Array.Fill(firstChild, -1); Array.Fill(nextSibling, -1);
        for (int id = 0; id < snapshot.Count; id++)
        {
            if ((id & 1023) == 0) BackgroundGate.Wait(userState, token);
            var r = snapshot[id]; if ((r.Flags & IndexEntryFlags.Deleted) != 0) continue;
            if (r.Parent < 0) roots.Add(id);
            else { Link(id, r.Parent); Insert(id); }
        }
    }
    internal IndexRecord Record(int id) => builder.Record(id);
    internal ReadOnlySpan<char> Name(int id) => builder.Name(id);
    internal string PathOf(int id) => builder.GetPath(id);
    internal int FirstChild(int parent) => firstChild[parent];
    internal int NextSibling(int id) => nextSibling[id];
    private static uint Hash(int parent, ReadOnlySpan<char> name)
    {
        uint hash = unchecked(2166136261u ^ (uint)parent);
        foreach (char c in name) hash = unchecked((hash ^ c) * 16777619u);
        return hash;
    }
    internal int Find(int parent, ReadOnlySpan<char> name)
    {
        int slot = (int)(Hash(parent, name) & (uint)(slots.Length - 1));
        while (slots[slot] != 0)
        {
            int id = slots[slot] - 1;
            if (id >= 0 && Record(id).Parent == parent && Name(id).SequenceEqual(name)) return id;
            slot = (slot + 1) & (slots.Length - 1);
        }
        return -1;
    }
    internal int FindPath(ReadOnlySpan<char> path)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        foreach (int root in roots)
        {
            if ((Record(root).Flags & IndexEntryFlags.Deleted) != 0) continue;
            var prefix = Name(root);
            if (!path.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (prefix.Length == path.Length) return root;
            if (!Path.EndsInDirectorySeparator(prefix) && path[prefix.Length] != Path.DirectorySeparatorChar) continue;
            int position = prefix.Length; if (path[position] == Path.DirectorySeparatorChar) position++;
            int current = root;
            while (position < path.Length)
            {
                var tail = path[position..]; int separator = tail.IndexOf(Path.DirectorySeparatorChar);
                var component = separator < 0 ? tail : tail[..separator];
                current = Find(current, component); if (current < 0) break;
                position += component.Length + 1;
            }
            if (current >= 0) return current;
        }
        return -1;
    }
    internal int Add(int parent, ReadOnlySpan<char> name, long size, DateTime modified, IndexEntryFlags flags)
    {
        int id = parent < 0 ? builder.AddRoot(name.ToString(), modified) : builder.Add(parent, name, size, modified, flags);
        EnsureAdjacency(id); Changed = true;
        if (parent < 0) roots.Add(id);
        else
        {
            Link(id, parent);
            if (occupied + 1 > slots.Length * 3 / 4) Rehash(live + 1 > slots.Length / 2 ? checked(slots.Length * 2) : slots.Length);
            Insert(id);
        }
        return id;
    }
    internal void Update(int id, long size, DateTime modified)
    {
        var r = Record(id);
        if (r.Size == size && r.ModifiedUtcTicks == modified.ToUniversalTime().Ticks) return;
        builder.Update(id, size, modified); Changed = true;
    }
    internal void RemoveSubtree(int id)
    {
        if (id < 0 || (Record(id).Flags & IndexEntryFlags.Deleted) != 0) return;
        int parent = Record(id).Parent;
        if (parent >= 0)
        {
            int previous = -1;
            for (int child = firstChild[parent]; child >= 0; child = nextSibling[child])
            {
                if (child == id) { if (previous < 0) firstChild[parent] = nextSibling[child]; else nextSibling[previous] = nextSibling[child]; break; }
                previous = child;
            }
        }
        var pending = new Stack<int>(); pending.Push(id);
        while (pending.TryPop(out int node))
        {
            if ((node & 1023) == 0) BackgroundGate.Wait(userState, token);
            for (int child = firstChild[node]; child >= 0; child = nextSibling[child]) pending.Push(child);
            var r = Record(node);
            if (r.Parent >= 0) RemoveHash(node);
            builder.Delete(node); firstChild[node] = nextSibling[node] = -1;
        }
        Changed = true;
    }
    internal CompactFileIndex Commit()
    {
        var snapshot = builder.Build(); builder = new(snapshot); Changed = false; return snapshot;
    }
    private void EnsureAdjacency(int id)
    {
        if (id < firstChild.Length) return;
        int before = firstChild.Length, length = Math.Max(id + 1, checked(before + before / 2));
        Array.Resize(ref firstChild, length); Array.Resize(ref nextSibling, length);
        Array.Fill(firstChild, -1, before, length - before); Array.Fill(nextSibling, -1, before, length - before);
    }
    private void Link(int id, int parent) { nextSibling[id] = firstChild[parent]; firstChild[parent] = id; }
    private void Insert(int id)
    {
        int slot = (int)(Hash(Record(id).Parent, Name(id)) & (uint)(slots.Length - 1));
        while (slots[slot] > 0) slot = (slot + 1) & (slots.Length - 1);
        if (slots[slot] == 0) occupied++; slots[slot] = id + 1; live++;
    }
    private void RemoveHash(int id)
    {
        int slot = (int)(Hash(Record(id).Parent, Name(id)) & (uint)(slots.Length - 1));
        while (slots[slot] != 0) { if (slots[slot] == id + 1) { slots[slot] = -1; live--; return; } slot = (slot + 1) & (slots.Length - 1); }
    }
    private void Rehash(int capacity)
    {
        var before = slots; slots = new int[capacity]; occupied = live = 0;
        for (int i = 0; i < before.Length; i++) { if ((i & 1023) == 0) BackgroundGate.Wait(userState, token); if (before[i] > 0) Insert(before[i] - 1); }
    }
}
