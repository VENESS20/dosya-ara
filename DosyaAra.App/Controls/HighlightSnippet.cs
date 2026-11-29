using DosyaAra.Core.Search;
namespace DosyaAra.App.Controls;
public sealed record TextSnippet(string Text, IReadOnlyList<MatchSpan> Spans, bool IsTrimmed);
public static class HighlightSnippet
{
    public static TextSnippet Create(string? text, IReadOnlyList<MatchSpan>? spans, int maximum = 12000)
    {
        text ??= ""; spans ??= []; maximum = Math.Clamp(maximum, 32, 20000);
        int anchor = Math.Clamp(spans.FirstOrDefault()?.Start ?? 0, 0, text.Length);
        int start = text.Length > maximum ? Math.Max(0, anchor - maximum / 4) : 0;
        int end = Math.Min(text.Length, start + maximum);
        if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1])) start--;
        if (end > 0 && end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end])) end--;
        int prefix = start > 0 ? 1 : 0;
        var result = new List<MatchSpan>();
        foreach (var span in spans)
        {
            long far = (long)span.Start + span.Length;
            if (span.Start < 0 || span.Length < 0 || far > text.Length || far < start || span.Start > end) continue;
            int left = Math.Max(start, span.Start), right = (int)Math.Min(end, far);
            if (right > left || span.Length == 0) result.Add(new(left - start + prefix, right - left));
            if (result.Count == 256) break;
        }
        return new((start > 0 ? "…" : "") + text[start..end] + (end < text.Length ? "…" : ""), result.AsReadOnly(), start > 0 || end < text.Length);
    }
}
