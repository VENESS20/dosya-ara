using DosyaAra.Core.Index;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class IndexPersistenceTests
{
    private sealed class CancelDuringWrite(CancellationTokenSource cancel) : IUserStateProvider
    {
        private int checks;
        public bool ShouldPauseBackgroundWork { get { if (Interlocked.Increment(ref checks) == 25) cancel.Cancel(); return false; } }
    }
    [Fact]
    public void Cancellation_during_streaming_preserves_old_cache_and_removes_only_its_temporary()
    {
        using var fixture = new IndexFixture(); var store = new IndexSnapshotStore(Path.Combine(fixture.Root, "index.bin"));
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(fixture.Root); builder.Add(root, "old.txt", 1, DateTime.UnixEpoch);
        var first = builder.Build(); store.Save(first);
        var growing = new IndexSnapshotBuilder(first);
        for (int i = 0; i < 100000; i++) growing.Add(root, $"row-{i}.txt", i, DateTime.UnixEpoch);
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => store.Save(growing.Build(), cancel.Token, new CancelDuringWrite(cancel)));
        Assert.Equal(first.Count, store.Load().Snapshot!.Count);
        Assert.Equal(new[] { "index.bin" }, Directory.GetFiles(fixture.Root).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Existing_cache_hardlink_is_rejected_without_changing_its_target()
    {
        using var fixture = new IndexFixture(); string target = Path.Combine(fixture.Root, "owned-user-example.txt"), link = Path.Combine(fixture.Root, "index.bin");
        File.WriteAllText(target, "must remain unchanged");
        using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
            { Arguments = $"/c mklink /H \"{link}\" \"{target}\"", CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
        { await process.WaitForExitAsync(); Assert.Equal(0, process.ExitCode); }
        var store = new IndexSnapshotStore(link); Assert.NotNull(store.Load().Error);
        Assert.ThrowsAny<IOException>(() => store.Save(new IndexSnapshotBuilder().Build()));
        Assert.Equal("must remain unchanged", File.ReadAllText(target));
    }

    [Fact]
    public void Roundtrip_atomic_replace_corruption_version_and_cancellation()
    {
        using var fixture = new IndexFixture();
        string path = Path.Combine(fixture.Root, "cache", "index.bin");
        var store = new IndexSnapshotStore(path, "roots-v1");
        Assert.Null(store.Load().Snapshot);
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(fixture.Root);
        for (int i = 0; i < 20000; i++) builder.Add(root, $"İŞ-{i}.txt", i, DateTime.UnixEpoch.AddDays(i % 10));
        var snapshot = builder.Build(); store.Save(snapshot);
        var loaded = store.Load(); Assert.Null(loaded.Error); Assert.NotNull(loaded.Snapshot);
        Assert.Equal(snapshot.Count, loaded.Snapshot.Count);
        for (int i = 0; i < snapshot.Count; i++) { Assert.Equal(snapshot[i], loaded.Snapshot[i]); Assert.Equal(snapshot.GetName(i).ToString(), loaded.Snapshot.GetName(i).ToString()); }
        var update = new IndexSnapshotBuilder(snapshot); update.Delete(1); update.Update(2, 999, DateTime.UnixEpoch);
        store.Save(update.Build());
        Assert.Equal(999, store.Load().Snapshot![2].Size);
        Assert.Null(new IndexSnapshotStore(path, "changed-roots").Load().Snapshot);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => store.Save(snapshot, cancel.Token));
        Assert.Equal(999, store.Load().Snapshot![2].Size);
        var bytes = File.ReadAllBytes(path);
        bytes[8] ^= 0x7F; File.WriteAllBytes(path, bytes);
        Assert.NotNull(store.Load().Error);
        store.Save(snapshot); bytes = File.ReadAllBytes(path); bytes[^40] ^= 0x20; File.WriteAllBytes(path, bytes);
        Assert.Null(store.Load().Snapshot); Assert.NotNull(store.Load().Error);
        File.WriteAllBytes(path, [1, 2, 3]); Assert.Null(store.Load().Snapshot);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public async Task Atomic_readers_observe_whole_old_or_new_snapshot()
    {
        using var fixture = new IndexFixture();
        var store = new IndexSnapshotStore(Path.Combine(fixture.Root, "index.bin"));
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(fixture.Root); builder.Add(root, "ışık.txt", 1, DateTime.UnixEpoch);
        var a = builder.Build(); var change = new IndexSnapshotBuilder(a); change.Update(1, 2, DateTime.UnixEpoch); var b = change.Build(); store.Save(a);
        var reader = Task.Run(() => { for (int i = 0; i < 30; i++) { var read = store.Load(); Assert.Null(read.Error); Assert.Contains(read.Snapshot![1].Size, new long[] { 1, 2 }); } });
        try { for (int i = 0; i < 10; i++) store.Save(i % 2 == 0 ? b : a); }
        finally { await reader; } // finish every reader before fixture cleanup, including assertion/failure paths
    }

    [Fact]
    public async Task Cache_reparse_directory_is_never_followed()
    {
        using var fixture = new IndexFixture();
        string target = Directory.CreateDirectory(Path.Combine(fixture.Root, "target")).FullName;
        string link = Path.Combine(fixture.Root, "cache-link");
        using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
            { Arguments = $"/c mklink /J \"{link}\" \"{target}\"", CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
        { await process.WaitForExitAsync(); Assert.Equal(0, process.ExitCode); }
        try
        {
            var store = new IndexSnapshotStore(Path.Combine(link, "index.bin"));
            Assert.Null(store.Load().Snapshot);
            Assert.ThrowsAny<IOException>(() => store.Save(new IndexSnapshotBuilder().Build()));
            Assert.Empty(Directory.GetFileSystemEntries(target));
        }
        finally { Directory.Delete(link); }
    }
}
