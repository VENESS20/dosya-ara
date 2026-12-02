using System.Collections.Concurrent;
using System.Security.AccessControl;
using System.Security.Principal;
using DosyaAra.Core.Index;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class IndexWorkerTests
{
    [Fact]
    public async Task Progress_observer_failure_is_fatal_instead_of_silently_skipping_a_directory()
    {
        using var fixture = new IndexFixture(); int reports = 0;
        await Assert.ThrowsAsync<IOException>(async () => await new FileIndexBuilder().BuildAsync(new()
        {
            Roots = [fixture.Root], MaxWorkers = 1,
            Progress = _ => { if (Interlocked.Increment(ref reports) == 1) throw new IOException("observer failure"); }
        }, new ActiveUser()).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Scan_progress_reports_discovered_work_and_finishes_without_an_idle_timer()
    {
        using var fixture = new IndexFixture();
        for (int i = 0; i < 12; i++) Directory.CreateDirectory(Path.Combine(fixture.Root, $"dir-{i}"));
        var reports = new ConcurrentQueue<IndexBuildProgress>();
        var result = await new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root], Progress = reports.Enqueue }, new ActiveUser());
        Assert.NotEmpty(reports); var final = reports.Last();
        Assert.Equal(result.Index.Count, final.Entries); Assert.Equal(100, final.EstimatedPercent);
        Assert.All(reports, value => Assert.InRange(value.EstimatedPercent, 0, 100));
        int count = reports.Count; await Task.Delay(350); Assert.Equal(count, reports.Count);
    }

    private sealed class UserState : IUserStateProvider
    {
        internal volatile bool Paused = true;
        internal int Checks;
        internal int PauseAfter;
        public bool ShouldPauseBackgroundWork { get { if (Interlocked.Increment(ref Checks) == PauseAfter) Paused = true; return Paused; } }
    }

    [Fact]
    public async Task Workers_are_bounded_low_priority_pause_resume_and_exit()
    {
        using var fixture = new IndexFixture();
        File.WriteAllText(Path.Combine(fixture.Root, "one.txt"), "one");
        var user = new UserState();
        var started = new ConcurrentBag<(IndexWorkerState State, Thread Thread)>();
        var task = new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root], MaxWorkers = int.MaxValue,
            WorkerStarted = state => started.Add((state, Thread.CurrentThread)) }, user);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref user.Checks) > 0, 5000));
        await Task.Delay(220);
        // No root metadata was read before the user resumed: this new file must also be indexed.
        File.WriteAllText(Path.Combine(fixture.Root, "two.txt"), "two");
        Assert.False(task.IsCompleted);
        user.Paused = false;
        var result = await task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(3, result.Index.Count);
        Assert.Equal(Math.Max(1, Environment.ProcessorCount / 4), result.WorkerCount);
        Assert.Equal(result.WorkerCount, started.Count);
        Assert.All(started, worker => { Assert.Equal(ThreadPriority.BelowNormal, worker.State.RequestedPriority); Assert.True(worker.State.WindowsBackgroundMode); });
        Assert.True(SpinWait.SpinUntil(() => started.All(w => !w.Thread.IsAlive), 3000));
        int checks = user.Checks;
        await Task.Delay(220);
        Assert.Equal(checks, user.Checks); // no idle timer or worker left behind
    }

    [Fact]
    public async Task Literal_exclusions_keep_lookalikes_and_wildcards_remain_anchored()
    {
        using var fixture = new IndexFixture();
        foreach (string name in new[] { "$Recycle.Bin", "archive-$Recycle.Bin-backup", "System Volume Information", "System Volume Information notes", ".git", ".github", "skip-cache", "keep-skip-cache" })
            Directory.CreateDirectory(Path.Combine(fixture.Root, name));
        var built = await new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root],
            ExcludedDirectories = ["$Recycle.Bin", "System Volume Information", ".git", "skip*"] }, new ActiveUser());
        Assert.Equal(new[] { ".github", "archive-$Recycle.Bin-backup", "keep-skip-cache", "System Volume Information notes" }.Order(),
            Enumerable.Range(1, built.Index.Count - 1).Select(i => built.Index.GetName(i).ToString()).Order());
    }

    [Fact]
    public async Task Skipped_entries_also_observe_fullscreen_and_cancellation()
    {
        using var fixture = new IndexFixture();
        for (int i = 0; i < 200; i++) Directory.CreateDirectory(Path.Combine(fixture.Root, $"skip-{i}"));
        using var cancel = new CancellationTokenSource();
        var user = new UserState { Paused = false, PauseAfter = 25 };
        var task = new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root], MaxWorkers = 1, ExcludedDirectories = ["skip*"] }, user, cancel.Token);
        Assert.True(SpinWait.SpinUntil(() => user.Paused || task.IsCompleted, 5000));
        Assert.True(user.Paused, "MoveNext içindeki atlanan girdiler de duraklama denetimi yapmalı.");
        Assert.False(task.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task Fullscreen_entered_mid_scan_pauses_and_resumes_existing_workers()
    {
        using var fixture = new IndexFixture();
        for (int i = 0; i < 200; i++) File.WriteAllText(Path.Combine(fixture.Root, $"item-{i}.txt"), "item");
        var user = new UserState { Paused = false, PauseAfter = 25 };
        var task = new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root], MaxWorkers = 1 }, user);
        Assert.True(SpinWait.SpinUntil(() => user.Paused, 5000));
        await Task.Delay(220);
        Assert.False(task.IsCompleted);
        user.Paused = false;
        var result = await task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(201, result.Index.Count);
    }

    [Fact]
    public async Task Cancel_during_fullscreen_wait_stops_every_worker_promptly()
    {
        using var fixture = new IndexFixture();
        using var cancel = new CancellationTokenSource();
        var user = new UserState();
        var threads = new ConcurrentBag<Thread>();
        var task = new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root], WorkerStarted = _ => threads.Add(Thread.CurrentThread) }, user, cancel.Token);
        Assert.True(SpinWait.SpinUntil(() => user.Checks > 0, 5000));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.True(SpinWait.SpinUntil(() => threads.All(t => !t.IsAlive), 3000));
    }

    [Fact]
    public async Task Access_denied_is_counted_without_losing_accessible_siblings()
    {
        using var fixture = new IndexFixture();
        var blocked = Directory.CreateDirectory(Path.Combine(fixture.Root, "blocked"));
        File.WriteAllText(Path.Combine(fixture.Root, "visible.txt"), "visible");
        var restricted = blocked.GetAccessControl();
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        restricted.AddAccessRule(deny);
        blocked.SetAccessControl(restricted);
        try
        {
            var result = await new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root] }, new ActiveUser());
            Assert.Equal(1, result.SkippedErrors);
            Assert.Single(result.ErrorSamples);
            Assert.Contains(Enumerable.Range(1, result.Index.Count - 1), i => result.Index.GetName(i).SequenceEqual("visible.txt"));
        }
        finally { restricted.RemoveAccessRuleSpecific(deny); blocked.SetAccessControl(restricted); }
    }

    [Fact]
    public async Task Explicit_nested_root_survives_parent_exclusions_and_inaccessible_parent()
    {
        using var fixture = new IndexFixture();
        string nested = Directory.CreateDirectory(Path.Combine(fixture.Root, "$Recycle.Bin")).FullName;
        string file = Path.Combine(nested, "selected.txt");
        File.WriteAllText(file, "selected");
        var builder = new FileIndexBuilder();
        var result = await builder.BuildAsync(new() { Roots = [fixture.Root, nested] }, new ActiveUser());
        Assert.Single(new IndexSearchEngine().Search(result.Index, IndexQueryParser.Parse("selected.txt")).Ids);
        var parent = new DirectoryInfo(fixture.Root);
        var acl = parent.GetAccessControl();
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        acl.AddAccessRule(deny); parent.SetAccessControl(acl);
        try
        {
            result = await builder.BuildAsync(new() { Roots = [fixture.Root, nested] }, new ActiveUser());
            Assert.Equal(1, result.SkippedErrors);
            Assert.Single(new IndexSearchEngine().Search(result.Index, IndexQueryParser.Parse("selected.txt")).Ids);
        }
        finally { acl.RemoveAccessRuleSpecific(deny); parent.SetAccessControl(acl); }
    }

    [Fact]
    public async Task Known_reparse_roots_ancestors_and_children_are_not_followed_and_errors_are_counted()
    {
        using var fixture = new IndexFixture();
        string target = Directory.CreateDirectory(Path.Combine(fixture.Root, "target")).FullName;
        Directory.CreateDirectory(Path.Combine(target, "child"));
        File.WriteAllText(Path.Combine(target, "secret.txt"), "secret");
        string scan = Directory.CreateDirectory(Path.Combine(fixture.Root, "scan")).FullName;
        string link = Path.Combine(scan, "link");
        // Junction creation uses the same project-owned paths; no admin privilege is requested.
        using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
            { Arguments = $"/c mklink /J \"{link}\" \"{target}\"", CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
        { await process.WaitForExitAsync(); Assert.Equal(0, process.ExitCode); }
        try
        {
            var builder = new FileIndexBuilder();
            var result = await builder.BuildAsync(new() { Roots = [scan] }, new ActiveUser());
            Assert.Equal(1, result.Index.Count); Assert.Equal(1, result.SkippedReparsePoints);
            foreach (string root in new[] { link, Path.Combine(link, "child") })
            {
                result = await builder.BuildAsync(new() { Roots = [root] }, new ActiveUser());
                Assert.Equal(0, result.Index.Count); Assert.Equal(1, result.SkippedReparsePoints);
            }
            result = await builder.BuildAsync(new() { Roots = [Path.Combine(scan, "missing")] }, new ActiveUser());
            Assert.Equal(1, result.SkippedErrors); Assert.Single(result.ErrorSamples);
        }
        finally { Directory.Delete(link); } // remove only the junction, before recursive fixture cleanup
    }

    [Theory]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\?\C:\test")]
    [InlineData(@"\\.\C:\test")]
    public void Network_and_device_paths_are_rejected_before_io(string path)
        => Assert.Throws<ArgumentException>(() => { _ = new FileIndexBuilder().BuildAsync(new() { Roots = [path] }); });
}
