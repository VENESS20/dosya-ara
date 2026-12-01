using DosyaAra.Core.Index;
using System.Runtime.InteropServices;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public class IndexContractTests
{
    [Fact]
    public void Snapshot_uses_32_byte_records_and_reconstructs_paths()
    {
        var builder = new IndexSnapshotBuilder();
        int root = builder.AddRoot(@"C:\fixture");
        int dir = builder.Add(root, "İşler", 0, DateTime.UtcNow, IndexEntryFlags.Directory);
        int file = builder.Add(dir, "ışık.txt", 123, DateTime.UtcNow);
        var index = builder.Build();
        Assert.Equal(32, Marshal.SizeOf<IndexRecord>());
        Assert.Equal(@"C:\fixture\İşler\ışık.txt", index.GetPath(file));
        Assert.Equal("ışık.txt", index.GetName(file).ToString());
        Assert.Equal(123, index[file].Size);
        Assert.Throws<InvalidOperationException>(() => builder.Add(dir, "new", 0, DateTime.UtcNow));
    }

    [Theory]
    [InlineData("\"unfinished")]
    [InlineData("regex:[")]
    [InlineData("size:>oops")]
    [InlineData("dm:2025-02-30")]
    public void Bad_queries_are_explained(string text)
    {
        Assert.False(IndexQueryParser.TryParse(text, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
