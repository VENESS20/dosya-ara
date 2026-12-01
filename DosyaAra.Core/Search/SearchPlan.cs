using System.Text;
using System.Text.RegularExpressions;
using DosyaAra.Core.FileSystem;

namespace DosyaAra.Core.Search;

internal sealed class SearchPlan
{
    public SearchOptions Options { get; }
    public Regex? Content { get; }
    private readonly Regex name;
    private readonly Regex[] excluded;
    private readonly HashSet<string> extensions;
    public SearchPlan(SearchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.ExplicitFiles is null && (options.Roots is null || options.Roots.Count == 0 || options.Roots.Any(string.IsNullOrWhiteSpace))) throw new ArgumentException("En az bir klasör gerekir.");
        if (options.ExplicitFiles is { } selection && (selection.Count > 50_000 || selection.Any(p => string.IsNullOrWhiteSpace(p) || !Path.IsPathFullyQualified(p))))
            throw new ArgumentException("Açık dosya kümesi en çok 50.000 mutlak dosya yolu içermeli.");
        if (options.MaxParallelism is < 1 or > 64 || options.QueueCapacity is < 1 or > 65536) throw new ArgumentOutOfRangeException(nameof(options));
        if (options.RegexTimeout < TimeSpan.FromMilliseconds(1) || options.RegexTimeout > TimeSpan.FromMilliseconds(500)) throw new ArgumentOutOfRangeException(nameof(options), "Regex süresi 1–500 ms olmalı.");
        if (options.MinimumBytes < 0 || options.MaximumBytes < 0 || options.MinimumBytes > options.MaximumBytes || options.ModifiedFromUtc > options.ModifiedToUtc) throw new ArgumentException("Süzgeç aralığı geçersiz.");
        if (options.ExcludedDirectories is null || options.Extensions is null) throw new ArgumentException("Süzgeç listesi null olamaz.");
        Options = options with { Roots = (options.Roots ?? []).ToArray(), ExplicitFiles = options.ExplicitFiles?.ToArray(), ExcludedDirectories = options.ExcludedDirectories.ToArray(), Extensions = options.Extensions.ToArray() };
        name = Wildcard(options.NamePattern ?? "*", options.RegexTimeout);
        excluded = Options.ExcludedDirectories.Select(p => Wildcard(p ?? throw new ArgumentException("Null kalıp."), options.RegexTimeout)).ToArray();
        extensions = Options.Extensions.Select(e => (e ?? throw new ArgumentException("Null uzantı.")).Trim()).Where(e => e.Length > 0)
            .Select(e => e.StartsWith('.') ? e : "." + e).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(options.ContentPattern))
        {
            var pattern = options.UseRegex ? options.ContentPattern : Regex.Escape(options.ContentPattern);
            if (options.WholeWord) pattern = @"(?<![\p{L}\p{M}\p{Nd}\p{Pc}])(?:" + pattern + @")(?![\p{L}\p{M}\p{Nd}\p{Pc}])";
            Content = new Regex(pattern, RegexOptions.CultureInvariant | (options.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase), options.RegexTimeout);
        }
    }
    public bool Excludes(string directoryName) => excluded.Any(p => p.IsMatch(directoryName));
    public bool Accepts(SearchEntry entry) => name.IsMatch(entry.Name)
        && (extensions.Count == 0 || extensions.Contains(Path.GetExtension(entry.Name)))
        && (Options.MinimumBytes is null || entry.Length >= Options.MinimumBytes)
        && (Options.MaximumBytes is null || entry.Length <= Options.MaximumBytes)
        && (Options.ModifiedFromUtc is null || entry.ModifiedUtc >= Options.ModifiedFromUtc)
        && (Options.ModifiedToUtc is null || entry.ModifiedUtc <= Options.ModifiedToUtc);
    private static Regex Wildcard(string pattern, TimeSpan timeout)
    {
        var text = new StringBuilder(@"\A");
        foreach (char c in pattern) text.Append(c == '*' ? ".*" : c == '?' ? "." : Regex.Escape(c.ToString()));
        text.Append(@"\z");
        return new(text.ToString(), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking, timeout);
    }
}
