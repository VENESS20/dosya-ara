using System.Buffers;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace DosyaAra.Core.Index;

public enum IndexSort { Relevance, Name, Path, Size, Modified }
public sealed class IndexQueryException(string message) : Exception(message);
public sealed class IndexQuery
{
    internal IndexQuery(IndexTerm[] terms)
    {
        Terms = terms;
        RankingTerms = terms.Where(term => !term.Negated && term.Kind == TermKind.Name && term.Prepared!.PrefixLength > 0).ToArray();
    }
    internal IndexTerm[] Terms { get; }
    internal IndexTerm[] RankingTerms { get; }
}
internal enum TermKind { Name, Path, Extension, Size, Date, Directory, File, Regex }
internal sealed record IndexTerm(TermKind Kind, string Value, bool Negated,
    long Minimum = long.MinValue, long Maximum = long.MaxValue, Regex? Regex = null)
{
    internal PreparedNamePattern? Prepared { get; } = Kind is TermKind.Name or TermKind.Directory or TermKind.File or TermKind.Path ? new(Value) : null;
}

/// <summary>Query-owned folded literals; the small shared cache stores all UTF-16 equivalents of one folded character.</summary>
internal sealed class PreparedNamePattern
{
    private static readonly ConcurrentDictionary<char, Lazy<SearchValues<char>>> FirstCharacters = new();
    internal string Folded { get; }
    internal bool IsAscii { get; }
    internal bool IsLiteral { get; }
    internal int PrefixLength { get; }
    /// <summary>Longest folded run without wildcards; any match must contain it.</summary>
    internal string LongestLiteral { get; }
    private readonly SearchValues<char>? candidates;
    internal PreparedNamePattern(string value)
    {
        int wildcard = value.AsSpan().IndexOfAny('*', '?');
        IsLiteral = wildcard < 0;
        PrefixLength = wildcard < 0 ? value.Length : wildcard;
        Folded = string.Create(value.Length, value, static (span, source) =>
        { for (int i = 0; i < span.Length; i++) span[i] = IndexText.Fold(source[i]); });
        // Folding İ/ı yields I, so such text can still match ASCII names.
        IsAscii = System.Text.Ascii.IsValid(Folded);
        LongestLiteral = IsLiteral ? Folded : Folded.Split(['*', '?']).MaxBy(part => part.Length)!;
        if (IsLiteral && Folded.Length > 0)
            candidates = FirstCharacters.GetOrAdd(Folded[0], static first => new(() =>
            {
                var equivalents = new List<char>();
                for (int c = char.MinValue; c <= char.MaxValue; c++) if (IndexText.Fold((char)c) == first) equivalents.Add((char)c);
                return SearchValues.Create(equivalents.ToArray());
            }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }
    internal bool Matches(ReadOnlySpan<char> text, bool asciiEntry)
    {
        if (Folded.Length == 0) return true;
        if (text.Length < Folded.Length) return false;
        if (asciiEntry) return IsAscii && text.IndexOf(Folded, StringComparison.OrdinalIgnoreCase) >= 0;
        int offset = 0, maximum = text.Length - Folded.Length;
        while (offset <= maximum)
        {
            int found = text.Slice(offset, maximum - offset + 1).IndexOfAny(candidates!);
            if (found < 0) return false;
            offset += found;
            if (StartsWith(text[offset..], Folded.Length)) return true;
            offset++;
        }
        return false;
    }
    internal bool StartsWith(ReadOnlySpan<char> text, int length)
    {
        if (text.Length < length) return false;
        for (int i = 0; i < length; i++) if (IndexText.Fold(text[i]) != Folded[i]) return false;
        return true;
    }
}

internal static class IndexText
{
    internal static char Fold(char c) => c is 'i' or 'I' or 'İ' or 'ı' ? 'I' : char.ToUpperInvariant(c);
    internal static int Compare(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        int count = Math.Min(left.Length, right.Length);
        for (int i = 0; i < count; i++) { int cmp = Fold(left[i]).CompareTo(Fold(right[i])); if (cmp != 0) return cmp; }
        return left.Length.CompareTo(right.Length);
    }
    internal static bool StartsWith(ReadOnlySpan<char> text, ReadOnlySpan<char> value)
        => text.Length >= value.Length && Compare(text[..value.Length], value) == 0;
    internal static bool Match(ReadOnlySpan<char> text, ReadOnlySpan<char> value)
    {
        if (value.IndexOfAny('*', '?') < 0)
        {
            for (int i = 0; i <= text.Length - value.Length; i++) if (StartsWith(text[i..], value)) return true;
            return false;
        }
        int t = 0, p = 0, star = -1, retry = 0;
        while (t < text.Length)
        {
            if (p < value.Length && (value[p] == '?' || Fold(value[p]) == Fold(text[t]))) { t++; p++; }
            else if (p < value.Length && value[p] == '*') { star = p++; retry = t; }
            else if (star >= 0) { p = star + 1; t = ++retry; }
            else return false;
        }
        while (p < value.Length && value[p] == '*') p++;
        return p == value.Length;
    }
}
