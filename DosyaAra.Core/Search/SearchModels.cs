namespace DosyaAra.Core.Search;

public sealed record SearchOptions
{
    public IReadOnlyList<string> Roots { get; init; } = [];
    // Null preserves directory search; an explicitly empty selection searches no files.
    public IReadOnlyList<string>? ExplicitFiles { get; init; }
    public bool IncludeSubdirectories { get; init; } = true;
    public IReadOnlyList<string> ExcludedDirectories { get; init; } = ["node_modules", ".git", "bin", "obj"];
    public string NamePattern { get; init; } = "*";
    public string? ContentPattern { get; init; }
    public bool UseRegex { get; init; }
    public bool CaseSensitive { get; init; }
    public bool WholeWord { get; init; }
    public IReadOnlyList<string> Extensions { get; init; } = [];
    public long? MinimumBytes { get; init; }
    public long? MaximumBytes { get; init; }
    public DateTimeOffset? ModifiedFromUtc { get; init; }
    public DateTimeOffset? ModifiedToUtc { get; init; }
    public int MaxParallelism { get; init; } = Math.Clamp(Environment.ProcessorCount, 2, 16);
    public int QueueCapacity { get; init; } = 256;
    public TimeSpan RegexTimeout { get; init; } = TimeSpan.FromMilliseconds(100);
}
public sealed record MatchSpan(int Start, int Length);
public sealed record LineMatch(long LineNumber, string Text, IReadOnlyList<MatchSpan> Spans, string? Before, string? After);
public sealed record FileSearchResult(string FullPath, string? EncodingName, IReadOnlyList<LineMatch> Lines);
public sealed record SearchIssue(string Path, string Kind, string Message);
public sealed record SearchProgress(long FilesExamined, long FilesMatched, long BinaryFilesSkipped, long Errors, bool IsFinal);
public sealed record SearchResult(IReadOnlyList<FileSearchResult> Files, IReadOnlyList<SearchIssue> Issues,
    SearchProgress Progress, bool IsCancelled);
