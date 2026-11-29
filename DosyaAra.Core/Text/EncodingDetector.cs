using System.Text;
namespace DosyaAra.Core.Text;
public sealed record DetectedEncoding(Encoding Encoding, int PreambleLength, string Name);
public static class EncodingDetector
{
    public static DetectedEncoding? Detect(ReadOnlySpan<byte> prefix)
    {
        if (prefix.StartsWith(new byte[] { 255, 254, 0, 0 }) || prefix.StartsWith(new byte[] { 0, 0, 254, 255 })) return null;
        if (prefix.StartsWith(new byte[] { 255, 254 })) return new(new UnicodeEncoding(false, false, true), 2, "UTF-16 LE");
        if (prefix.StartsWith(new byte[] { 254, 255 })) return new(new UnicodeEncoding(true, false, true), 2, "UTF-16 BE");
        var skip = prefix.StartsWith(new byte[] { 239, 187, 191 }) ? 3 : 0;
        if (skip == 0 && prefix.Length >= 4 && prefix.Length % 2 == 0)
        {
            var pairs = prefix.Length / 2; int even = 0, odd = 0;
            for (int i = 0; i < pairs * 2; i++) if (prefix[i] == 0) { if (i % 2 == 0) even++; else odd++; }
            // Conservative ASCII-rich UTF-16 heuristic; arbitrary BOM-less text is ambiguous.
            if (odd >= pairs * .3 && even <= pairs * .05) return new(new UnicodeEncoding(false, false, true), 0, "UTF-16 LE");
            if (even >= pairs * .3 && odd <= pairs * .05) return new(new UnicodeEncoding(true, false, true), 0, "UTF-16 BE");
        }
        if (prefix[skip..].Contains((byte)0)) return null;
        return new(new UTF8Encoding(false, true), skip, "UTF-8");
    }
}
