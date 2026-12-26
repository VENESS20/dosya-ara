using System.Buffers;
using System.Runtime.ExceptionServices;

namespace DosyaAra.Core.Index;

/// <summary>Snapshot-independent numeric search orders. Paths and names never change for existing IDs.</summary>
internal sealed class IndexPathOrder
{
    internal int[] Order { get; }
    internal int[] Ranks { get; }
    internal int[]? Groups { get; }
    internal int[] LengthOrder { get; }
    internal int[] LengthOffsets { get; }
    internal long StorageBytes => ((long)Order.Length + Ranks.Length + (Groups?.Length ?? 0)
        + LengthOrder.Length + LengthOffsets.Length) * sizeof(int);

    private IndexPathOrder(int[] order, int[] ranks, int[]? groups, int[] lengthOrder, int[] lengthOffsets)
        => (Order, Ranks, Groups, LengthOrder, LengthOffsets) = (order, ranks, groups, lengthOrder, lengthOffsets);

    internal static IndexPathOrder Build(CompactFileIndex index, IndexPathOrder? previous,
        IUserStateProvider? state, CancellationToken token, int workers = 1)
    {
        BackgroundGate.Wait(state, token);
        if (previous is not null && previous.Order.Length == index.Count) return previous;
        int oldCount = previous is not null && previous.Order.Length < index.Count ? previous.Order.Length : 0;
        var tail = GC.AllocateUninitializedArray<int>(index.Count - oldCount);
        for (int i = 0; i < tail.Length; i++) tail[i] = oldCount + i;
        try { ParallelSorter.Sort(tail, tail.Length, () => new PathComparer(index, state, token), workers, token); }
        catch (InvalidOperationException ex) when (ex.InnerException is OperationCanceledException)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
        return oldCount == 0 ? Complete(index, tail, state, token, workers) : Extend(index, previous!, tail, state, token);
    }

    private static IndexPathOrder Complete(CompactFileIndex index, int[] order, IUserStateProvider? state, CancellationToken token, int workers)
    {
        int[] ranks = MakeRanks(order, state, token);
        // Equal neighbours are rare (case-only twins, re-created entries); test pairs in blocks, then number groups.
        const int Block = 16384;
        var equal = new System.Collections.Concurrent.ConcurrentBag<int>();
        ParallelSorter.For((order.Length + Block - 1) / Block, workers, token, block =>
        {
            var comparer = new PathComparer(index, state, token);
            int end = Math.Min(order.Length, (block + 1) * Block);
            for (int rank = Math.Max(1, block * Block); rank < end; rank++)
                if (Equal(index, comparer, order[rank - 1], order[rank])) equal.Add(rank);
        });
        int[]? groups = null;
        if (!equal.IsEmpty)
        {
            groups = (int[])ranks.Clone();
            // Ascending ranks let every member inherit its predecessor's first rank.
            foreach (int rank in equal.Order()) groups[order[rank]] = groups[order[rank - 1]];
        }
        return Complete(index, order, ranks, groups, state, token);
    }

    /// <summary>Merge a small sorted tail. Existing pairs never need another path comparison.</summary>
    private static IndexPathOrder Extend(CompactFileIndex index, IndexPathOrder previous, int[] tail,
        IUserStateProvider? state, CancellationToken token)
    {
        var comparer = new PathComparer(index, state, token);
        int oldCount = previous.Order.Length, consumed = 0, output = 0;
        var order = GC.AllocateUninitializedArray<int>(index.Count);
        var positions = new int[tail.Length]; // final rank of each tail entry
        for (int i = 0; i < tail.Length; i++)
        {
            int lo = consumed, hi = oldCount;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (comparer.Compare(previous.Order[mid], tail[i]) < 0) lo = mid + 1;
                else hi = mid;
            }
            Copy(previous.Order, consumed, order, output, lo - consumed, state, token);
            output += lo - consumed; consumed = lo;
            positions[i] = output; order[output++] = tail[i];
        }
        Copy(previous.Order, consumed, order, output, oldCount - consumed, state, token);

        // Ranks before the first insertion are unchanged.
        var ranks = GC.AllocateUninitializedArray<int>(order.Length);
        Copy(previous.Ranks, 0, ranks, 0, oldCount, state, token);
        for (int rank = positions.Length == 0 ? order.Length : positions[0]; rank < order.Length; rank++)
        {
            if ((rank & 1023) == 0) BackgroundGate.Wait(state, token);
            ranks[order[rank]] = rank;
        }

