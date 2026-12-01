using System.Text.RegularExpressions;

namespace DosyaAra.Core.Index;

public enum IndexSort { Relevance, Name, Path, Size, Modified }
public sealed class IndexQueryException(string message) : Exception(message);
public sealed class IndexQuery
{
    internal IndexQuery(IndexTerm[] terms) => Terms = terms;
    internal IndexTerm[] Terms { get; }
}
internal enum TermKind { Name, Path, Extension, Size, Date, Directory, File, Regex }
internal sealed record IndexTerm(TermKind Kind, string Value, bool Negated,
    long Minimum = long.MinValue, long Maximum = long.MaxValue, Regex? Regex = null);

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
