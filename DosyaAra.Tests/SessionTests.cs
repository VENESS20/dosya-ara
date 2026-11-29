using DosyaAra.Core.FileSystem;
using DosyaAra.Core.Search;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace DosyaAra.Tests;
public sealed class SessionTests
{
    [Fact]
    public void Pinned_directory_rejects_new_data_write_handles_as_well_as_rename()
    {
        using var tree = new TempTree(); var file = tree.File("parent/a.txt", "x"); var directory = Path.GetDirectoryName(file)!;
        using var session = new WindowsSearchFileSystem().CreateSearchSession();
        using (var stream = session.OpenRead(file, default)) Assert.Equal('x', stream.ReadByte());
        using var write = CreateFileW(directory, 0x40000000, 0x7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        Assert.True(write.IsInvalid, "A pinned directory must reject handles that could mutate its reparse data.");
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);

    [Fact]
    public void Native_session_pins_cached_parents_and_releases_them_at_scope_end()
    {
        using var tree = new TempTree(); var file = tree.File("parent/a.txt", "needle"); var parent = Path.GetDirectoryName(file)!;
        using (var session = new WindowsSearchFileSystem().CreateSearchSession())
        {
            using (var stream = session.OpenRead(file, default)) Assert.Equal('n', stream.ReadByte());
            Assert.Throws<IOException>(() => Directory.Move(parent, parent + "-moved"));
        }
        Directory.Move(parent, parent + "-moved"); Assert.Equal("needle", File.ReadAllText(Path.Combine(parent + "-moved", "a.txt")));
    }
    [Fact]
    public void Native_session_cache_is_bounded_and_eviction_releases_old_directory_pins()
    {
        using var tree = new TempTree(); var paths = Enumerable.Range(0, 160).Select(i => tree.File($"d{i}/a", "x")).ToArray();
        using (var session = new WindowsSearchFileSystem().CreateSearchSession())
        {
            foreach (var path in paths) { using var stream = session.OpenRead(path, default); Assert.Equal('x', stream.ReadByte()); }
            var old = Path.GetDirectoryName(paths[0])!; Directory.Move(old, old + "-moved");
            var recent = Path.GetDirectoryName(paths[^1])!; Assert.Throws<IOException>(() => Directory.Move(recent, recent + "-moved"));
        }
        var last = Path.GetDirectoryName(paths[^1])!; Directory.Move(last, last + "-moved");
    }
    [Theory]
    [InlineData("success")] [InlineData("cancel")] [InlineData("fatal")]
    public async Task Engine_uses_isolated_session_and_disposes_it_on_every_exit(string mode)
    {
        var factory = new Factory();
        using var cancel = new CancellationTokenSource(); if (mode == "cancel") cancel.Cancel();
        var task = new SearchEngine(factory).SearchAsync(new() { Roots = [factory.Fs.Root], ContentPattern = "needle" },
            mode == "fatal" ? new Receiver<FileSearchResult>(_ => throw new InvalidOperationException("consumer")) : null, cancellationToken: cancel.Token);
        if (mode == "fatal") await Assert.ThrowsAsync<InvalidOperationException>(() => task); else await task;
        Assert.Single(factory.Sessions); Assert.True(factory.Sessions[0].Disposed);
        await new SearchEngine(factory).SearchAsync(new() { Roots = [factory.Fs.Root] }); Assert.Equal(2, factory.Sessions.Count); Assert.All(factory.Sessions, s => Assert.True(s.Disposed));
    }
    private sealed class Factory : ISearchFileSystem, ISearchSessionFactory
    {
        public FakeFileSystem Fs { get; } = new();
        public List<Session> Sessions { get; } = [];
        public Factory() => Fs.File("a", "needle");
        public ISearchFileSystemSession CreateSearchSession() { var session = new Session(Fs); Sessions.Add(session); return session; }
        public SearchEntry GetEntry(string path, CancellationToken token) => throw new InvalidOperationException("outer reader used");
        public IEnumerable<SearchEntry> EnumerateDirectory(string path, CancellationToken token) => throw new InvalidOperationException("outer reader used");
        public Stream OpenRead(string path, CancellationToken token) => throw new InvalidOperationException("outer reader used");
    }
    private sealed class Session(FakeFileSystem fs) : ISearchFileSystemSession
    {
        public bool Disposed;
        public void Dispose() => Disposed = true;
        public SearchEntry GetEntry(string path, CancellationToken token) => fs.GetEntry(path, token);
        public IEnumerable<SearchEntry> EnumerateDirectory(string path, CancellationToken token) => fs.EnumerateDirectory(path, token);
        public Stream OpenRead(string path, CancellationToken token) => fs.OpenRead(path, token);
    }
}