        // Only pairs touching a new entry are compared; old pairs keep their previous group relation.
        var joined = new HashSet<int>();
        foreach (int position in positions)
        {
            if (position > 0 && Equal(index, comparer, order[position - 1], order[position])) joined.Add(position);
            if (position + 1 < order.Length && Equal(index, comparer, order[position], order[position + 1])) joined.Add(position + 1);
        }
        int[]? groups = null;
        if (previous.Groups is { } old)
        {
            groups = GC.AllocateUninitializedArray<int>(order.Length);
            int first = 0;
            for (int rank = 0; rank < order.Length; rank++)
            {
                if ((rank & 1023) == 0) BackgroundGate.Wait(state, token);
                int id = order[rank], before = rank == 0 ? -1 : order[rank - 1];
                bool same = joined.Contains(rank) || (before >= 0 && before < oldCount && id < oldCount && old[before] == old[id]);
                if (!same) first = rank;
                groups[id] = first;
            }
        }
        else if (joined.Count > 0)
        {
            groups = (int[])ranks.Clone();
            foreach (int rank in joined.Order()) groups[order[rank]] = groups[order[rank - 1]];
        }

        // Insert each new entry into its name-length bucket, whose entries are ordered by path rank.
        int maximum = previous.LengthOffsets.Length - 2;
        foreach (int id in tail) maximum = Math.Max(maximum, index.RecordUnchecked(id).NameLength);
        var added = new int[maximum + 2];
        foreach (int id in tail) added[index.RecordUnchecked(id).NameLength + 1]++;
        var offsets = new int[maximum + 2];
        for (int length = 1; length < offsets.Length; length++)
        {
            added[length] += added[length - 1];
            offsets[length] = previous.LengthOffsets[Math.Min(length, previous.LengthOffsets.Length - 1)] + added[length];
        }
        // Tail is already in rank order; a stable sort by length gives insertion order.
        var byLength = tail.OrderBy(id => index.RecordUnchecked(id).NameLength).ToArray();
        var lengthOrder = GC.AllocateUninitializedArray<int>(order.Length);
        consumed = output = 0;
        foreach (int id in byLength)
        {
            int length = index.RecordUnchecked(id).NameLength, limit = previous.LengthOffsets.Length - 1;
            int lo = Math.Max(consumed, previous.LengthOffsets[Math.Min(length, limit)]), hi = previous.LengthOffsets[Math.Min(length + 1, limit)];
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (ranks[previous.LengthOrder[mid]] < ranks[id]) lo = mid + 1; else hi = mid;
            }
            Copy(previous.LengthOrder, consumed, lengthOrder, output, lo - consumed, state, token);
            output += lo - consumed; consumed = lo; lengthOrder[output++] = id;
        }
        Copy(previous.LengthOrder, consumed, lengthOrder, output, oldCount - consumed, state, token);
        return new(order, ranks, groups, lengthOrder, offsets);
    }

    private static bool Equal(CompactFileIndex index, PathComparer comparer, int a, int b)
    {
        // A root's name is its complete path and may match an ordinary entry's path.
        ref readonly var left = ref index.RecordUnchecked(a); ref readonly var right = ref index.RecordUnchecked(b);
        bool root = left.Parent < 0 || right.Parent < 0;
        return (root || (left.NameLength == right.NameLength && IndexText.Compare(index.GetName(in left), index.GetName(in right)) == 0))
            && comparer.ComparePaths(a, b) == 0;
    }

    internal static IndexPathOrder FromStored(CompactFileIndex index, int[] order, int[]? groups,
        IUserStateProvider? state, CancellationToken token)
    {
        BackgroundGate.Wait(state, token);
        if (order.Length != index.Count || (groups is not null && groups.Length != index.Count))
            throw new InvalidDataException("Yol sıralama boyutu geçersiz.");
        var ranks = MakeRanks(order, state, token);
        if (groups is not null)
        {
            int previousGroup = -1;
            for (int rank = 0; rank < order.Length; rank++)
            {
                if ((rank & 1023) == 0) BackgroundGate.Wait(state, token);
                int group = groups[order[rank]];
                if ((uint)group > (uint)rank || (group != rank && group != previousGroup))
                    throw new InvalidDataException("Yol eşitlik grubu geçersiz.");
                previousGroup = group;
            }
        }
        return Complete(index, order, ranks, groups, state, token);
    }

    private static int[] MakeRanks(int[] order, IUserStateProvider? state, CancellationToken token)
    {
        var ranks = new int[order.Length];
        // Store rank + 1 during validation so zero marks an unseen ID.
        for (int rank = 0; rank < order.Length; rank++)
        {
            if ((rank & 1023) == 0) BackgroundGate.Wait(state, token);
            int id = order[rank];
            if ((uint)id >= (uint)order.Length || ranks[id] != 0)
                throw new InvalidDataException("Yol sıralaması bir permütasyon değil.");
            ranks[id] = rank + 1;
        }
        for (int id = 0; id < ranks.Length; id++)
        {
            if ((id & 1023) == 0) BackgroundGate.Wait(state, token);
            ranks[id]--;
        }
        return ranks;
    }

    private static IndexPathOrder Complete(CompactFileIndex index, int[] order, int[] ranks,
        int[]? groups, IUserStateProvider? state, CancellationToken token)
    {
        // Lengths are copied out first: random reads then stay inside one small array.
        int maximum = 0; var lengths = GC.AllocateUninitializedArray<int>(index.Count);
        for (int id = 0; id < lengths.Length; id++)
        {
            if ((id & 1023) == 0) BackgroundGate.Wait(state, token);
            maximum = Math.Max(maximum, lengths[id] = index.RecordUnchecked(id).NameLength);
        }
        var offsets = new int[maximum + 2];
        foreach (int length in lengths) offsets[length + 1]++;
        for (int length = 1; length < offsets.Length; length++) offsets[length] += offsets[length - 1];
        var next = (int[])offsets.Clone();
        var lengthOrder = GC.AllocateUninitializedArray<int>(order.Length);
        for (int rank = 0; rank < order.Length; rank++)
        {
            if ((rank & 1023) == 0) BackgroundGate.Wait(state, token);
            int id = order[rank];
            lengthOrder[next[lengths[id]]++] = id;
        }
        return new(order, ranks, groups, lengthOrder, offsets);
    }

    private static void Copy(int[] source, int from, int[] destination, int to, int count,
        IUserStateProvider? state, CancellationToken token)
    {
        for (int copied = 0; copied < count; copied += 65536)
        {
            BackgroundGate.Wait(state, token);
            int chunk = Math.Min(65536, count - copied);
            Array.Copy(source, from + copied, destination, to + copied, chunk);
        }
    }

    // Used only while building; none of its snapshot references or scratch buffers are retained.
    private sealed class PathComparer(CompactFileIndex index, IUserStateProvider? state, CancellationToken token)
        : IComparer<int>
    {
        private int[] leftAncestors = new int[32], rightAncestors = new int[32];
        private int work;

        private void Tick()
        {
            if ((work++ & 1023) == 0) BackgroundGate.Wait(state, token);
        }

        public int Compare(int left, int right)
        {
            int comparison = ComparePaths(left, right);
            return comparison != 0 ? comparison : left.CompareTo(right);
        }

        internal int ComparePaths(int left, int right)
        {
            Tick();
            if (left == right) return 0;
            if (index[left].Parent == index[right].Parent)
                return IndexText.Compare(index.GetName(left), index.GetName(right));
            int lc = Chain(left, ref leftAncestors), rc = Chain(right, ref rightAncestors);
            if (leftAncestors[lc - 1] != rightAncestors[rc - 1]) return CompareFull(left, right);
            while (lc > 0 && rc > 0 && leftAncestors[lc - 1] == rightAncestors[rc - 1])
            {
                Tick(); lc--; rc--;
            }
            if (lc == 0 || rc == 0) return lc.CompareTo(rc);
            int li = lc - 1, ri = rc - 1, lp = 0, rp = 0;
            while (true)
            {
                Tick();
                int a = Next(leftAncestors, ref li, ref lp);
                int b = Next(rightAncestors, ref ri, ref rp);
                if (a != b) return a.CompareTo(b);
                if (a < 0) return 0;
            }
        }

        private int Chain(int id, ref int[] chain)
        {
            int count = 0;
            for (int node = id; node >= 0; node = index[node].Parent)
            {
                Tick();
                if (count == chain.Length) Array.Resize(ref chain, checked(chain.Length * 2));
                chain[count++] = node;
            }
            return count;
        }

        private int Next(int[] chain, ref int component, ref int position)
        {
            if (component < 0) return -1;
            var name = index.GetName(chain[component]);
            if (position < name.Length) return IndexText.Fold(name[position++]);
            component--; position = 0;
            return component >= 0 ? Path.DirectorySeparatorChar : -1;
        }

        private int CompareFull(int left, int right)
        {
            int ll = index.GetPathLength(left), rl = index.GetPathLength(right);
            char[] a = ArrayPool<char>.Shared.Rent(ll), b = ArrayPool<char>.Shared.Rent(rl);
            try
            {
                index.CopyPath(left, a.AsSpan(0, ll));
                index.CopyPath(right, b.AsSpan(0, rl));
                return IndexText.Compare(a.AsSpan(0, ll), b.AsSpan(0, rl));
            }
            finally { ArrayPool<char>.Shared.Return(a); ArrayPool<char>.Shared.Return(b); }
        }
    }
}
