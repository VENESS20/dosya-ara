using System.Text;
using System.Text.RegularExpressions;
using System.Buffers;
using DosyaAra.Core.FileSystem;
using DosyaAra.Core.Text;

namespace DosyaAra.Core.Search;

internal sealed record FileOutcome(FileSearchResult? Match = null, bool Binary = false, SearchIssue? Issue = null);
internal static class ContentSearch
{
    public static async Task<FileOutcome> ReadAsync(ISearchFileSystem fileSystem, SearchEntry entry, Regex regex, CancellationToken token)
    {
        try
        {
            using var source = fileSystem.OpenRead(entry.FullPath, token);
            var prefix = ArrayPool<byte>.Shared.Rent(8192);
            try { return await ReadStream(source, prefix, entry, regex, token).ConfigureAwait(false); }
            finally { ArrayPool<byte>.Shared.Return(prefix); }
        }
        catch (RegexMatchTimeoutException ex) { return new(Issue: new(entry.FullPath, "RegexTimeout", ex.Message)); }
        catch (DecoderFallbackException ex) { return new(Issue: new(entry.FullPath, "Encoding", ex.Message)); }
        catch (Exception ex) when (SearchEngine.IsFileSystemError(ex)) { return new(Issue: new(entry.FullPath, "File", ex.Message)); }
    }
    private static async Task<FileOutcome> ReadStream(Stream source, byte[] prefix, SearchEntry entry, Regex regex, CancellationToken token)
    {
            int count = 0;
            while (count < 8192)
            {
                token.ThrowIfCancellationRequested();
                int read = await source.ReadAsync(prefix.AsMemory(count, 8192 - count), token).ConfigureAwait(false);
                if (read == 0) break; count += read;
            }
            var detected = EncodingDetector.Detect(prefix.AsSpan(0, count));
            if (detected is null) return new(Binary: true);
            using var replay = new PrefixStream(prefix.AsMemory(detected.PreambleLength, count - detected.PreambleLength), source);
            using var reader = new StreamReader(replay, detected.Encoding, detectEncodingFromByteOrderMarks: false, bufferSize: 4096);
            var lines = new List<LineMatch>(); string? previous = null; long number = 0;
            while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } text)
            {
                token.ThrowIfCancellationRequested(); ++number;
                if (text.Contains('\0')) return new(Binary: true); // late NUL discards all provisional matches
                if (lines.Count > 0 && lines[^1].LineNumber == number - 1) lines[^1] = lines[^1] with { After = text };
                var spans = FindSpans(regex, text, token);
                if (spans is not null) lines.Add(new(number, text, spans, previous, null));
                previous = text;
            }
            token.ThrowIfCancellationRequested();
            return lines.Count == 0 ? new() : new(new(entry.FullPath, detected.Name, lines.AsReadOnly()));
    }
    private static IReadOnlyList<MatchSpan>? FindSpans(Regex regex, string text, CancellationToken token)
    {
        List<MatchSpan>? spans = null;
        foreach (var match in regex.EnumerateMatches(text.AsSpan()))
        {
            token.ThrowIfCancellationRequested(); (spans ??= []).Add(new(match.Index, match.Length));
        }
        return spans?.AsReadOnly();
    }
}
