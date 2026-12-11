using System.Diagnostics;
using System.Text;
using DosyaAra.Core.FileSystem;
using DosyaAra.Core.Search;

namespace DosyaAra.Tests;
public sealed class WindowsFileSystemTests
{
    [Theory]
    [InlineData(@"\\example.invalid\share\folder")]
    [InlineData(@"\\?\UNC\example.invalid\share\folder")]
    public void Network_roots_are_rejected_before_any_network_open(string path)
        => Assert.Throws<IOException>(() => new WindowsSearchFileSystem().GetEntry(path, default));

    [Fact]
    public async Task Same_physical_directories_with_case_or_extended_prefix_aliases_are_searched_once()
    {
        using var tree = new TempTree(); tree.File("a.txt", "needle"); tree.File("sub/b.txt", "needle");
        var result = await new SearchEngine(new WindowsSearchFileSystem()).SearchAsync(new()
        {
            Roots = [tree.Root, tree.Root.ToUpperInvariant(), @"\\?\" + tree.Root, Path.Combine(tree.Root, "sub")], ContentPattern = "needle"
        });
        Assert.Empty(result.Issues); Assert.Equal(2, result.Files.Count); Assert.Equal(2, result.Progress.FilesExamined);
    }

    [Fact]
    public async Task Unicode_extended_long_paths_empty_files_and_exclusive_locks_are_safe()
    {
        using var tree = new TempTree();
        var relative = "Türkçe 空 白";
        for (int i = 0; i < 12; i++) relative = Path.Combine(relative, new string('ğ', 24) + i);
        tree.File(Path.Combine(relative, "içerik.txt"), "önce\nneedle\nsonra", new UnicodeEncoding(true, true));
        tree.File("empty", ""); var locked = tree.File("locked", "needle");
        using var handle = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var result = await new SearchEngine(new WindowsSearchFileSystem()).SearchAsync(new() { Roots = [@"\\?\" + tree.Root], ContentPattern = "needle" });
        var file = Assert.Single(result.Files); Assert.StartsWith(@"\\?\", file.FullPath); Assert.Equal(2, file.Lines[0].LineNumber);
        Assert.Equal(1, result.Progress.Errors); Assert.EndsWith("locked", Assert.Single(result.Issues).Path);
        Assert.Equal(3, result.Progress.FilesExamined);
    }

    [Fact]
    public async Task Cyclic_junction_is_not_followed_even_as_root_or_ancestor()
    {
        using var tree = new TempTree(); tree.File("safe", "needle"); var junction = Path.Combine(tree.Root, "cycle");
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", junction, tree.Root }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!; await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await process.StandardOutput.ReadToEndAsync() + await process.StandardError.ReadToEndAsync());
        try
        {
            var fs = new WindowsSearchFileSystem(); var engine = new SearchEngine(fs);
            var result = await engine.SearchAsync(new() { Roots = [tree.Root], ContentPattern = "needle" }).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Single(result.Files); Assert.Empty(result.Issues);
            Assert.True(fs.GetEntry(junction, default).IsLink);
            Assert.Empty((await engine.SearchAsync(new() { Roots = [junction], ContentPattern = "needle" })).Files);
            Assert.Throws<IOException>(() => fs.OpenRead(Path.Combine(junction, "safe"), default));
            Assert.Throws<IOException>(() => fs.GetEntry(Path.Combine(junction, "safe"), default));
        }
        finally { Directory.Delete(junction); }
        Assert.Equal("needle", File.ReadAllText(Path.Combine(tree.Root, "safe")));
    }

    [Fact]
    public void Enumeration_prevents_ancestor_replacement_and_releases_handles_after_disposal()
    {
        using var tree = new TempTree(); tree.File("sub/a.txt", "needle");
        var sub = Path.Combine(tree.Root, "sub"); var moved = Path.Combine(tree.Root, "moved");
        using var entries = new WindowsSearchFileSystem().EnumerateDirectory(sub, default).GetEnumerator();
        Assert.True(entries.MoveNext()); Assert.Throws<IOException>(() => Directory.Move(sub, moved));
        entries.Dispose(); Directory.Move(sub, moved); Assert.True(File.Exists(Path.Combine(moved, "a.txt")));
    }

    [Fact]
    public async Task Real_file_deleted_between_metadata_and_open_is_counted_and_sibling_survives()
    {
        using var tree = new TempTree(); var gone = tree.File("gone", "needle"); tree.File("safe", "needle");
        var result = await new SearchEngine(new DeletedFileSystem(gone)).SearchAsync(new() { Roots = [tree.Root], ContentPattern = "needle" });
        Assert.EndsWith("safe", Assert.Single(result.Files).FullPath); Assert.Equal(1, result.Progress.Errors); Assert.Equal(gone, Assert.Single(result.Issues).Path);
    }

    [Fact]
    public void Session_open_read_on_drive_root_throws_io_exception_instead_of_argument_null()
    {
        using var session = new WindowsSearchFileSystem().CreateSearchSession();
        var root = Path.GetPathRoot(Environment.CurrentDirectory)!;
        Assert.Throws<IOException>(() => session.OpenRead(root, default));
    }
    private sealed class DeletedFileSystem(string gone) : ISearchFileSystem
    {
        private readonly WindowsSearchFileSystem inner = new();
        public SearchEntry GetEntry(string path, CancellationToken token) => inner.GetEntry(path, token);
        public IEnumerable<SearchEntry> EnumerateDirectory(string path, CancellationToken token) => inner.EnumerateDirectory(path, token);
        public Stream OpenRead(string path, CancellationToken token) { if (path == gone) File.Delete(gone); return inner.OpenRead(path, token); }
    }
}
