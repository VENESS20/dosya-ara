namespace DosyaAra.Core.Index;

/// <summary>Chunk sort followed by parallel merges (merge-path splits). Comparers must define a total order.</summary>
internal static class ParallelSorter
{
    private const int MinimumChunk = 8192;

    internal static void Sort<T, TComparer>(T[] values, int count, Func<TComparer> comparers, int workers, CancellationToken token)
        where TComparer : IComparer<T>
    {
        int chunks = 1;
        while (chunks * 2 <= workers && count / (chunks * 2) >= MinimumChunk) chunks *= 2;
        if (chunks == 1) { values.AsSpan(0, count).Sort(comparers()); token.ThrowIfCancellationRequested(); return; }
        int Bound(int chunk, int total) => (int)((long)count * chunk / total);
        int parts = chunks;
        For(parts, workers, token, i =>
        {
            int from = Bound(i, parts);
            values.AsSpan(from, Bound(i + 1, parts) - from).Sort(comparers());
        });
        T[] source = values, target = GC.AllocateUninitializedArray<T>(count);
        for (int runs = chunks; runs > 1; runs /= 2)
        {
            int pairs = runs / 2, pieces = Math.Max(1, chunks / pairs), currentRuns = runs;
            T[] from = source, to = target;
            For(pairs * pieces, workers, token, job =>
            {
                int pair = job / pieces, piece = job % pieces;
                int left = Bound(pair * 2, currentRuns), middle = Bound(pair * 2 + 1, currentRuns), right = Bound(pair * 2 + 2, currentRuns);
                var comparer = comparers();
                int start = (int)((long)(right - left) * piece / pieces), end = (int)((long)(right - left) * (piece + 1) / pieces);
                int a = Split(from, left, middle, right, start, comparer), stopA = Split(from, left, middle, right, end, comparer);
                int b = middle + start - (a - left), stopB = middle + end - (stopA - left), output = left + start;
                while (a < stopA && b < stopB) to[output++] = comparer.Compare(from[b], from[a]) < 0 ? from[b++] : from[a++];
                if (a < stopA) Array.Copy(from, a, to, output, stopA - a);
                else if (b < stopB) Array.Copy(from, b, to, output, stopB - b);
            });
            (source, target) = (target, source);
        }
        if (!ReferenceEquals(source, values)) Array.Copy(source, values, count);
    }

    /// <summary>First index in the left run after exactly <paramref name="diagonal"/> merged outputs.</summary>
    private static int Split<T, TComparer>(T[] values, int left, int middle, int right, int diagonal, TComparer comparer)
        where TComparer : IComparer<T>
    {
        int low = Math.Max(0, diagonal - (right - middle)), high = Math.Min(diagonal, middle - left);
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (comparer.Compare(values[middle + diagonal - mid - 1], values[left + mid]) < 0) high = mid;
            else low = mid + 1;
        }
        return left + low;
    }

    internal static void For(int count, int workers, CancellationToken token, Action<int> body)
    {
        token.ThrowIfCancellationRequested();
        if (workers <= 1 || count <= 1) { for (int i = 0; i < count; i++) { token.ThrowIfCancellationRequested(); body(i); } return; }
        try
        {
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = workers }, (i, state) =>
            {
                if (token.IsCancellationRequested) { state.Stop(); return; }
                body(i);
            });
        }
        catch (AggregateException e)
        {
            token.ThrowIfCancellationRequested();
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw();
        }
        token.ThrowIfCancellationRequested();
    }
}
