using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Threading.Channels;

namespace DosyaAra.Core.Index;

public sealed record IndexBuildOptions
{
    public required IReadOnlyList<string> Roots { get; init; }
    public IReadOnlyList<string> ExcludedDirectories { get; init; } = ["$Recycle.Bin", "System Volume Information", @"Windows\WinSxS"];
    public int MaxWorkers { get; init; } = Math.Max(1, Environment.ProcessorCount / 4);
    public Action<IndexWorkerState>? WorkerStarted { get; init; }
    public Action<IndexBuildProgress>? Progress { get; init; }
}
public sealed record IndexBuildProgress(int Entries, long CompletedDirectories, int PendingDirectories, int EstimatedPercent);
public sealed record IndexBuildResult(CompactFileIndex Index, long SkippedErrors, long SkippedReparsePoints,
    IReadOnlyList<string> ErrorSamples, int WorkerCount);

public sealed class FileIndexBuilder
{
    public Task<IndexBuildResult> BuildAsync(IndexBuildOptions options, IUserStateProvider? userState = null,
        CancellationToken cancellationToken = default)
        => Build(options, userState, cancellationToken, false);
    internal IndexBuildResult BuildInline(IndexBuildOptions options, IUserStateProvider userState, CancellationToken token)
        => Build(options, userState, token, true).GetAwaiter().GetResult();
    private Task<IndexBuildResult> Build(IndexBuildOptions options, IUserStateProvider? userState, CancellationToken cancellationToken, bool inline)
    {
        ArgumentNullException.ThrowIfNull(options); ArgumentNullException.ThrowIfNull(options.Roots);
        if (options.MaxWorkers < 1) throw new ArgumentOutOfRangeException(nameof(options.MaxWorkers));
        // Copy caller-owned options before the first worker starts.
        string[] roots = options.Roots.Select(LocalRoot).Distinct(StringComparer.Ordinal)
            .OrderBy(p => p.Length).ToArray();
        string[] excludes = options.ExcludedDirectories.Select(e => e.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar)).ToArray();
        if (excludes.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Boş dışlama kalıbı.");
        int workers = Math.Min(options.MaxWorkers, Math.Max(1, Environment.ProcessorCount / 4));
        return new Scan(roots, excludes, workers, options.WorkerStarted, options.Progress, userState ?? new WindowsUserStateProvider(), cancellationToken).Start(inline);
    }
    private static string LocalRoot(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows() && (full.StartsWith(@"\\", StringComparison.Ordinal) || full.Length < 3 || full[1] != ':'))
            throw new ArgumentException("Ağ/özel aygıt kökleri desteklenmez.");
        return Path.TrimEndingDirectorySeparator(full);
    }
    private sealed class Scan(string[] roots, string[] excludes, int workers, Action<IndexWorkerState>? observer, Action<IndexBuildProgress>? progress,
        IUserStateProvider userState, CancellationToken token)
    {
        private readonly IndexSnapshotBuilder builder = new();
        private long completedDirectories, nextProgress;
        private void ReportProgress()
        {
            if (progress is null) return;
            long now = Environment.TickCount64, due = Interlocked.Read(ref nextProgress);
            if (now < due || Interlocked.CompareExchange(ref nextProgress, now + 250, due) != due) return;
            long done = Interlocked.Read(ref completedDirectories);
            int remaining = Math.Max(0, Volatile.Read(ref pending)) + Math.Max(0, roots.Length - Volatile.Read(ref nextRoot));
            int percent = (int)Math.Min(99, 100 * done / Math.Max(1, done + remaining));
            progress(new(builder.Count, done, remaining, percent));
        }
        private readonly Channel<(int Id, string? Root)> queue = Channel.CreateUnbounded<(int, string?)>(new() { AllowSynchronousContinuations = false });
        private readonly ConcurrentQueue<string> samples = new();
        private readonly ConcurrentQueue<Exception> failures = new();
        private readonly Dictionary<string, int> selectedRoots = roots.Select((path, i) => (path, i)).ToDictionary(x => x.path, x => x.i, StringComparer.Ordinal);
        private readonly int[] visitedRoots = new int[roots.Length];
        private readonly CancellationTokenSource abort = CancellationTokenSource.CreateLinkedTokenSource(token);
        private readonly TaskCompletionSource<IndexBuildResult> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long errors, reparse;
        private int pending, alive, nextRoot;
        internal Task<IndexBuildResult> Start(bool inline)
        {
            alive = workers;
            ScheduleNextRoot();
            for (int i = inline ? 1 : 0; i < workers; i++) new Thread(Run) { IsBackground = true, Name = "DosyaAra dizin" }.Start();
            if (inline) Run();
            return completion.Task;
        }
        private void ScheduleNextRoot()
        {
            // Only the last outstanding directory calls this. Finish each root before considering
            // an overlapping explicit root: normally it was visited, but exclusions/access errors
            // must never suppress an explicitly selected descendant. Retain paths only for roots.
            while (nextRoot < roots.Length)
            {
                int position = nextRoot++;
                if (Volatile.Read(ref visitedRoots[position]) != 0) continue;
                Interlocked.Increment(ref pending);
                queue.Writer.TryWrite((-1, roots[position]));
                return;
            }
            queue.Writer.TryComplete();
        }
        private void WaitForUser()
        {
            abort.Token.ThrowIfCancellationRequested();
            while (userState.ShouldPauseBackgroundWork)
            {
                if (abort.Token.WaitHandle.WaitOne(100)) abort.Token.ThrowIfCancellationRequested();
            }
        }
        private void Run()
        {
            try
            {
                using var priority = new BackgroundPriority(observer);
                while (queue.Reader.WaitToReadAsync(abort.Token).AsTask().GetAwaiter().GetResult())
                {
                    while (queue.Reader.TryRead(out var item))
                    {
                        try
                        {
                            WaitForUser(); ReportProgress();
                            try { ScanDirectory(item.Id, item.Root); }
                            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(item.Root ?? "Dizin #" + item.Id, e); }
                        }
                        finally
                        {
                            Interlocked.Increment(ref completedDirectories);
                            if (Interlocked.Decrement(ref pending) == 0) ScheduleNextRoot();
                            ReportProgress();
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (abort.IsCancellationRequested) { }
            catch (Exception e) { failures.Enqueue(e); abort.Cancel(); }
            finally
            {
                if (Interlocked.Decrement(ref alive) == 0)
                {
                    if (failures.TryPeek(out var error)) completion.TrySetException(error);
                    else if (token.IsCancellationRequested) completion.TrySetCanceled(token);
                    else
                    {
                        try
                        {
                            var snapshot = builder.Build();
                            progress?.Invoke(new(snapshot.Count, Interlocked.Read(ref completedDirectories), 0, 100));
                            completion.TrySetResult(new(snapshot, errors, reparse, Array.AsReadOnly(samples.ToArray()), workers));
                        }
                        catch (Exception e) { completion.TrySetException(e); }
                    }
                    abort.Dispose();
                }
            }
        }
        private void Error(string path, Exception e)
        {
            if (Interlocked.Increment(ref errors) <= 32) samples.Enqueue(path + ": " + e.Message);
        }
        private bool SafeDirectory(string path)
        {
            if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network)
                throw new IOException("Ağ sürücüleri desteklenmez.");
            // Direct enumeration deliberately has no v1 directory leases. Recheck all known ancestors.
            string? current = path;
            while (current is not null)
            {
                WaitForUser();
                var attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0) { Interlocked.Increment(ref reparse); return false; }
                if ((attributes & FileAttributes.Directory) == 0) throw new IOException("Kök bir dizin değil.");
                current = Path.GetDirectoryName(current);
            }
            return true;
        }
        private void ScanDirectory(int id, string? root)
        {
            string path = root ?? builder.GetPath(id);
            if (!SafeDirectory(path)) return;
            if (selectedRoots.TryGetValue(path, out int position)) Volatile.Write(ref visitedRoots[position], 1);
            if (root is not null) id = builder.AddRoot(path, Directory.GetLastWriteTimeUtc(path));
            int parent = id;
            var enumerable = new FileSystemEnumerable<int>(path, (ref FileSystemEntry entry) =>
            {
                try
                {
                    int child = builder.Add(parent, entry.FileName, entry.IsDirectory ? 0 : entry.Length,
                        entry.LastWriteTimeUtc.UtcDateTime, entry.IsDirectory ? IndexEntryFlags.Directory : IndexEntryFlags.None);
                    if (entry.IsDirectory)
                    {
                        Interlocked.Increment(ref pending);
                        queue.Writer.TryWrite((child, null));
                    }
                    return child;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(path, e); return -1; }
            }, new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0, ReturnSpecialDirectories = false })
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                {
                    // MoveNext may inspect many excluded entries before yielding a single included one.
                    WaitForUser();
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) { Interlocked.Increment(ref reparse); return false; }
                    return !entry.IsDirectory || !Excluded(entry.FileName, entry.Directory);
                }
            };
            using var iterator = enumerable.GetEnumerator();
            while (true) { WaitForUser(); if (!iterator.MoveNext()) break; }
        }
        private bool Excluded(ReadOnlySpan<char> name, ReadOnlySpan<char> directory)
        {
            foreach (string exclude in excludes)
            {
                int separator = exclude.LastIndexOf(Path.DirectorySeparatorChar);
                if (separator < 0)
                {
                    if (exclude.AsSpan().IndexOfAny('*', '?') < 0 ? IndexText.Compare(name, exclude) == 0 : IndexText.Match(name, exclude)) return true;
                }
                else if (IndexText.Compare(name, exclude.AsSpan(separator + 1)) == 0)
                {
                    var prefix = exclude.AsSpan(0, separator);
                    if (directory.Length >= prefix.Length && IndexText.Compare(directory[^prefix.Length..], prefix) == 0 &&
                        (directory.Length == prefix.Length || directory[^(prefix.Length + 1)] == Path.DirectorySeparatorChar)) return true;
                }
            }
            return false;
        }
    }
}
