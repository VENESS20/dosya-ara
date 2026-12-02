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
        IUserStateProvider? state, CancellationToken token)
    {
        BackgroundGate.Wait(state, token);
        if (previous is not null && previous.Order.Length == index.Count) return previous;
        var comparer = new PathComparer(index, state, token);
        int oldCount = previous is not null && previous.Order.Length < index.Count ? previous.Order.Length : 0;
        var tail = new int[index.Count - oldCount];
        for (int i = 0; i < tail.Length; i++)
        {
            if ((i & 1023) == 0) BackgroundGate.Wait(state, token);
            tail[i] = oldCount + i;
        }
        try { Array.Sort(tail, comparer); }
        catch (InvalidOperationException ex) when (ex.InnerException is OperationCanceledException)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }

        int[] order;
        if (oldCount == 0) order = tail;
        else
        {
            order = new int[index.Count];
            int consumed = 0, output = 0;
            for (int i = 0; i < tail.Length; i++)
            {
                if ((i & 1023) == 0) BackgroundGate.Wait(state, token);
                int lo = consumed, hi = oldCount;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (comparer.Compare(previous!.Order[mid], tail[i]) < 0) lo = mid + 1;
                    else hi = mid;
                }
                Copy(previous!.Order, consumed, order, output, lo - consumed, state, token);
                output += lo - consumed;
                consumed = lo;
                order[output++] = tail[i];
            }
            Copy(previous!.Order, consumed, order, output, oldCount - consumed, state, token);
        }

        int[] ranks = MakeRanks(order, state, token);
        int[]? groups = null;
        int first = 0;
        for (int rank = 1; rank < order.Length; rank++)
        {
            if ((rank & 1023) == 0) BackgroundGate.Wait(state, token);
            int a = order[rank - 1], b = order[rank];
            // A root's name is its complete path and may match an ordinary entry's path.
            bool root = index[a].Parent < 0 || index[b].Parent < 0;
            bool equal = (root || IndexText.Compare(index.GetName(a), index.GetName(b)) == 0)
                && comparer.ComparePaths(a, b) == 0;
            if (!equal) { first = rank; continue; }
            if (groups is null)
            {
                groups = new int[ranks.Length];
                Copy(ranks, 0, groups, 0, ranks.Length, state, token);
            }
            groups[b] = first;
        }
        return Complete(index, order, ranks, groups, state, token);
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
        int maximum = 0;
        for (int id = 0; id < index.Count; id++)
        {
            if ((id & 1023) == 0) BackgroundGate.Wait(state, token);
            maximum = Math.Max(maximum, index[id].NameLength);
        }
        var offsets = new int[maximum + 2];
        for (int id = 0; id < index.Count; id++)
        {
            if ((id & 1023) == 0) BackgroundGate.Wait(state, token);
            offsets[index[id].NameLength + 1]++;
        }
        for (int length = 1; length < offsets.Length; length++)
        {
            if ((length & 1023) == 0) BackgroundGate.Wait(state, token);
            offsets[length] += offsets[length - 1];
        }
        var next = new int[offsets.Length];
        Copy(offsets, 0, next, 0, offsets.Length, state, token);
        var lengthOrder = new int[order.Length];
        for (int rank = 0; rank < order.Length; rank++)
        {
            if ((rank & 1023) == 0) BackgroundGate.Wait(state, token);
            int id = order[rank];
            lengthOrder[next[index[id].NameLength]++] = id;
        }
        BackgroundGate.Wait(state, token);
        return new(order, ranks, groups, lengthOrder, offsets);
    }

    private static void Copy(int[] source, int from, int[] destination, int to, int count,
        IUserStateProvider? state, CancellationToken token)
    {
        for (int copied = 0; copied < count; copied += 1024)
        {
            BackgroundGate.Wait(state, token);
            int chunk = Math.Min(1024, count - copied);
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
