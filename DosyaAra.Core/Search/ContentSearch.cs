using System.Text;
using System.Text.RegularExpressions;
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
            var prefix = new byte[8192]; int count = 0;
            while (count < prefix.Length)
            {
                token.ThrowIfCancellationRequested();
                int read = await source.ReadAsync(prefix.AsMemory(count), token).ConfigureAwait(false);
                if (read == 0) break; count += read;
            }
            var detected = EncodingDetector.Detect(prefix.AsSpan(0, count));
            if (detected is null) return new(Binary: true);
            using var replay = new PrefixStream(prefix.AsMemory(detected.PreambleLength, count - detected.PreambleLength), source);
            using var reader = new StreamReader(replay, detected.Encoding, detectEncodingFromByteOrderMarks: false, bufferSize: 16384);
            var lines = new List<LineMatch>(); string? previous = null; long number = 0;
            while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } text)
            {
                token.ThrowIfCancellationRequested(); ++number;
                if (text.Contains('\0')) return new(Binary: true); // late NUL discards all provisional matches
                if (lines.Count > 0 && lines[^1].LineNumber == number - 1) lines[^1] = lines[^1] with { After = text };
                var spans = new List<MatchSpan>();
                foreach (Match match in regex.Matches(text)) { token.ThrowIfCancellationRequested(); spans.Add(new(match.Index, match.Length)); }
                if (spans.Count > 0) lines.Add(new(number, text, spans.AsReadOnly(), previous, null));
                previous = text;
            }
            token.ThrowIfCancellationRequested();
            return lines.Count == 0 ? new() : new(new(entry.FullPath, detected.Name, lines.AsReadOnly()));
        }
        catch (RegexMatchTimeoutException ex) { return new(Issue: new(entry.FullPath, "RegexTimeout", ex.Message)); }
        catch (DecoderFallbackException ex) { return new(Issue: new(entry.FullPath, "Encoding", ex.Message)); }
        catch (Exception ex) when (SearchEngine.IsFileSystemError(ex)) { return new(Issue: new(entry.FullPath, "File", ex.Message)); }
    }
}
