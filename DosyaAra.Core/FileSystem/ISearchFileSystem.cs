namespace DosyaAra.Core.FileSystem;

public sealed record SearchEntry(string FullPath, string Name, bool IsDirectory, bool IsLink, long Length, DateTimeOffset ModifiedUtc)
{
    // Optional stable directory identity; file hardlinks deliberately remain separate paths.
    public string? DirectoryIdentity { get; init; }
}
public interface ISearchFileSystem
{
    SearchEntry GetEntry(string path, CancellationToken token);
    IEnumerable<SearchEntry> EnumerateDirectory(string path, CancellationToken token);
    Stream OpenRead(string path, CancellationToken token);
}
public interface ISearchFileSystemSession : ISearchFileSystem, IDisposable { }
public interface ISearchSessionFactory { ISearchFileSystemSession CreateSearchSession(); }
