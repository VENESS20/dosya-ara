using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DosyaAra.Core.Index;

public static class IndexQueryParser
{
    public static bool TryParse(string text, out IndexQuery? query, out string? error,
        DateTimeOffset? now = null, TimeZoneInfo? timeZone = null, TimeSpan? regexTimeout = null)
    {
        try { query = Parse(text, now, timeZone, regexTimeout); error = null; return true; }
        catch (IndexQueryException e) { query = null; error = e.Message; return false; }
    }
    public static IndexQuery Parse(string text, DateTimeOffset? now = null,
        TimeZoneInfo? timeZone = null, TimeSpan? regexTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 8192) throw new IndexQueryException("Sorgu en çok 8192 karakter olabilir.");
        var timeout = regexTimeout ?? TimeSpan.FromMilliseconds(50);
        if (timeout < TimeSpan.FromMilliseconds(1) || timeout > TimeSpan.FromMilliseconds(500))
            throw new IndexQueryException("Regex zaman aşımı 1–500 ms olmalı.");
        var terms = new List<IndexTerm>();
        foreach (string token in Tokens(text))
        {
            bool negate = token.StartsWith('!');
            string raw = negate ? token[1..] : token;
            if (raw.Length == 0) throw new IndexQueryException("Dışlama işaretinden sonra terim gerekli.");
            int colon = raw.IndexOf(':');
            string field = colon < 0 ? "" : raw[..colon].Replace('İ', 'i').Replace('ı', 'i').ToLowerInvariant();
            string value = colon < 0 ? raw : raw[(colon + 1)..];
            if (value.Length == 0 && field is not ("klasor" or "dosya"))
                throw new IndexQueryException("Boş arama değeri: " + field);
            // Names never hold separators, so typed text such as C:\Users or src\main means the full path.
            if (raw.Contains('\\') && (colon < 0 || (colon == 1 && char.IsAsciiLetter(raw[0]) && raw[2] == '\\'))) (field, value) = ("yol", raw);
            IndexTerm term;
            switch (field)
            {
                case "": term = new(TermKind.Name, value, negate); break;
                case "yol": term = new(TermKind.Path, value, negate); break;
                case "klasor": term = new(TermKind.Directory, value, negate); break;
                case "dosya": term = new(TermKind.File, value, negate); break;
                case "ext":
                    var extensions = value.Split(';').Select(e => e.TrimStart('.')).ToArray();
                    if (extensions.Any(e => e.Length == 0 || e.IndexOfAny(['*', '?', '\\', '/']) >= 0))
                        throw new IndexQueryException("Geçersiz uzantı listesi.");
                    term = new(TermKind.Extension, string.Join(';', extensions), negate); break;
                case "size":
                    var (min, max) = SizeRange(value);
                    term = new(TermKind.Size, value, negate, min, max); break;
                case "dm":
                    var (start, end) = Dates(value, now ?? DateTimeOffset.Now, timeZone ?? TimeZoneInfo.Local);
                    term = new(TermKind.Date, value, negate, start, end); break;
                case "regex":
                    try
                    {
                        term = new(TermKind.Regex, value, negate, Regex: TurkishRegex(value, timeout));
                    }
                    catch (ArgumentException e) { throw new IndexQueryException("Geçersiz regex: " + e.Message); }
                    break;
                default: throw new IndexQueryException("Bilinmeyen sorgu alanı: " + field);
            }
            terms.Add(term);
            if (terms.Count > 128) throw new IndexQueryException("En çok 128 terim kullanılabilir.");
        }
        return new(terms.ToArray());
    }
    internal static Regex Clone(Regex source) => TurkishRegex(source.ToString(), source.MatchTimeout);
    private static Regex TurkishRegex(string pattern, TimeSpan timeout)
    {
        // Regex captures the construction culture. Do not rewrite regex source: that corrupts ranges,
        // escapes, group names and case-sensitive inline sections. Restore the calling thread's culture.
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            return new Regex(pattern, RegexOptions.IgnoreCase, timeout);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }
    private static IEnumerable<string> Tokens(string text)
    {
        var token = new StringBuilder(); bool quoted = false, started = false;
        foreach (char c in text)
        {
            if (c == '"') { quoted = !quoted; started = true; }
            else if (!quoted && char.IsWhiteSpace(c))
            {
                if (started) { yield return token.ToString(); token.Clear(); started = false; }
            }
            else { token.Append(c); started = true; }
        }
        if (quoted) throw new IndexQueryException("Kapanmamış çift tırnak.");
        if (started) yield return token.ToString();
    }
    private static (long, long) SizeRange(string value)
    {
        int range = value.IndexOf("..", StringComparison.Ordinal);
        if (range >= 0)
        {
            long lo = Size(value[..range]), hi = Size(value[(range + 2)..]);
            if (lo > hi) throw new IndexQueryException("Boyut aralığı ters.");
            return (lo, hi);
        }
        string op = value.StartsWith(">=") || value.StartsWith("<=") ? value[..2] :
            value[0] is '>' or '<' or '=' ? value[..1] : "";
        long n = Size(value[op.Length..]);
        return op switch
        {
            ">" when n < long.MaxValue => (n + 1, long.MaxValue), ">=" => (n, long.MaxValue),
            "<" when n > 0 => (0, n - 1), "<=" => (0, n), "" or "=" => (n, n),
            _ => (1, 0) // impossible boundary (e.g. size:<0)
        };
    }
    private static long Size(string value)
    {
        string lower = value.ToLowerInvariant(); decimal multiplier = 1;
        foreach (var unit in new[] { ("kb", 1024m), ("mb", 1048576m), ("gb", 1073741824m), ("b", 1m) })
            if (lower.EndsWith(unit.Item1, StringComparison.Ordinal)) { lower = lower[..^unit.Item1.Length]; multiplier = unit.Item2; break; }
        if (!decimal.TryParse(lower, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number) ||
            number < 0 || number > long.MaxValue / multiplier || decimal.Truncate(number * multiplier) != number * multiplier)
            throw new IndexQueryException("Geçersiz boyut; örnek: size:1kb..5mb.");
        return (long)(number * multiplier);
    }
    private static (long, long) Dates(string value, DateTimeOffset now, TimeZoneInfo zone)
    {
        DateTime today = TimeZoneInfo.ConvertTime(now, zone).Date;
        DateTime start, end;
        if (value.Equals("bugun", StringComparison.OrdinalIgnoreCase)) start = end = today;
        else if (value.Equals("son7gun", StringComparison.OrdinalIgnoreCase)) { start = today.AddDays(-6); end = today; }
        else
        {
            var parts = value.Split("..", StringSplitOptions.None);
            if (parts.Length > 2 || !DateTime.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start) ||
                !DateTime.TryParseExact(parts[^1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end) || start > end || end == DateTime.MaxValue.Date)
                throw new IndexQueryException("Geçersiz tarih; örnek: dm:2025-01-01..2025-06-30.");
        }
        try { return (TimeZoneInfo.ConvertTimeToUtc(start, zone).Ticks, TimeZoneInfo.ConvertTimeToUtc(end.AddDays(1), zone).Ticks - 1); }
        catch (ArgumentException) { throw new IndexQueryException("Tarih saat diliminde geçersiz."); }
    }
}
