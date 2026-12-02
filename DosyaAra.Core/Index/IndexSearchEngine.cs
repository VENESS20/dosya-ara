using System.Buffers;
using System.Text.RegularExpressions;

namespace DosyaAra.Core.Index;

public sealed record IndexSearchResult(IReadOnlyList<int> Ids, string? Error = null)
{
    public bool Succeeded => Error is null;
}

public sealed class IndexSearchEngine
{
    public IndexSearchResult Search(CompactFileIndex index, IndexQuery query, IndexSort sort = IndexSort.Relevance,
        bool descending = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(index); ArgumentNullException.ThrowIfNull(query);
        if (!Enum.IsDefined(sort)) throw new ArgumentOutOfRangeException(nameof(sort));
        cancellationToken.ThrowIfCancellationRequested();
        var order = index.GetPathOrder(null, cancellationToken);
        using var scratch = new Scratch();
        bool relevance = sort == IndexSort.Relevance;
        using var buffers = new MatchBuffers(index.Count, relevance);
        var matches = buffers.Matches; var scores = buffers.Scores; int matchCount = 0;
        Span<int> counts = stackalloc int[129];
        counts.Clear();
        try
        {
            // Read records and their name pool in insertion order. Sorting the scan itself causes
            // random cache misses in both large pools; only the compact match flags need reordering.
            for (int id = 0; id < index.Count; id++) AddMatch(id);
        }
        catch (RegexMatchTimeoutException) { return new(Array.Empty<int>(), "Regex zaman aşımına uğradı; sorguyu daraltın."); }

        int[] ids;
        if (scores is not null)
        {
            // Stable counting partition keeps the cached length/path order within a prefix score.
            for (int id = 0; id < index.Count; id++) if (scores[id] != 0) counts[scores[id] - 1]++;
            var offsets = new int[129];
            int output = 0;
            for (int bucket = 0; bucket <= query.RankingTerms.Length; bucket++)
            {
                int score = descending ? bucket : query.RankingTerms.Length - bucket;
                offsets[score] = output; output += counts[score];
            }
            ids = new int[matchCount];
            if (!descending)
                foreach (int id in order.LengthOrder) Place(id);
            else
                // Reverse lengths, retaining ascending path and ID inside each group.
                for (int length = order.LengthOffsets.Length - 2; length >= 0; length--)
                    for (int rank = order.LengthOffsets[length]; rank < order.LengthOffsets[length + 1]; rank++)
                        Place(order.LengthOrder[rank]);

            void Place(int id)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int score = scores[id]; if (score != 0) ids[offsets[score - 1]++] = id;
            }
        }
        else ids = matches.AsSpan(0, matchCount).ToArray();
        if (!relevance)
        {
            var comparer = new ResultComparer(index, order, sort, descending, cancellationToken);
            try { Array.Sort(ids, comparer); }
            catch (InvalidOperationException) when (cancellationToken.IsCancellationRequested) { throw new OperationCanceledException(cancellationToken); }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new(Array.AsReadOnly(ids));

        void AddMatch(int id)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ref readonly var entry = ref index.RecordUnchecked(id);
            if ((entry.Flags & (IndexEntryFlags.Root | IndexEntryFlags.Deleted)) != 0) return;
            var name = index.GetName(in entry);
            foreach (var term in query.Terms)
                if (Matches(index, id, in entry, name, term, scratch) == term.Negated) return;
            if (!relevance) matches[matchCount] = id;
            if (scores is not null)
            {
                int score = 0;
                foreach (var term in query.RankingTerms)
                    if (term.Prepared!.StartsWith(name, term.Prepared.PrefixLength)) score++;
                scores[id] = (byte)(score + 1);
            }
            matchCount++;
        }
    }
    private sealed class MatchBuffers : IDisposable
    {
        internal readonly int[] Matches;
        internal readonly byte[]? Scores;
        internal MatchBuffers(int count, bool scores)
        {
            Matches = scores ? Array.Empty<int>() : ArrayPool<int>.Shared.Rent(Math.Max(1, count));
            if (scores)
            {
                Scores = ArrayPool<byte>.Shared.Rent(Math.Max(1, count));
                Scores.AsSpan(0, count).Clear();
            }
        }
        public void Dispose()
        {
            if (Matches.Length > 0) ArrayPool<int>.Shared.Return(Matches);
            if (Scores is not null) ArrayPool<byte>.Shared.Return(Scores);
        }
    }
    private static bool Matches(CompactFileIndex index, int id, in IndexRecord entry, ReadOnlySpan<char> name, IndexTerm term, Scratch scratch)
    {
        bool directory = (entry.Flags & IndexEntryFlags.Directory) != 0;
        bool ascii = (entry.Flags & IndexEntryFlags.AsciiName) != 0;
        switch (term.Kind)
        {
            case TermKind.Name: return term.Prepared!.IsLiteral ? term.Prepared.Matches(name, ascii) : IndexText.Match(name, term.Value);
            case TermKind.Path: return IndexText.Match(scratch.Path(index, id), term.Value);
            case TermKind.Directory: return directory && (term.Prepared!.IsLiteral ? term.Prepared.Matches(name, ascii) : IndexText.Match(name, term.Value));
            case TermKind.File: return !directory && (term.Prepared!.IsLiteral ? term.Prepared.Matches(name, ascii) : IndexText.Match(name, term.Value));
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
            case TermKind.Regex: return term.Regex!.IsMatch(name);
            default: return false;
        }
    }
    private sealed class Scratch : IDisposable
    {
        private char[] buffer = Array.Empty<char>();
        internal Span<char> Buffer(int length)
        {
            if (buffer.Length < length)
            {
                if (buffer.Length > 0) ArrayPool<char>.Shared.Return(buffer);
                buffer = ArrayPool<char>.Shared.Rent(length);
            }
            return buffer.AsSpan(0, length);
        }
        internal ReadOnlySpan<char> Path(CompactFileIndex index, int id)
        { var span = Buffer(index.GetPathLength(id)); index.CopyPath(id, span); return span; }
        public void Dispose() { if (buffer.Length > 0) ArrayPool<char>.Shared.Return(buffer); }
    }
    private sealed class ResultComparer(CompactFileIndex index, IndexPathOrder order, IndexSort sort, bool descending,
        CancellationToken token) : IComparer<int>
    {
        public int Compare(int x, int y)
        {
            token.ThrowIfCancellationRequested();
            int cmp = sort switch
            {
                IndexSort.Name => IndexText.Compare(index.GetName(x), index.GetName(y)),
                IndexSort.Path => (order.Groups ?? order.Ranks)[x].CompareTo((order.Groups ?? order.Ranks)[y]),
                IndexSort.Size => index[x].Size.CompareTo(index[y].Size),
                IndexSort.Modified => index[x].ModifiedUtcTicks.CompareTo(index[y].ModifiedUtcTicks),
                _ => 0
            };
            if (descending) cmp = -cmp;
            return cmp != 0 ? cmp : order.Ranks[x].CompareTo(order.Ranks[y]);
        }
    }
}
