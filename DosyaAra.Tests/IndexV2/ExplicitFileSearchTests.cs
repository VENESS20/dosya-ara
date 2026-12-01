using DosyaAra.Core.FileSystem;
using DosyaAra.Core.Index;
using DosyaAra.Core.Search;
using System.Text;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class ExplicitFileSearchTests
{
    [Fact]
    public async Task Name_query_file_subset_matches_full_content_search_subset_and_never_widens()
    {
        using var fixture = new IndexFixture();
        var paths = new List<string>();
        for (int i = 0; i < 100; i++)
        {
            string path = Path.Combine(fixture.Root, $"{(i % 2 == 0 ? "İŞ" : "other")}-{i}.txt");
            File.WriteAllText(path, $"before\nneedle {i}\nafter", i % 3 == 0 ? Encoding.Unicode : new UTF8Encoding(false)); paths.Add(path);
        }
        var index = (await new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root] }, new ActiveUser())).Index;
        var selected = new IndexSearchEngine().Search(index, IndexQueryParser.Parse("iş ext:txt")).Ids.Select(index.GetPath).ToArray();
        var engine = new SearchEngine(new WindowsSearchFileSystem());
        var options = new SearchOptions { Roots = [fixture.Root], ContentPattern = "needle" };
        var all = await engine.SearchAsync(options);
        var subset = await engine.SearchAsync(options with { ExplicitFiles = selected });
        Assert.Equal(50, subset.Files.Count); Assert.Equal(50, subset.Progress.FilesExamined);
        Assert.Equal(all.Files.Where(f => selected.Contains(f.FullPath)).Select(Describe), subset.Files.Select(Describe));
        Assert.Empty((await engine.SearchAsync(options with { ExplicitFiles = [] })).Files);
        var noRoots = await engine.SearchAsync(options with { Roots = [], ExplicitFiles = selected.Take(1).ToArray() });
        Assert.Single(noRoots.Files);
        var filtered = await engine.SearchAsync(options with { ExplicitFiles = selected, Extensions = [".md"] });
        Assert.Empty(filtered.Files);
        var directory = await engine.SearchAsync(options with { ExplicitFiles = [fixture.Root, selected[0], selected[0], Path.Combine(fixture.Root, "missing")] });
        Assert.Single(directory.Files); Assert.Equal(2, directory.Progress.Errors);
    }

    [Fact]
    public void Too_many_explicit_files_and_relative_paths_are_rejected_before_io()
    {
        var engine = new SearchEngine(new WindowsSearchFileSystem());
        Assert.Throws<ArgumentException>(() => { _ = engine.SearchAsync(new() { ExplicitFiles = Enumerable.Repeat(@"C:\unused.txt", 50001).ToArray() }); });
        Assert.Throws<ArgumentException>(() => { _ = engine.SearchAsync(new() { ExplicitFiles = ["relative.txt"] }); });
    }
    private static string Describe(FileSearchResult f) => f.FullPath + "|" + f.EncodingName + "|" + string.Join(";", f.Lines.Select(l => $"{l.LineNumber}:{l.Text}:{l.Before}:{l.After}:" + string.Join(',', l.Spans.Select(s => $"{s.Start}+{s.Length}"))));
}
