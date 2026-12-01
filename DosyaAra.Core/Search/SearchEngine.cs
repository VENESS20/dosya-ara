using DosyaAra.Core.FileSystem;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Threading.Channels;
namespace DosyaAra.Core.Search;
public sealed class SearchEngine(ISearchFileSystem fileSystem)
{
    public Task<SearchResult> SearchAsync(SearchOptions options, IProgress<FileSearchResult>? matches = null,
        IProgress<SearchProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        var plan = new SearchPlan(options); // compile/validate before any IO
        return Task.Run(() => RunAsync(plan, matches, progress, cancellationToken));
    }
    internal static bool IsFileSystemError(Exception ex) => ex is IOException or UnauthorizedAccessException or SecurityException;
    private async Task<SearchResult> RunAsync(SearchPlan plan, IProgress<FileSearchResult>? matches, IProgress<SearchProgress>? progress, CancellationToken requested)
    {
        using var session = (fileSystem as ISearchSessionFactory)?.CreateSearchSession();
        var reader = (ISearchFileSystem?)session ?? fileSystem;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(requested);
        var token = stop.Token;
        var queue = Channel.CreateBounded<SearchEntry>(new BoundedChannelOptions(plan.Options.QueueCapacity) { SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
        var files = new ConcurrentQueue<FileSearchResult>(); var issues = new ConcurrentQueue<SearchIssue>();
        long examined = 0, matched = 0, binary = 0, errors = 0;
        ExceptionDispatchInfo? failure = null; var reportGate = new object();
        SearchProgress Snapshot(bool final) => new(Interlocked.Read(ref examined), Interlocked.Read(ref matched), Interlocked.Read(ref binary), Interlocked.Read(ref errors), final);
        void Publish(bool final = false) { lock (reportGate) progress?.Report(Snapshot(final)); }
        void Issue(string path, Exception ex) { issues.Enqueue(new(path, "Directory", ex.Message)); Interlocked.Increment(ref errors); }
        async Task Guard(Func<Task> operation)
        {
            try { await operation().ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(ex), null); stop.Cancel(); queue.Writer.TryComplete(); }
        }
        async Task Produce()
        {
            var seenDirectories = new HashSet<string>(StringComparer.Ordinal);
            var seenFiles = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<SearchEntry>();
            try
            {
                if (plan.Options.ExplicitFiles is { } selection)
                {
                    foreach (string path in selection)
                    {
                        token.ThrowIfCancellationRequested();
                        SearchEntry? entry = null;
                        try
                        {
                            entry = reader.GetEntry(path, token);
                            if (entry.IsLink) continue;
                            if (entry.IsDirectory) { Issue(path, new IOException("Seçim bir dosya olmalı.")); continue; }
                        }
                        catch (Exception ex) when (IsFileSystemError(ex)) { Issue(path, ex); }
                        if (entry is not null && seenFiles.Add(entry.FullPath)) await queue.Writer.WriteAsync(entry, token).ConfigureAwait(false);
                    }
                    return; // never enumerate roots or widen an empty explicit selection
                }
                foreach (var root in plan.Options.Roots)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var entry = reader.GetEntry(root, token);
                        if (!entry.IsLink && entry.IsDirectory) pending.Push(entry);
                        else if (!entry.IsLink) Issue(root, new IOException("Arama kökü klasör olmalı."));
                    }
                    catch (Exception ex) when (IsFileSystemError(ex)) { Issue(root, ex); }
                }
                while (pending.TryPop(out var directory))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        directory = reader.GetEntry(directory.FullPath, token);
                        if (directory.IsLink) continue;
                        if (!directory.IsDirectory) { Issue(directory.FullPath, new IOException("Dizin türü arama sırasında değişti.")); continue; }
                        if (!seenDirectories.Add(directory.DirectoryIdentity ?? directory.FullPath)) continue;
                        foreach (var entry in reader.EnumerateDirectory(directory.FullPath, token))
                        {
                            token.ThrowIfCancellationRequested();
                            if (entry.IsLink) continue;
                            if (entry.IsDirectory)
                            {
                                if (plan.Options.IncludeSubdirectories && !plan.Excludes(entry.Name)) pending.Push(entry);
                            }
                            else if (seenFiles.Add(entry.FullPath)) await queue.Writer.WriteAsync(entry, token).ConfigureAwait(false);
                        }
                    }
                    catch (Exception ex) when (IsFileSystemError(ex)) { Issue(directory.FullPath, ex); }
                }
            }
            finally { queue.Writer.TryComplete(); }
        }
        async Task Consume()
        {
            await foreach (var entry in queue.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested(); Interlocked.Increment(ref examined);
                if (!plan.Accepts(entry)) continue;
                var outcome = plan.Content is null ? new FileOutcome(new(entry.FullPath, null, Array.Empty<LineMatch>()))
                    : await ContentSearch.ReadAsync(reader, entry, plan.Content, token).ConfigureAwait(false);
                if (outcome.Binary) Interlocked.Increment(ref binary);
                if (outcome.Issue is not null) { issues.Enqueue(outcome.Issue); Interlocked.Increment(ref errors); }
                if (outcome.Match is not null)
                {
                    files.Enqueue(outcome.Match); Interlocked.Increment(ref matched);
                    matches?.Report(outcome.Match); // consumer failures are fatal, never mistaken for file IO
                }
                Publish();
            }
        }
        Publish();
        var workers = Enumerable.Range(0, plan.Options.MaxParallelism).Select(_ => Task.Run(() => Guard(Consume))).ToList();
        workers.Add(Task.Run(() => Guard(Produce)));
        await Task.WhenAll(workers).ConfigureAwait(false);
        failure?.Throw();
        Publish(final: true);
        return new(Array.AsReadOnly(files.OrderBy(f => f.FullPath, StringComparer.Ordinal).ToArray()),
            Array.AsReadOnly(issues.OrderBy(i => i.Path, StringComparer.Ordinal).ToArray()), Snapshot(true), requested.IsCancellationRequested);
    }
}
