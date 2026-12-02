using DosyaAra.Core.Search;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace DosyaAra.Core.Index;

/// <summary>Visual-only positive term highlighting. Regex highlights inspect the first match only and may be omitted when the independent row time budget expires.</summary>
public static class IndexQueryHighlighter
{
    private static readonly ConditionalWeakTable<IndexTerm, Regex> HighlightRegexes = new();
    public static IReadOnlyList<MatchSpan> GetSpans(string name, IndexQuery query)
    {
        var ranges = new List<MatchSpan>();
        long started = Stopwatch.GetTimestamp();
        foreach (var term in query.Terms)
        {
            if (term.Negated || ranges.Count >= 128) continue;
            if (term.Kind == TermKind.Regex)
            {
                try
                {
                    if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2) continue;
                    var regex = HighlightRegexes.GetValue(term, CreateHighlightRegex);
                    // The first clone is prepared with the first 1000 worker rows; later rows reuse it.
                    var match = regex.Match(name);
                    if (match.Success && match.Length > 0) ranges.Add(new(match.Index, match.Length));
                }
                catch (RegexMatchTimeoutException) { }
            }
            else if (term.Kind == TermKind.Extension)
            {
                int dot = name.LastIndexOf('.');
                if (dot >= 0 && term.Value.Split(';').Any(ext => IndexText.Compare(name.AsSpan(dot + 1), ext) == 0))
                    ranges.Add(new(dot + 1, name.Length - dot - 1));
            }
            else if (term.Kind is TermKind.Name or TermKind.File or TermKind.Directory && term.Value.Length > 0)
            {
                if (term.Value.IndexOfAny(['*', '?']) >= 0)
                { if (IndexText.Match(name, term.Value)) ranges.Add(new(0, name.Length)); }
                else
                    for (int at = 0; at <= name.Length - term.Value.Length && ranges.Count < 128; at++)
                        if (IndexText.StartsWith(name.AsSpan(at), term.Value)) { ranges.Add(new(at, term.Value.Length)); at += term.Value.Length - 1; }
            }
        }
        var merged = new List<MatchSpan>();
        foreach (var span in ranges.OrderBy(r => r.Start))
        {
            if (merged.Count > 0 && span.Start <= merged[^1].Start + merged[^1].Length)
            { var last = merged[^1]; merged[^1] = new(last.Start, Math.Max(last.Start + last.Length, span.Start + span.Length) - last.Start); }
            else merged.Add(span);
        }
        return merged;
    }
    private static Regex CreateHighlightRegex(IndexTerm term)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            return new Regex(term.Value, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(1));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }
}



