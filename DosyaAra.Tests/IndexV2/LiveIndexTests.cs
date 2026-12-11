using DosyaAra.Core.Index;
using System.Diagnostics;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class LiveIndexTests
{
    private sealed class User : IUserStateProvider
    {
        internal volatile bool Paused, Idle;
        public bool ShouldPauseBackgroundWork => Paused;
        public bool IsIdle => Idle;
    }
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    [Fact]
    public async Task Cached_search_is_immediately_available_when_starting_during_fullscreen()
    {
        using var fixture = new IndexFixture(); string data = Directory.CreateDirectory(Path.Combine(fixture.Root, "data")).FullName;
        var store = new IndexSnapshotStore(Path.Combine(fixture.Root, "cache", "index.bin"));
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(data); builder.Add(root, "cached.txt", 1, DateTime.UnixEpoch); store.Save(builder.Build());
        var user = new User { Paused = true };
        await using var live = new LiveFileIndex(new() { Roots = [data] }, store, user);
        await live.StartAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Contains(Path.Combine(data, "cached.txt"), Paths(live.Snapshot));
        Assert.Equal(0, live.Status.FullScans);
    }

    [Fact]
    public async Task Maintenance_repairs_watcher_for_an_initially_missing_root()
    {
        using var fixture = new IndexFixture(); string data = Path.Combine(fixture.Root, "later");
        var user = new User { Idle = true }; var clock = new Clock();
        await using var live = new LiveFileIndex(new() { Roots = [data] }, userState: user, clock: clock);
        await live.StartAsync(); Assert.Equal(0, live.Snapshot.SearchableCount);
        Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "initial.txt"), "initial");
        clock.Now = clock.Now.AddHours(7); live.CheckMaintenance();
        await Until(() => live.Snapshot.SearchableCount == 1);
        string next = Path.Combine(data, "after-recovery.txt"); File.WriteAllText(next, "next");
        await Until(() => Paths(live.Snapshot).Contains(next));
    }

    [Fact]
    public async Task Cached_results_are_available_before_background_refresh_and_corrupt_cache_rebuilds()
    {
        using var fixture = new IndexFixture(); string data = Directory.CreateDirectory(Path.Combine(fixture.Root, "data")).FullName;
        string actual = Path.Combine(data, "actual.txt"); File.WriteAllText(actual, "actual");
        var store = new IndexSnapshotStore(Path.Combine(fixture.Root, "cache", "index.bin"));
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(data); builder.Add(root, "stale.txt", 1, DateTime.UnixEpoch); store.Save(builder.Build());
        var user = new User(); int starts = 0;
        await using (var live = new LiveFileIndex(new() { Roots = [data], WorkerStarted = _ => { if (Interlocked.Increment(ref starts) == 2) user.Paused = true; } }, store, user))
        {
            await live.StartAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Until(() => user.Paused);
            Assert.Contains(Path.Combine(data, "stale.txt"), Paths(live.Snapshot));
            Assert.Equal(0, live.Status.FullScans);
            user.Paused = false;
            await Until(() => Paths(live.Snapshot).Contains(actual) && !Paths(live.Snapshot).Any(p => p.EndsWith("stale.txt")));
        }
        File.WriteAllBytes(store.FilePath, [0, 1, 2]);
        await using var recovered = new LiveFileIndex(new() { Roots = [data] }, store, new User());
        await recovered.StartAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(actual, Paths(recovered.Snapshot)); Assert.NotNull(store.Load().Snapshot);
    }

    [Fact]
    public async Task Shutdown_cancels_a_paused_watcher_and_releases_every_owned_thread()
    {
        using var fixture = new IndexFixture(); var user = new User();
        var threads = new System.Collections.Concurrent.ConcurrentBag<Thread>();
        var live = new LiveFileIndex(new() { Roots = [fixture.Root], WorkerStarted = _ => threads.Add(Thread.CurrentThread) }, userState: user);
        await live.StartAsync(); user.Paused = true;
        File.WriteAllText(Path.Combine(fixture.Root, "pending.txt"), "pending");
        await Task.Delay(650);
        await live.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1));
        Assert.True(SpinWait.SpinUntil(() => threads.All(t => !t.IsAlive), 3000));
    }

    [Fact]
    public async Task Concurrent_start_and_dispose_completes_cleanly_without_disposed_worker_crash()
    {
        using var fixture = new IndexFixture();
        for (int i = 0; i < 10; i++)
        {
            var live = new LiveFileIndex(new() { Roots = [fixture.Root] }, userState: new User());
            var start = Task.Run(() => live.StartAsync());
            var dispose = Task.Run(() => live.DisposeAsync().AsTask());
            await dispose.WaitAsync(TimeSpan.FromSeconds(5));
            try { await start.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { }
        }
    }

    [Fact]
    public async Task Real_watcher_create_change_rename_move_delete_are_consistent_within_two_seconds()
    {
        using var fixture = new IndexFixture();
        string data = Directory.CreateDirectory(Path.Combine(fixture.Root, "data")).FullName;
        string a = Directory.CreateDirectory(Path.Combine(data, "a")).FullName;
        string b = Directory.CreateDirectory(Path.Combine(data, "b")).FullName;
        var store = new IndexSnapshotStore(Path.Combine(fixture.Root, "cache", "index.bin"));
        await using var live = new LiveFileIndex(new() { Roots = [data] }, store, new User());
        await live.StartAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var frozen = live.Snapshot;
        string file = Path.Combine(a, "İŞ.txt"); File.WriteAllText(file, "first");
        await Until(() => Paths(live.Snapshot).Contains(file));
        Assert.DoesNotContain(file, Paths(frozen));
        File.WriteAllText(file, "a longer body");
        await Until(() => Find(live.Snapshot, file) is int id && live.Snapshot[id].Size == 13);
        string renamed = Path.Combine(a, "ışık.md"); File.Move(file, renamed);
        await Until(() => Paths(live.Snapshot).Contains(renamed) && !Paths(live.Snapshot).Contains(file));
        string moved = Path.Combine(b, "moved"); Directory.Move(a, moved);
        string movedFile = Path.Combine(moved, "ışık.md");
        await Until(() => Paths(live.Snapshot).Contains(movedFile) && !Paths(live.Snapshot).Any(p => p == a || p.StartsWith(a + "\\")));
        File.Delete(movedFile);
        await Until(() => !Paths(live.Snapshot).Contains(movedFile));
        var expected = Directory.EnumerateFileSystemEntries(data, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal);
        Assert.Equal(expected, Paths(live.Snapshot).Order(StringComparer.Ordinal));
        Assert.Equal(1, live.Status.FullScans); Assert.True(live.Status.UpdateBatches >= 5);
        Assert.NotNull(store.Load().Snapshot);
    }

    [Fact]
    public async Task Fullscreen_pauses_event_processing_overflow_recovers_only_affected_root_and_maintenance_is_six_hour_idle_only()
    {
        using var fixture = new IndexFixture();
        string a = Directory.CreateDirectory(Path.Combine(fixture.Root, "a")).FullName;
        string b = Directory.CreateDirectory(Path.Combine(fixture.Root, "b")).FullName;
        File.WriteAllText(Path.Combine(b, "keep.txt"), "keep");
        var user = new User(); var clock = new Clock();
        await using var live = new LiveFileIndex(new() { Roots = [a, b] }, userState: user, clock: clock);
        await live.StartAsync(); var before = live.Snapshot;
        user.Paused = true; string path = Path.Combine(a, "paused.txt"); File.WriteAllText(path, "paused");
        live.NotifyOverflow(a);
        await Task.Delay(750); Assert.Same(before, live.Snapshot);
        user.Paused = false;
        await Until(() => Paths(live.Snapshot).Contains(path));
        Assert.Equal(2, live.Status.FullScans);
        Assert.Contains(Path.Combine(b, "keep.txt"), Paths(live.Snapshot));
        clock.Now = clock.Now.AddHours(5); user.Idle = true; live.CheckMaintenance();
        await Task.Delay(150); Assert.Equal(2, live.Status.FullScans);
        clock.Now = clock.Now.AddHours(2); user.Idle = false; live.CheckMaintenance();
        await Task.Delay(150); Assert.Equal(2, live.Status.FullScans);
        user.Idle = true; live.CheckMaintenance(); await Until(() => live.Status.FullScans == 3);
        live.CheckMaintenance(); await Task.Delay(150); Assert.Equal(3, live.Status.FullScans);
    }

    [Fact]
    public async Task Incremental_new_subtrees_obey_exclusions_and_do_not_follow_junctions()
    {
        using var fixture = new IndexFixture();
        string data = Directory.CreateDirectory(Path.Combine(fixture.Root, "data")).FullName;
        string target = Directory.CreateDirectory(Path.Combine(fixture.Root, "target")).FullName;
        File.WriteAllText(Path.Combine(target, "secret.txt"), "secret");
        await using var live = new LiveFileIndex(new() { Roots = [data] }, userState: new User()); await live.StartAsync();
        string excluded = Directory.CreateDirectory(Path.Combine(data, "$Recycle.Bin")).FullName;
        File.WriteAllText(Path.Combine(excluded, "hidden.txt"), "hidden");
        string branch = Directory.CreateDirectory(Path.Combine(data, "branch", "child")).FullName;
        string file = Path.Combine(branch, "visible.txt"); File.WriteAllText(file, "visible");
        string link = Path.Combine(data, "link");
        using (var process = Process.Start(new ProcessStartInfo("cmd.exe") { Arguments = $"/c mklink /J \"{link}\" \"{target}\"", CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
        { await process.WaitForExitAsync(); Assert.Equal(0, process.ExitCode); }
        try
        {
            await Until(() => Paths(live.Snapshot).Contains(file));
            Assert.DoesNotContain(Paths(live.Snapshot), p => p.Contains("hidden.txt") || p.Contains("secret.txt") || p == link);
        }
        finally { Directory.Delete(link); }
    }
    private static string[] Paths(CompactFileIndex index) => new IndexSearchEngine().Search(index, IndexQueryParser.Parse("")).Ids.Select(index.GetPath).ToArray();
    private static int? Find(CompactFileIndex index, string path) => Enumerable.Range(0, index.Count).Where(i => (index[i].Flags & IndexEntryFlags.Deleted) == 0 && index.GetPath(i) == path).Select(i => (int?)i).FirstOrDefault();
    private static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(15);
        Assert.True(condition(), "Canlı dizin iki saniyede tutarlı olmadı.");
    }
}
