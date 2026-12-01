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
        using var scratch = new Scratch();
        var matches = new List<int>();
        try
        {
            for (int id = 0; id < index.Count; id++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((index[id].Flags & (IndexEntryFlags.Root | IndexEntryFlags.Deleted)) != 0) continue;
                bool match = true;
                foreach (var term in query.Terms)
                {
                    if (Matches(index, id, term, scratch) == term.Negated) { match = false; break; }
                }
                if (match) matches.Add(id);
            }
        }
        catch (RegexMatchTimeoutException) { return new(Array.Empty<int>(), "Regex zaman aşımına uğradı; sorguyu daraltın."); }
        int[] ids = matches.ToArray();
        using var comparer = new ResultComparer(index, query, sort, descending, cancellationToken);
        try { Array.Sort(ids, comparer); }
        catch (InvalidOperationException) when (cancellationToken.IsCancellationRequested) { throw new OperationCanceledException(cancellationToken); }
        cancellationToken.ThrowIfCancellationRequested();
        return new(Array.AsReadOnly(ids));
    }
    private static bool Matches(CompactFileIndex index, int id, IndexTerm term, Scratch scratch)
    {
        var entry = index[id]; var name = index.GetName(id);
        bool directory = (entry.Flags & IndexEntryFlags.Directory) != 0;
        switch (term.Kind)
        {
            case TermKind.Name: return IndexText.Match(name, term.Value);
            case TermKind.Path: return IndexText.Match(scratch.Path(index, id), term.Value);
            case TermKind.Directory: return directory && IndexText.Match(name, term.Value);
            case TermKind.File: return !directory && IndexText.Match(name, term.Value);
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
            case TermKind.Regex:
                return term.Regex!.IsMatch(name);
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
    private sealed class ResultComparer(CompactFileIndex index, IndexQuery query, IndexSort sort, bool descending,
        CancellationToken token) : IComparer<int>, IDisposable
    {
        private readonly Scratch left = new(), right = new();
        public int Compare(int x, int y)
        {
            token.ThrowIfCancellationRequested();
            int cmp = sort switch
            {
                IndexSort.Name => IndexText.Compare(index.GetName(x), index.GetName(y)),
                IndexSort.Path => Paths(x, y),
                IndexSort.Size => index[x].Size.CompareTo(index[y].Size),
                IndexSort.Modified => index[x].ModifiedUtcTicks.CompareTo(index[y].ModifiedUtcTicks),
                _ => Relevance(x, y)
            };
            if (descending) cmp = -cmp;
            if (cmp != 0) return cmp;
            cmp = Paths(x, y);
            return cmp != 0 ? cmp : x.CompareTo(y);
        }
        private int Paths(int x, int y) => IndexText.Compare(left.Path(index, x), right.Path(index, y));
        private int Relevance(int x, int y)
        {
            int a = 0, b = 0;
            foreach (var term in query.Terms)
                if (!term.Negated && term.Kind == TermKind.Name)
                {
                    var prefix = term.Value.AsSpan(); int wildcard = prefix.IndexOfAny('*', '?');
                    if (wildcard >= 0) prefix = prefix[..wildcard];
                    if (!prefix.IsEmpty) { if (IndexText.StartsWith(index.GetName(x), prefix)) a++; if (IndexText.StartsWith(index.GetName(y), prefix)) b++; }
                }
            int cmp = b.CompareTo(a);
            return cmp != 0 ? cmp : index.GetName(x).Length.CompareTo(index.GetName(y).Length);
        }
        public void Dispose() { left.Dispose(); right.Dispose(); }
    }
}
