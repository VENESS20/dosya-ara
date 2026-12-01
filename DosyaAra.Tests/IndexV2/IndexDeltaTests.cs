using DosyaAra.Core.Index;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class IndexDeltaTests
{
    [Fact]
    public void Edits_share_unchanged_blocks_but_do_not_mutate_old_readers()
    {
        var original = new IndexSnapshotBuilder(); int root = original.AddRoot(@"C:\fixture");
        for (int i = 0; i < 20000; i++) original.Add(root, $"file-{i}.txt", i, DateTime.UnixEpoch);
        var first = original.Build();
        var edit = new IndexSnapshotBuilder(first);
        edit.Update(1, 999, DateTime.UtcNow); edit.Delete(2);
        int added = edit.Add(root, "yeni-İŞ.txt", 12, DateTime.UnixEpoch);
        var second = edit.Build();
        Assert.Equal(0, first[1].Size); Assert.Equal(999, second[1].Size);
        Assert.Equal(20000, first.SearchableCount); Assert.Equal(20000, second.SearchableCount);
        Assert.Equal(20001, first.Count); Assert.Equal(20002, second.Count);
        Assert.Equal(@"C:\fixture\yeni-İŞ.txt", second.GetPath(added));
        Assert.DoesNotContain(2, new IndexSearchEngine().Search(second, IndexQueryParser.Parse("")).Ids);
        Assert.Contains(2, new IndexSearchEngine().Search(first, IndexQueryParser.Parse("")).Ids);
        Assert.True(second.SharedStorageBytes(first) > first.StorageBytes / 2);
    }
}
