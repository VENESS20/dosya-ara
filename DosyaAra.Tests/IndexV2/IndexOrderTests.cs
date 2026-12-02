using DosyaAra.Core.Index;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class IndexOrderTests
{
    [Fact]
    public void Relevance_partition_preserves_prefix_count_length_path_and_direction_for_128_terms()
    {
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\fixture");
        foreach (string name in new[] { "İş rapor", "rapor iş", "İŞ", "aİş", "İş iş", "iş rapor uzun", "xiş", "a iş rapor" })
            builder.Add(root, name, 1, DateTime.UnixEpoch);
        var snapshot = builder.Build(); var engine = new IndexSearchEngine();
        foreach (string[] terms in new[] { new[] { "iş" }, new[] { "iş", "rapor" }, Enumerable.Repeat("iş", 128).ToArray() })
        {
            string query = string.Join(' ', terms);
            var rows = Enumerable.Range(1, snapshot.Count - 1).Where(id => terms.All(t => Fold(snapshot.GetName(id).ToString()).Contains(Fold(t), StringComparison.Ordinal))).ToArray();
            int Score(int id) => terms.Count(t => Fold(snapshot.GetName(id).ToString()).StartsWith(Fold(t), StringComparison.Ordinal));
            foreach (bool descending in new[] { false, true })
            {
                var expected = rows.OrderBy(id => descending ? Score(id) : -Score(id))
                    .ThenBy(id => descending ? -snapshot.GetName(id).Length : snapshot.GetName(id).Length)
                    .ThenBy(id => Fold(snapshot.GetPath(id)), StringComparer.Ordinal).ThenBy(id => id);
                Assert.Equal(expected, engine.Search(snapshot, IndexQueryParser.Parse(query), IndexSort.Relevance, descending).Ids);
            }
        }
    }

    [Fact]
    public void Prepared_order_matches_independent_paths_after_random_appends_and_cache_reload()
    {
        string project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string folder = Directory.CreateDirectory(Path.Combine(project, "work", "order-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var random = new Random(9127); var builder = new IndexSnapshotBuilder();
            int root = builder.AddRoot(folder); var parents = new List<int> { root };
            string[] pieces = ["A", "a", "A.txt", "AA", "İ", "ı", "ſi", "z", "Z", "α", "Σ", "σ"];
            for (int batch = 0; batch < 3; batch++)
            {
                for (int i = 0; i < 400; i++)
                {
                    int parent = parents[random.Next(parents.Count)]; bool directory = i % 4 == 0;
                    int id = builder.Add(parent, pieces[random.Next(pieces.Length)] + (i % 3 == 0 ? "" : $"-{i}"), i, DateTime.UnixEpoch,
                        directory ? IndexEntryFlags.Directory : IndexEntryFlags.None);
                    if (directory) parents.Add(id);
                }
                var snapshot = builder.Build(); snapshot.PrepareSearch(); AssertOrders(snapshot);
                var store = new IndexSnapshotStore(Path.Combine(folder, "index.bin")); store.Save(snapshot);
                var loaded = store.Load(); Assert.Null(loaded.Error); AssertOrders(loaded.Snapshot!);
                builder = new IndexSnapshotBuilder(loaded.Snapshot!);
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Prepared_order_handles_component_prefixes_casefold_ties_and_appended_roots()
    {
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\fixture");
        int a = builder.Add(root, "A", 0, DateTime.UnixEpoch, IndexEntryFlags.Directory);
        builder.Add(a, "Z.txt", 1, DateTime.UnixEpoch); builder.Add(root, "A.txt", 1, DateTime.UnixEpoch);
        int lower = builder.Add(root, "a", 0, DateTime.UnixEpoch, IndexEntryFlags.Directory);
        builder.Add(a, "b.txt", 1, DateTime.UnixEpoch); builder.Add(lower, "B.txt", 1, DateTime.UnixEpoch);
        builder.Add(root, "AA", 0, DateTime.UnixEpoch, IndexEntryFlags.Directory);
        foreach (string name in new[] { "İ.txt", "ı.txt", "i.txt", "I.txt", "zzA-tail.txt", "ſi.txt" }) builder.Add(root, name, 2, DateTime.UnixEpoch);
        var first = builder.Build(); first.PrepareSearch(); AssertOrders(first);
        var edit = new IndexSnapshotBuilder(first); edit.Delete(2); edit.Add(root, "0.txt", 4, DateTime.UnixEpoch);
        int other = edit.AddRoot(@"C:\fixture\A"); edit.Add(other, "b.txt", 5, DateTime.UnixEpoch);
        var second = edit.Build(); second.PrepareSearch(); AssertOrders(second); AssertOrders(first);
    }
    private static string Fold(string name) => new(name.Select(c => c is 'I' or 'İ' or 'ı' or 'i' ? 'I' : char.ToUpperInvariant(c)).ToArray());
    private static void AssertOrders(CompactFileIndex index)
    {
        var ids = Enumerable.Range(0, index.Count).Where(i => (index[i].Flags & (IndexEntryFlags.Root | IndexEntryFlags.Deleted)) == 0).ToArray();
        var engine = new IndexSearchEngine();
        foreach (bool descending in new[] { false, true })
        {
            var paths = descending ? ids.OrderByDescending(i => Fold(index.GetPath(i)), StringComparer.Ordinal).ThenBy(i => i) : ids.OrderBy(i => Fold(index.GetPath(i)), StringComparer.Ordinal).ThenBy(i => i);
            Assert.Equal(paths, engine.Search(index, IndexQueryParser.Parse(""), IndexSort.Path, descending).Ids);
            var relevance = descending ? ids.OrderByDescending(i => index.GetName(i).Length).ThenBy(i => Fold(index.GetPath(i)), StringComparer.Ordinal).ThenBy(i => i) : ids.OrderBy(i => index.GetName(i).Length).ThenBy(i => Fold(index.GetPath(i)), StringComparer.Ordinal).ThenBy(i => i);
            Assert.Equal(relevance, engine.Search(index, IndexQueryParser.Parse(""), IndexSort.Relevance, descending).Ids);
        }
        foreach (string word in new[] { "i", "İ", "ı", "I", "ſi", "si", "K", "a", "txt", "Z" })
            Assert.Equal(ids.Where(i => Fold(index.GetName(i).ToString()).Contains(Fold(word), StringComparison.Ordinal)).Order(),
                engine.Search(index, IndexQueryParser.Parse(word)).Ids.Order());
    }
}
