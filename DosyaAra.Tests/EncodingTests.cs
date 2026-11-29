using System.Text;
using DosyaAra.Core.Text;

namespace DosyaAra.Tests;
public sealed class EncodingTests
{
    [Theory]
    [InlineData("utf8", false)] [InlineData("utf8", true)]
    [InlineData("le", false)] [InlineData("le", true)] [InlineData("be", false)] [InlineData("be", true)]
    public void Detects_utf8_and_utf16_without_confusing_text_nuls_with_binary(string kind, bool bom)
    {
        Encoding encoding = kind == "utf8" ? new UTF8Encoding(bom) : new UnicodeEncoding(kind == "be", bom);
        var bytes = encoding.GetPreamble().Concat(encoding.GetBytes("Hello Türkçe İ ı\r\nneedle")).ToArray();
        var detected = EncodingDetector.Detect(bytes);
        Assert.NotNull(detected); Assert.Equal(encoding.CodePage, detected.Encoding.CodePage);
        Assert.Equal(bom ? encoding.GetPreamble().Length : 0, detected.PreambleLength);
    }
    [Fact]
    public void Rejects_binary_and_utf32_and_accepts_empty_utf8_and_partial_prefix_character()
    {
        Assert.Null(EncodingDetector.Detect([1, 0, 2, 3, 0, 255, 8]));
        Assert.Null(EncodingDetector.Detect([0, 1, 0, 255, 2])); // odd complete sample cannot be BOM-less UTF-16
        Assert.Null(EncodingDetector.Detect([255, 254, 0, 0, 65, 0, 0, 0]));
        Assert.Equal(65001, EncodingDetector.Detect([])!.Encoding.CodePage);
        Assert.NotNull(EncodingDetector.Detect([65, 66, 0xE2, 0x82])); // sampled prefix can end mid-character
    }
}
