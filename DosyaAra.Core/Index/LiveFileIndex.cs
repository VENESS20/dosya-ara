using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Threading.Channels;

namespace DosyaAra.Core.Index;

public sealed record IndexLiveStatus(bool IsScanning, int Entries, long FullScans, long UpdateBatches, long Errors, string? Message, bool IsPaused = false, int ProgressPercent = 0);

/// <summary>One sleeping background worker; bounded 500ms event batches and immutable publication.</summary>
public sealed class LiveFileIndex : IAsyncDisposable
{
    private readonly IndexBuildOptions options;
    private readonly IndexSnapshotStore? store;
    private readonly IUserStateProvider userState;
    private readonly TimeProvider clock;
    private readonly Channel<string> changes = Channel.CreateBounded<string>(new BoundedChannelOptions(4096) { FullMode = BoundedChannelFullMode.Wait });
    private readonly ConcurrentDictionary<string, byte> overflows = new(StringComparer.Ordinal);
    private readonly AutoResetEvent wake = new(false);
    private readonly Dictionary<string, FileSystemWatcher> watchers = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CompactFileIndex snapshot = new IndexSnapshotBuilder().Build();
    private IndexNodeMap map;
    private Thread? worker;
    private long fullScans, batches, errors;
    private bool scanning;
    private int progressPercent;
    private bool paused;
    private string? message;
    private DateTimeOffset lastFullScan;
    private DateTimeOffset lastSaveAttempt, dirtySince, lastChange;
    private bool dirty;
    private int disposed;
    private readonly object startGate = new();
    public CompactFileIndex Snapshot => Volatile.Read(ref snapshot);
    public IndexLiveStatus Status => new(Volatile.Read(ref scanning), Snapshot.SearchableCount, Interlocked.Read(ref fullScans), Interlocked.Read(ref batches), Interlocked.Read(ref errors), Volatile.Read(ref message), Volatile.Read(ref paused), Volatile.Read(ref progressPercent));
    public event EventHandler? Changed;
    public Task Completion => stopped.Task;
    public LiveFileIndex(IndexBuildOptions options, IndexSnapshotStore? store = null, IUserStateProvider? userState = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var exclusions = options.ExcludedDirectories.Select(p => p.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar)).ToList();
        if (store is not null) exclusions.Add(Path.GetDirectoryName(store.FilePath)!);
        this.options = options with { Roots = options.Roots.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).Distinct(StringComparer.Ordinal).ToArray(), ExcludedDirectories = exclusions.ToArray() };
        if (this.options.Roots.Any(p => p.StartsWith(@"\\") || p.Length < 3 || p[1] != ':')) throw new ArgumentException("Yerel kökler gerekir.");
        this.store = store; this.userState = userState ?? new WindowsUserStateProvider(); this.clock = clock ?? TimeProvider.System;
        map = new(snapshot);
    }
    public Task StartAsync(CancellationToken token = default)
    {
        lock (startGate)
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);
            if (worker is null) { worker = new Thread(Run) { IsBackground = true, Name = "DosyaAra canlı dizin" }; worker.Start(); }
        }
        return ready.Task.WaitAsync(token);
    }
    public void RequestRescan()
    {
        foreach (string root in options.Roots) overflows.TryAdd(root, 0);
        Signal();
    }
    public void CheckMaintenance() => Signal();
    /// <summary>Schedules recovery for the affected selected root (also used by watcher Error events).</summary>
    public void NotifyOverflow(string root)
    {
        if (!options.Roots.Contains(root, StringComparer.Ordinal)) throw new ArgumentException("Bilinmeyen kök.");
        overflows.TryAdd(root, 0); Signal();
    }
    private void Signal() { if (Volatile.Read(ref disposed) != 0) return; try { wake.Set(); } catch (ObjectDisposedException) { } }
    private void Enqueue(string root, string path)
    {
        if (Volatile.Read(ref disposed) != 0 || IsCache(path)) return;
        if (!changes.Writer.TryWrite(path)) overflows.TryAdd(root, 0);
        Signal();
    }
    private bool IsCache(string path) => store is not null && IsWithin(path, Path.GetDirectoryName(store.FilePath)!);
    private static bool IsWithin(string path, string root) => path.Equals(root, StringComparison.Ordinal) || path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    private void Pause()
    {
        stop.Token.ThrowIfCancellationRequested();
        try
        {
            while (userState.ShouldPauseBackgroundWork)
            {
                if (!paused) { Volatile.Write(ref paused, true); Changed?.Invoke(this, EventArgs.Empty); }
                if (stop.Token.WaitHandle.WaitOne(100)) stop.Token.ThrowIfCancellationRequested();
            }
        }
        finally { if (paused) { Volatile.Write(ref paused, false); Changed?.Invoke(this, EventArgs.Empty); } }
    }
    private void Run()
    {
        Exception? fatal = null;
        try
        {
            using var priority = new BackgroundPriority(options.WorkerStarted);
            // Cache reads make foreground search usable even while scanning/events are paused.
            var cached = store?.Load(stop.Token);
            if (cached?.Snapshot is { } saved)
            {
                Volatile.Write(ref snapshot, saved); Changed?.Invoke(this, EventArgs.Empty); ready.TrySetResult();
            }
            if (cached?.Error is { } error) Volatile.Write(ref message, error);
            ScanAll(); ready.TrySetResult();
            WaitHandle[] waits = [stop.Token.WaitHandle, wake];
            while (!stop.IsCancellationRequested)
            {
                var until = lastFullScan + TimeSpan.FromHours(6) - clock.GetUtcNow();
                int timeout = until > TimeSpan.Zero ? (int)Math.Min(int.MaxValue, until.TotalMilliseconds) : 60_000;
                if (dirty && store is not null) timeout = Math.Min(timeout, (int)Math.Clamp((CacheDue() - clock.GetUtcNow()).TotalMilliseconds, 1, int.MaxValue));
                int signaled = WaitHandle.WaitAny(waits, timeout);
                if (signaled == 0) break;
                Pause();
                if (clock.GetUtcNow() - lastFullScan >= TimeSpan.FromHours(6) && userState.IsIdle) { ScanAll(); continue; }
                if (dirty && store is not null && clock.GetUtcNow() >= CacheDue()) Persist();
                if (signaled == WaitHandle.WaitTimeout || (!changes.Reader.TryPeek(out _) && overflows.IsEmpty)) continue;
                // Fixed 500ms window, not a resettable debounce that can starve continuous changes.
                long deadline = Environment.TickCount64 + 500;
                while (Environment.TickCount64 < deadline)
                    if (WaitHandle.WaitAny(waits, (int)Math.Max(1, deadline - Environment.TickCount64)) == 0) stop.Token.ThrowIfCancellationRequested();
                Pause();
                var directories = new HashSet<string>(StringComparer.Ordinal);
                while (changes.Reader.TryRead(out string? path))
                {
                    string? parent = Path.GetDirectoryName(path); if (parent is not null) directories.Add(parent);
                }
                foreach (string root in overflows.Keys)
                    if (overflows.TryRemove(root, out _)) RescanRoot(root);
                foreach (string directory in directories.OrderBy(p => p.Length)) Reconcile(directory);
                if (map.Changed)
                {
                    Interlocked.Increment(ref batches); Publish(map.Commit()); CompactIfNeeded(); MarkDirty();
                }
            }
            SaveOnExit();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { ready.TrySetCanceled(stop.Token); }
        catch (Exception e) { fatal = e; Volatile.Write(ref message, e.Message); ready.TrySetException(e); }
        finally
        {
            foreach (var watcher in watchers.Values) watcher.Dispose();
            watchers.Clear();
            if (fatal is not null) stopped.TrySetException(fatal);
            else stopped.TrySetResult();
        }
    }
    private void Watch()
    {
        foreach (string root in options.Roots)
        {
            FileSystemWatcher? watcher = null;
            try
            {
                if (!SafeDirectory(root)) continue;
                watcher = new FileSystemWatcher(root) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite, InternalBufferSize = 16 * 1024 };
                watcher.Created += (_, e) => Enqueue(root, e.FullPath); watcher.Changed += (_, e) => Enqueue(root, e.FullPath); watcher.Deleted += (_, e) => Enqueue(root, e.FullPath);
                watcher.Renamed += (_, e) => { Enqueue(root, e.OldFullPath); Enqueue(root, e.FullPath); };
                watcher.Error += (_, _) => { overflows.TryAdd(root, 0); Signal(); };
                watcher.EnableRaisingEvents = true;
                if (watchers.Remove(root, out var old)) old.Dispose();
                watchers[root] = watcher;
                watcher = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { watcher?.Dispose(); Error(e); }
        }
    }
    private void ScanAll()
    {
        Pause(); Volatile.Write(ref progressPercent, 0); Volatile.Write(ref scanning, true); Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            Watch(); // retry roots that were missing/inaccessible on an earlier pass
            var built = new FileIndexBuilder().BuildInline(WithProgress(options), userState, stop.Token);
            Interlocked.Add(ref errors, built.SkippedErrors); Interlocked.Increment(ref fullScans);
            map = new(built.Index, userState, stop.Token); Publish(built.Index); lastFullScan = clock.GetUtcNow(); Persist();
        }
        finally { Volatile.Write(ref scanning, false); Changed?.Invoke(this, EventArgs.Empty); if (changes.Reader.TryPeek(out _) || !overflows.IsEmpty) Signal(); }
    }
    private void RescanRoot(string root)
    {
        Pause(); Volatile.Write(ref progressPercent, 0); Volatile.Write(ref scanning, true); Changed?.Invoke(this, EventArgs.Empty);
        try
        {
        Watch(); // replace stale watcher handles before recovery enumeration begins
        Pause(); int before = map.FindPath(root); int parent = before >= 0 ? map.Record(before).Parent : -1;
        var built = new FileIndexBuilder().BuildInline(WithProgress(options with { Roots = [root] }), userState, stop.Token);
        map.RemoveSubtree(before);
        var translation = new int[built.Index.Count];
        for (int id = 0; id < built.Index.Count; id++)
        {
            Pause(); var r = built.Index[id];
            if ((r.Flags & IndexEntryFlags.Root) != 0)
                translation[id] = parent < 0 ? map.Add(-1, built.Index.GetName(id), 0, new DateTime(r.ModifiedUtcTicks, DateTimeKind.Utc), r.Flags) :
                    map.Add(parent, Path.GetFileName(root.AsSpan()), 0, new DateTime(r.ModifiedUtcTicks, DateTimeKind.Utc), IndexEntryFlags.Directory);
            else translation[id] = map.Add(translation[r.Parent], built.Index.GetName(id), r.Size, new DateTime(r.ModifiedUtcTicks, DateTimeKind.Utc), r.Flags);
        }
        Interlocked.Add(ref errors, built.SkippedErrors); Interlocked.Increment(ref fullScans);
        }
        finally { Volatile.Write(ref scanning, false); Changed?.Invoke(this, EventArgs.Empty); }
    }
    private IndexBuildOptions WithProgress(IndexBuildOptions value) => value with
    {
        Progress = update =>
        {
            value.Progress?.Invoke(update);
            Volatile.Write(ref progressPercent, Math.Min(99, update.EstimatedPercent));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    };
    private void CompactIfNeeded()
    {
        var current = Snapshot;
        // Reclaim tombstones without a filesystem scan. The normal small-change path only copies blocks.
        if (current.Count < 4096) return;
        if (current.DeletedCount < current.Count / 4) return;
        var compact = new IndexSnapshotBuilder(); var translation = new int[current.Count];
        Array.Fill(translation, -1);
        for (int id = 0; id < current.Count; id++)
        {
            if ((id & 1023) == 0) Pause(); var r = current[id];
            if ((r.Flags & IndexEntryFlags.Deleted) != 0) continue;
            translation[id] = (r.Flags & IndexEntryFlags.Root) != 0 ? compact.AddRoot(current.GetName(id).ToString(), new DateTime(r.ModifiedUtcTicks, DateTimeKind.Utc)) :
                compact.Add(translation[r.Parent], current.GetName(id), r.Size, new DateTime(r.ModifiedUtcTicks, DateTimeKind.Utc), r.Flags);
        }
        var value = compact.Build(); map = new(value, userState, stop.Token); Publish(value);
    }
    private void Publish(CompactFileIndex value)
    {
        // Prepare numeric search orders on the gated background worker, before readers see this snapshot.
        value.GetPathOrder(userState, stop.Token);
        Volatile.Write(ref snapshot, value); Changed?.Invoke(this, EventArgs.Empty);
    }
    private void Persist()
    {
        if (store is null) return;
        Pause();
        lastSaveAttempt = clock.GetUtcNow();
        try { store.Save(Snapshot, stop.Token, userState); dirty = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(e); MarkDirty(); }
    }
    private void MarkDirty()
    {
        if (!dirty) dirtySince = clock.GetUtcNow();
        lastChange = clock.GetUtcNow(); dirty = true;
    }
    private DateTimeOffset CacheDue()
    {
        var quiet = lastChange + TimeSpan.FromSeconds(5);
        var maximumDelay = dirtySince + TimeSpan.FromMinutes(5);
        var desired = quiet < maximumDelay ? quiet : maximumDelay;
        var rateLimit = lastSaveAttempt + TimeSpan.FromMinutes(1);
        return desired > rateLimit ? desired : rateLimit;
    }
    private void SaveOnExit()
    {
        if (!dirty || store is null || userState.ShouldPauseBackgroundWork) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        try { store.Save(Snapshot, timeout.Token, userState); dirty = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { }
    }
    private void Error(Exception e) { Interlocked.Increment(ref errors); Volatile.Write(ref message, e.Message); }
    private bool SafeDirectory(string path)
    {
        if (new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network) throw new IOException("Ağ sürücüsü reddedildi.");
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            Pause(); var attributes = File.GetAttributes(current);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory) return false;
        }
        return true;
    }
    private bool Excluded(ReadOnlySpan<char> name, ReadOnlySpan<char> directory)
    {
        foreach (string pattern in options.ExcludedDirectories)
        {
            var exclude = pattern.AsSpan(); int separator = exclude.LastIndexOf(Path.DirectorySeparatorChar);
            if (separator < 0)
            {
                if (exclude.IndexOfAny('*', '?') < 0 ? IndexText.Compare(name, exclude) == 0 : IndexText.Match(name, exclude)) return true;
            }
            else if (IndexText.Compare(name, exclude[(separator + 1)..]) == 0 && directory.Length >= separator && IndexText.Compare(directory[^separator..], exclude[..separator]) == 0 &&
                (directory.Length == separator || directory[directory.Length - separator - 1] == Path.DirectorySeparatorChar)) return true;
        }
        return false;
    }
    private int EnsureDirectory(string path)
    {
        int found = map.FindPath(path); if (found >= 0) return found;
        if (!options.Roots.Any(root => IsWithin(path, root)) || IsCache(path) || !SafeDirectory(path)) return -1;
        bool root = options.Roots.Contains(path, StringComparer.Ordinal);
        string? parentPath = Path.GetDirectoryName(path);
        if (root) return map.Add(-1, path, 0, Directory.GetLastWriteTimeUtc(path), IndexEntryFlags.Directory | IndexEntryFlags.Root);
        if (parentPath is null || Excluded(Path.GetFileName(path.AsSpan()), parentPath)) return -1;
        int parent = EnsureDirectory(parentPath); if (parent < 0) return -1;
        return map.Add(parent, Path.GetFileName(path.AsSpan()), 0, Directory.GetLastWriteTimeUtc(path), IndexEntryFlags.Directory);
    }
    private void Reconcile(string path)
    {
        if (!options.Roots.Any(root => IsWithin(path, root)) || IsCache(path)) return;
        try
        {
            Pause();
            if (!SafeDirectory(path)) { map.RemoveSubtree(map.FindPath(path)); return; }
            int parent = EnsureDirectory(path); if (parent < 0) return;
            var pending = new Stack<int>(); pending.Push(parent);
            while (pending.TryPop(out parent))
            {
                Pause(); string directory = map.PathOf(parent);
                if (!SafeDirectory(directory)) { map.RemoveSubtree(parent); continue; }
                var seen = new HashSet<int>(); int currentParent = parent;
                var enumerable = new FileSystemEnumerable<int>(directory, (ref FileSystemEntry entry) =>
                {
                    int child = map.Find(currentParent, entry.FileName);
                    bool isNew = child < 0;
                    if (child >= 0 && ((map.Record(child).Flags & IndexEntryFlags.Directory) != 0) != entry.IsDirectory)
                    { map.RemoveSubtree(child); child = -1; isNew = true; }
                    if (child < 0) child = map.Add(currentParent, entry.FileName, entry.IsDirectory ? 0 : entry.Length, entry.LastWriteTimeUtc.UtcDateTime, entry.IsDirectory ? IndexEntryFlags.Directory : IndexEntryFlags.None);
                    else map.Update(child, entry.IsDirectory ? 0 : entry.Length, entry.LastWriteTimeUtc.UtcDateTime);
                    if (entry.IsDirectory && isNew) pending.Push(child);
                    return child;
                }, new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0, ReturnSpecialDirectories = false })
                {
                    ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                    {
                        Pause(); return (entry.Attributes & FileAttributes.ReparsePoint) == 0 && (!entry.IsDirectory || !Excluded(entry.FileName, entry.Directory));
                    }
                };
                foreach (int child in enumerable) seen.Add(child);
                for (int child = map.FirstChild(parent); child >= 0;)
                { int next = map.NextSibling(child); if (!seen.Contains(child)) map.RemoveSubtree(child); child = next; }
                map.Update(parent, 0, Directory.GetLastWriteTimeUtc(directory));
            }
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { map.RemoveSubtree(map.FindPath(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(e); }
    }
    public async ValueTask DisposeAsync()
    {
        bool started;
        lock (startGate)
        {
            if (disposed != 0) return;
            Volatile.Write(ref disposed, 1);
            started = worker is not null;
        }
        stop.Cancel(); wake.Set();
        if (started) try { await stopped.Task.ConfigureAwait(false); } finally { wake.Dispose(); stop.Dispose(); }
        else { wake.Dispose(); stop.Dispose(); }
    }
}
