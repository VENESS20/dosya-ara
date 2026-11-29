using System.Collections.Concurrent;
using System.Text;
using DosyaAra.Core.FileSystem;

namespace DosyaAra.Tests;

internal sealed class FakeFileSystem : ISearchFileSystem
{
    public string Root => @"Z:\fake";
    public Dictionary<string, SearchEntry> Entries { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> data = new(StringComparer.Ordinal);
    public Action<string, CancellationToken>? BeforeOpen, BeforeEnumerate;
    public int Opens;
    public Func<byte[], Stream>? StreamFactory;
    public FakeFileSystem() => Entries.Add(Root, new(Root, "fake", true, false, 0, DateTimeOffset.UnixEpoch));
    public string Directory(string name, string? parent = null, bool link = false)
    {
        var path = Path.Combine(parent ?? Root, name); Entries.Add(path, new(path, name, true, link, 0, DateTimeOffset.UnixEpoch)); return path;
    }
    public string File(string name, string text, string? parent = null, byte[]? bytes = null, DateTimeOffset? modified = null)
    {
        var path = Path.Combine(parent ?? Root, name); var content = bytes ?? Encoding.UTF8.GetBytes(text);
        Entries.Add(path, new(path, name, false, false, content.Length, modified ?? DateTimeOffset.UnixEpoch)); data[path] = content; return path;
    }
    public SearchEntry GetEntry(string path, CancellationToken token) { token.ThrowIfCancellationRequested(); return Entries[path]; }
    public IEnumerable<SearchEntry> EnumerateDirectory(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); BeforeEnumerate?.Invoke(path, token);
        foreach (var entry in Entries.Values.Where(e => Path.GetDirectoryName(e.FullPath) == path)) { token.ThrowIfCancellationRequested(); yield return entry; }
    }
    public Stream OpenRead(string path, CancellationToken token)
    {
        Interlocked.Increment(ref Opens); token.ThrowIfCancellationRequested(); BeforeOpen?.Invoke(path, token); return StreamFactory?.Invoke(data[path]) ?? new MemoryStream(data[path], false);
    }
}
internal sealed class Receiver<T>(Action<T> receive) : IProgress<T> { public void Report(T value) => receive(value); }
internal sealed class TempTree : IDisposable
{
    public string Root { get; }
    public TempTree()
    {
        var project = new DirectoryInfo(AppContext.BaseDirectory);
        while (project is not null && !System.IO.File.Exists(Path.Combine(project.FullName, "build-env.ps1"))) project = project.Parent;
        if (project is null) throw new InvalidOperationException("Project root not found; refusing external fixtures.");
        Root = Path.Combine(project.FullName, ".local", "tmp", "DosyaAra-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Root);
    }
    public string File(string relative, string text, Encoding? encoding = null)
    {
        var path = Path.Combine(Root, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false)); return path;
    }
    public void Dispose() => Directory.Delete(Root, true);
}
