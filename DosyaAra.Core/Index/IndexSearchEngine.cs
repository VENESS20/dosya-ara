using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace DosyaAra.Core.Index;

public sealed record IndexSearchResult(IReadOnlyList<int> Ids, string? Error = null)
{
    public bool Succeeded => Error is null;
}

/// <summary>
/// Scans the shared name pool block by block on all cores. When a query has a plain literal, whole blocks are
/// searched with vectorized IndexOf and only the hits are mapped back to entries and fully verified.
/// </summary>
public sealed class IndexSearchEngine
{
    private const int SequentialLimit = 16_384;
    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount, 1, 32);

    public IndexSearchResult Search(CompactFileIndex index, IndexQuery query, IndexSort sort = IndexSort.Relevance,
        bool descending = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index); ArgumentNullException.ThrowIfNull(query);
        if (!Enum.IsDefined(sort)) throw new ArgumentOutOfRangeException(nameof(sort));
        cancellationToken.ThrowIfCancellationRequested();
        int workers = index.Count <= SequentialLimit ? 1 : Workers;
        var order = index.GetPathOrder(null, cancellationToken, workers);
        byte[]? scores = sort == IndexSort.Relevance ? ArrayPool<byte>.Shared.Rent(Math.Max(1, index.Count)) : null;
        try
        {
            scores?.AsSpan(0, index.Count).Clear();
            // Leave cores free for regex: competing for them would make its time limit unreliable.
            int scanners = query.Terms.Any(term => term.Kind == TermKind.Regex) ? Math.Max(1, workers / 2) : workers;
            int[]? matches = Match(index, query, scores, scanners, cancellationToken);
            if (matches is null) return new(Array.Empty<int>(), "Regex zaman aşımına uğradı; sorguyu daraltın.");
            var ids = scores is not null
                ? ByRelevance(index, order, query, matches, scores, descending, workers, cancellationToken)
                : BySort(index, order, matches, sort, descending, workers, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new(Array.AsReadOnly(ids));
        }
        finally { if (scores is not null) ArrayPool<byte>.Shared.Return(scores); }
    }

    /// <summary>All matching IDs in unspecified order, or null after a regex timeout.</summary>
    private static int[]? Match(CompactFileIndex index, IndexQuery query, byte[]? scores, int workers, CancellationToken token)
    {
        var plan = new Plan(index, query, scores, token);
        var starts = index.NameBlockStarts(); int blocks = index.NameBlocks.Length;
        var finished = new List<Worker>(); int timedOut = 0;
        try
        {
            if (workers == 1)
            {
                var worker = new Worker(plan); finished.Add(worker);
                try { for (int block = 0; block < blocks; block++) worker.Scan(block, starts[block], starts[block + 1]); }
                catch (RegexMatchTimeoutException) { timedOut = 1; }
            }
            else
                Parallel.For(0, blocks, new ParallelOptions { MaxDegreeOfParallelism = workers }, () => new Worker(plan), (block, state, worker) =>
                {
                    if (token.IsCancellationRequested) { state.Stop(); return worker; }
                    try { worker.Scan(block, starts[block], starts[block + 1]); }
                    catch (RegexMatchTimeoutException) { Volatile.Write(ref timedOut, 1); state.Stop(); }
                    catch (OperationCanceledException) { state.Stop(); }
                    return worker;
                }, worker => { lock (finished) finished.Add(worker); });
            token.ThrowIfCancellationRequested();
            if (timedOut != 0) return null;
            var result = GC.AllocateUninitializedArray<int>(finished.Sum(w => w.Count)); int output = 0;
            foreach (var worker in finished) { worker.Ids.CopyTo(result.AsSpan(output)); output += worker.Count; }
            return result;
        }
        finally { foreach (var worker in finished) worker.Dispose(); plan.Dispose(); }
    }

    private static int[] ByRelevance(CompactFileIndex index, IndexPathOrder order, IndexQuery query, int[] matches, byte[] scores,
        bool descending, int workers, CancellationToken token)
    {
        if (matches.Length <= index.Count / 16)
        {
            // Few hits: order packed (prefix score, name length, path rank) keys instead of walking the whole index.
            var keys = GC.AllocateUninitializedArray<ulong>(matches.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                int id = matches[i], score = scores[id] - 1, length = index.RecordUnchecked(id).NameLength;
                ulong first = (ulong)(descending ? score : query.RankingTerms.Length - score);
                ulong second = (ulong)(descending ? CompactFileIndex.NameCapacity - length : length);
                keys[i] = first << 48 | second << 31 | (uint)order.Ranks[id];
            }
            ParallelSorter.Sort(keys, keys.Length, static () => Comparer<ulong>.Default, workers, token);
            for (int i = 0; i < keys.Length; i++) matches[i] = order.Order[(int)(keys[i] & int.MaxValue)];
            return matches;
        }
        // Many hits: stable counting partition over the cached length/path order.
        var counts = new int[129];
        foreach (int id in matches) counts[scores[id] - 1]++;
        var offsets = new int[129]; int output = 0;
        for (int bucket = 0; bucket <= query.RankingTerms.Length; bucket++)
        {
            int score = descending ? bucket : query.RankingTerms.Length - bucket;
            offsets[score] = output; output += counts[score];
        }
        var ids = matches; // every entry is overwritten below; membership now lives in scores
        if (!descending) Place(order.LengthOrder);
        else
            // Reverse lengths, retaining ascending path and ID inside each group.
            for (int length = order.LengthOffsets.Length - 2; length >= 0; length--)
                Place(order.LengthOrder.AsSpan(order.LengthOffsets[length]..order.LengthOffsets[length + 1]));
        return ids;

        void Place(ReadOnlySpan<int> entries)
        {
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < entries.Length; i++)
            {
                if ((i & 65535) == 65535) token.ThrowIfCancellationRequested();
                int id = entries[i], score = scores[id]; if (score != 0) ids[offsets[score - 1]++] = id;
            }
        }
    }

    private static int[] BySort(CompactFileIndex index, IndexPathOrder order, int[] matches, IndexSort sort, bool descending,
        int workers, CancellationToken token)
    {
        const int Chunk = 32_768;
        var keys = GC.AllocateUninitializedArray<SortKey>(matches.Length);
        var groups = order.Groups ?? order.Ranks;
        ParallelSorter.For((matches.Length + Chunk - 1) / Chunk, workers, token, chunk =>
        {
            for (int i = chunk * Chunk; i < Math.Min(matches.Length, (chunk + 1) * Chunk); i++)
            {
                int id = matches[i]; ref readonly var entry = ref index.RecordUnchecked(id);
                ulong next = sort == IndexSort.Name && entry.NameLength > 4 ? NamePrefix(index.GetName(in entry)[4..]) : 0;
                ulong key = sort switch
                {
                    IndexSort.Name => NamePrefix(index.GetName(in entry)),
                    IndexSort.Path => (ulong)groups[id],
                    IndexSort.Size => (ulong)entry.Size,
                    _ => (ulong)entry.ModifiedUtcTicks
                };
                keys[i] = new(descending ? ~key : key, descending ? ~next : next, order.Ranks[id]);
            }
        });
        var names = sort == IndexSort.Name ? index : null;
        ParallelSorter.Sort(keys, keys.Length, () => new KeyComparer(names, order.Order, descending), workers, token);
        for (int i = 0; i < keys.Length; i++) matches[i] = order.Order[keys[i].Rank];
        return matches;
    }
    /// <summary>Up to four folded UTF-16 units. Names never contain NUL, so padding sorts shorter names first.</summary>
    private static ulong NamePrefix(ReadOnlySpan<char> name)
    {
        ulong key = 0;
        for (int i = 0; i < 4; i++) key = key << 16 | (i < name.Length ? IndexText.Fold(name[i]) : '\0');
        return key;
    }
    private readonly record struct SortKey(ulong Value, ulong Next, int Rank);
    private readonly struct KeyComparer(CompactFileIndex? names, int[] order, bool descending) : IComparer<SortKey>
    {
        public int Compare(SortKey x, SortKey y)
        {
            int cmp = x.Value.CompareTo(y.Value);
            if (cmp == 0) cmp = x.Next.CompareTo(y.Next);
            if (cmp == 0 && names is not null && x.Rank != y.Rank)
            {
                cmp = IndexText.Compare(names.GetName(in names.RecordUnchecked(order[x.Rank])), names.GetName(in names.RecordUnchecked(order[y.Rank])));
                if (descending) cmp = -cmp;
            }
            return cmp != 0 ? cmp : x.Rank.CompareTo(y.Rank);
        }
    }

    private sealed class Plan : IDisposable
    {
        internal readonly CompactFileIndex Index;
        internal readonly IndexTerm[] Terms, Ranking;
        internal readonly byte[]? Scores;
        internal readonly CancellationToken Token;
        /// <summary>Folded text that every matching ASCII name must contain.</summary>
        internal readonly string? Literal;
        /// <summary>A positive term needs a character that no ASCII name can supply.</summary>
        internal readonly bool OnlyNonAscii;
        /// <summary>Per yol: term, whether a directory's own path matches (0 unknown, 1 yes, 2 no). Races only repeat work.</summary>
        internal readonly byte[]?[] Directories;
        internal Plan(CompactFileIndex index, IndexQuery query, byte[]? scores, CancellationToken token)
        {
            (Index, Terms, Ranking, Scores, Token) = (index, query.Terms, query.RankingTerms, scores, token);
            Directories = new byte[]?[Terms.Length];
            for (int i = 0; i < Terms.Length; i++)
            {
                var term = Terms[i];
                if (term.Kind == TermKind.Path)
                {
                    var memo = ArrayPool<byte>.Shared.Rent(Math.Max(1, index.Count));
                    memo.AsSpan(0, index.Count).Clear(); Directories[i] = memo; continue;
                }
                if (term.Negated) continue;
                string? required = null;
                if (term.Kind is TermKind.Name or TermKind.Directory or TermKind.File)
                {
                    if (!term.Prepared!.IsAscii) { OnlyNonAscii = true; continue; }
                    required = term.Prepared.LongestLiteral;
                }
                else if (term.Kind == TermKind.Extension && !term.Value.Contains(';'))
                {
                    var extension = new PreparedNamePattern("." + term.Value);
                    if (!extension.IsAscii) { OnlyNonAscii = true; continue; }
                    required = extension.Folded;
                }
                if (required is { Length: > 0 } && required.Length > (Literal?.Length ?? 0)) Literal = required;
            }
        }
        public void Dispose() { foreach (var memo in Directories) if (memo is not null) ArrayPool<byte>.Shared.Return(memo); }
    }

    private sealed class Worker : IDisposable
    {
        private readonly Plan plan;
        private readonly CompactFileIndex index;
        private readonly Regex?[] expressions;
        private readonly bool slow;
        private char[] buffer = Array.Empty<char>();
        private int[] ids = ArrayPool<int>.Shared.Rent(1024);
        internal int Count { get; private set; }
        internal ReadOnlySpan<int> Ids => ids.AsSpan(0, Count);
        internal Worker(Plan plan)
        {
            this.plan = plan; index = plan.Index;
            // A Regex caches one matching runner; sharing it between threads would allocate for every name.
            expressions = plan.Terms.Select(t => t.Regex is null ? null : IndexQueryParser.Clone(t.Regex)).ToArray();
            slow = expressions.Any(e => e is not null);
        }
        internal void Scan(int block, int from, int to)
        {
            if (from >= to) return;
            plan.Token.ThrowIfCancellationRequested();
            if (plan.Literal is null && !plan.OnlyNonAscii)
            {
                for (int id = from; id < to; id++) { Tick(id); Test(id); }
                return;
            }
            ref readonly var last = ref index.RecordUnchecked(to - 1);
            int used = (last.NameOffset & (CompactFileIndex.NameCapacity - 1)) + last.NameLength;
            ReadOnlySpan<char> text = index.NameBlocks[block].AsSpan(0, used);
            // Non-ASCII names have several equivalent spellings (İ/ı, case pairs), so they are tested one by one.
            if (!Ascii.IsValid(text))
                for (int id = from; id < to; id++)
                    if ((index.RecordUnchecked(id).Flags & IndexEntryFlags.AsciiName) == 0) { Tick(id); Test(id); }
            if (plan.OnlyNonAscii) return;
            int current = from, position = 0;
            while (position < used)
            {
                int found = text[position..].IndexOf(plan.Literal, StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;
                position += found; Tick(current = Owner(current, to, position));
                ref readonly var entry = ref index.RecordUnchecked(current);
                int end = (entry.NameOffset & (CompactFileIndex.NameCapacity - 1)) + entry.NameLength;
                // A hit running into the next name is not a match; neither is any later start in this name.
                if (position + plan.Literal!.Length <= end && (entry.Flags & IndexEntryFlags.AsciiName) != 0) Test(current);
                position = end; if (++current >= to) break;
            }
        }
        /// <summary>Entry whose name holds the block position; hits usually are close together or far apart.</summary>
        private int Owner(int from, int to, int position)
        {
            int lo = from, step = 1;
            while (lo + step < to && Start(lo + step) <= position) { lo += step; step *= 2; }
            int hi = Math.Min(to, lo + step);
            while (hi - lo > 1) { int mid = lo + (hi - lo) / 2; if (Start(mid) <= position) lo = mid; else hi = mid; }
            return lo;
        }
        private int Start(int id) => index.RecordUnchecked(id).NameOffset & (CompactFileIndex.NameCapacity - 1);
        private void Tick(int id) { if (slow || (id & 255) == 0) plan.Token.ThrowIfCancellationRequested(); }
        private void Test(int id)
        {
            ref readonly var entry = ref index.RecordUnchecked(id);
            if ((entry.Flags & (IndexEntryFlags.Root | IndexEntryFlags.Deleted)) != 0) return;
            var name = index.GetName(in entry);
            for (int i = 0; i < plan.Terms.Length; i++)
                if (Matches(i, id, in entry, name) == plan.Terms[i].Negated) return;
            if (plan.Scores is { } scores)
            {
                int score = 1;
                foreach (var term in plan.Ranking)
                    if (term.Prepared!.StartsWith(name, term.Prepared.PrefixLength)) score++;
                scores[id] = (byte)score;
            }
            if (Count == ids.Length)
            {
                var larger = ArrayPool<int>.Shared.Rent(ids.Length * 2); ids.CopyTo(larger, 0);
                ArrayPool<int>.Shared.Return(ids); ids = larger;
            }
            ids[Count++] = id;
        }
        private bool Matches(int position, int id, in IndexRecord entry, ReadOnlySpan<char> name)
        {
            var term = plan.Terms[position];
            bool directory = (entry.Flags & IndexEntryFlags.Directory) != 0;
            bool ascii = (entry.Flags & IndexEntryFlags.AsciiName) != 0;
            switch (term.Kind)
            {
                case TermKind.Name: return NameMatches(term, name, ascii);
                case TermKind.Path: return PathMatches(term, plan.Directories[position]!, id, in entry, name, ascii);
                case TermKind.Directory: return directory && NameMatches(term, name, ascii);
                case TermKind.File: return !directory && NameMatches(term, name, ascii);
                case TermKind.Size: return !directory && entry.Size >= term.Minimum && entry.Size <= term.Maximum;
                case TermKind.Date: return entry.ModifiedUtcTicks >= term.Minimum && entry.ModifiedUtcTicks <= term.Maximum;
                case TermKind.Extension:
                    if (directory) return false;
                    var ext = Path.GetExtension(name);
                    if (ext.IsEmpty) return false;
                    var remaining = term.Value.AsSpan();
                    while (!remaining.IsEmpty)
                    {
                        int separator = remaining.IndexOf(';');
                        var candidate = separator < 0 ? remaining : remaining[..separator];
                        if (IndexText.Compare(ext[1..], candidate) == 0) return true;
                        if (separator < 0) break;
                        remaining = remaining[(separator + 1)..];
                    }
                    return false;
                case TermKind.Regex: return RegexMatches(expressions[position]!, name);
                default: return false;
            }
        }
        /// <summary>The time limit is wall-clock time, so a busy machine can expire it while the thread merely waits
        /// for a core. Only a pattern that exceeds it repeatedly is really too expensive.</summary>
        private static bool RegexMatches(Regex expression, ReadOnlySpan<char> name)
        {
            for (int attempt = 1; ; attempt++)
                try { return expression.IsMatch(name); }
                catch (RegexMatchTimeoutException) when (attempt < 3) { }
        }
        private static bool NameMatches(IndexTerm term, ReadOnlySpan<char> name, bool ascii)
            => term.Prepared!.IsLiteral ? term.Prepared.Matches(name, ascii) : IndexText.Match(name, term.Value);
        private bool PathMatches(IndexTerm term, byte[] memo, int id, in IndexRecord entry, ReadOnlySpan<char> name, bool ascii)
        {
            if (!term.Prepared!.IsLiteral) return IndexText.Match(FullPath(id), term.Value);
            int parent = entry.Parent; byte state = memo[parent];
            if (state == 0) memo[parent] = state = IndexText.Match(FullPath(parent), term.Value) ? (byte)1 : (byte)2;
            if (state == 1) return true;
            // The parent path does not contain the text, so a match must reach into this name.
            int separator = term.Value.LastIndexOf(Path.DirectorySeparatorChar);
            if (separator < 0) return term.Prepared.Matches(name, ascii);
            return IndexText.StartsWith(name, term.Value.AsSpan(separator + 1)) && IndexText.Match(FullPath(id), term.Value);
        }
        private ReadOnlySpan<char> FullPath(int id)
        {
            int length = index.GetPathLength(id);
            if (buffer.Length < length)
            {
                if (buffer.Length > 0) ArrayPool<char>.Shared.Return(buffer);
                buffer = ArrayPool<char>.Shared.Rent(length);
            }
            var span = buffer.AsSpan(0, length); index.CopyPath(id, span); return span;
        }
        public void Dispose()
        {
            ArrayPool<int>.Shared.Return(ids);
            if (buffer.Length > 0) ArrayPool<char>.Shared.Return(buffer);
        }
    }
}
