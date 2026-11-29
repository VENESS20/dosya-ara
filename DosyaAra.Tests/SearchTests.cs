using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using DosyaAra.Core.Search;

namespace DosyaAra.Tests;
public sealed class SearchTests
{
    private static SearchOptions Options(FakeFileSystem fs, string? text = "needle") => new() { Roots = [fs.Root], ContentPattern = text };
    [Fact]
    public async Task Non_seekable_short_reads_and_multibyte_character_split_at_sample_boundary_are_replayed_correctly()
    {
        var fs = new FakeFileSystem { StreamFactory = bytes => new ChunkStream(bytes) };
        fs.File("boundary", new string('a', 8191) + "€ needle");
        var result = await new SearchEngine(fs).SearchAsync(Options(fs, "€ needle"));
        Assert.Equal(8191, Assert.Single(Assert.Single(Assert.Single(result.Files).Lines).Spans).Start);
        Assert.Empty(result.Issues);
    }
    [Fact]
    public async Task Late_utf16_nul_and_truncated_utf16_are_rejected_and_parallel_searches_are_independent()
    {
        var fs = new FakeFileSystem(); var encoding = new UnicodeEncoding(false, true);
        fs.File("nul", "", bytes: encoding.GetPreamble().Concat(encoding.GetBytes("needle\n" + new string('x', 9000) + "\0")).ToArray());
        fs.File("bad", "", bytes: [255, 254, 65]);
        var result = await new SearchEngine(fs).SearchAsync(Options(fs));
        Assert.Empty(result.Files); Assert.Equal(1, result.Progress.BinaryFilesSkipped); Assert.Equal(1, result.Progress.Errors);
        fs = new(); var a = fs.File("a", "alpha"); var b = fs.File("b", "beta"); var engine = new SearchEngine(fs);
        var roots = new List<string> { fs.Root };
        var first = engine.SearchAsync(Options(fs, "alpha") with { Roots = roots }); roots.Clear();
        var second = engine.SearchAsync(Options(fs, "beta"));
        Assert.Equal(a, Assert.Single((await first).Files).FullPath); Assert.Equal(b, Assert.Single((await second).Files).FullPath);
    }
    private sealed class ChunkStream(byte[] data) : Stream
    {
        private readonly MemoryStream inner = new(data, false);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(count, 127));
        public override int Read(Span<byte> buffer) => inner.Read(buffer[..Math.Min(buffer.Length, 127)]);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => inner.ReadAsync(buffer[..Math.Min(buffer.Length, 127)], token);
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Literal_regex_word_case_and_context_preserve_line_numbers_and_offsets()
    {
        var fs = new FakeFileSystem(); fs.File("a.txt", "before\r\nneedle NEEDLE\nlast"); var engine = new SearchEngine(fs);
        var result = await engine.SearchAsync(Options(fs)); var line = Assert.Single(Assert.Single(result.Files).Lines);
        Assert.Equal(2, line.LineNumber); Assert.Equal("before", line.Before); Assert.Equal("last", line.After);
        Assert.Equal(new[] { new MatchSpan(0, 6), new MatchSpan(7, 6) }, line.Spans);
        var sensitive = await engine.SearchAsync(Options(fs) with { CaseSensitive = true }); Assert.Single(sensitive.Files[0].Lines[0].Spans);
        var regex = await engine.SearchAsync(Options(fs, "n[a-z]+") with { UseRegex = true }); Assert.Equal(2, regex.Files[0].Lines[0].Spans.Count);
        fs = new(); fs.File("word.txt", "cat concatenate cat_ cat1 (cat) cat\u0301");
        var words = await new SearchEngine(fs).SearchAsync(Options(fs, "cat") with { WholeWord = true });
        Assert.Equal(2, words.Files[0].Lines[0].Spans.Count);
    }
    [Fact]
    public async Task Turkish_and_invariant_matching_do_not_depend_on_current_culture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            var fs = new FakeFileSystem(); fs.File("İstanbul.txt", "I i İ ı\nçağrı İSTANBUL");
            foreach (var culture in new[] { "en-US", "tr-TR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                var result = await new SearchEngine(fs).SearchAsync(Options(fs, "i")); Assert.Equal(2, result.Files[0].Lines[0].Spans.Count);
                var exact = await new SearchEngine(fs).SearchAsync(Options(fs, "çağrı İSTANBUL") with { CaseSensitive = true }); Assert.Equal(2, exact.Files[0].Lines[0].LineNumber);
            }
        }
        finally { CultureInfo.CurrentCulture = original; }
    }
    [Fact]
    public async Task Names_extensions_size_and_utc_dates_combine_with_content_inclusively()
    {
        var fs = new FakeFileSystem(); var time = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var wanted = fs.File("Report1.TXT", "needle", modified: time); fs.File("Report12.txt", "needle", modified: time);
        fs.File("Report2.csv", "needle", modified: time); fs.File("Report3.txt", "needle too long", modified: time);
        fs.File("Report4.txt", "needle", modified: time.AddTicks(-1));
        var result = await new SearchEngine(fs).SearchAsync(Options(fs) with { NamePattern = "report?.*", Extensions = ["txt"], MinimumBytes = 6, MaximumBytes = 6, ModifiedFromUtc = time, ModifiedToUtc = time });
        Assert.Equal(wanted, Assert.Single(result.Files).FullPath);
    }
    [Fact]
    public async Task Recursion_exclusions_links_duplicate_roots_and_name_only_do_not_open_content()
    {
        var fs = new FakeFileSystem(); var sub = fs.Directory("sub"); var excluded = fs.Directory("node_modules"); var link = fs.Directory("cycle", link: true);
        fs.File("a.bin", "", bytes: [0, 1, 0]); fs.File("b.bin", "", sub, [0]); fs.File("hidden", "needle", excluded); fs.File("target", "needle", link);
        var engine = new SearchEngine(fs); var all = await engine.SearchAsync(Options(fs, null) with { Roots = [fs.Root, sub, fs.Root] });
        Assert.Equal(2, all.Files.Count); Assert.Equal(0, fs.Opens); Assert.All(all.Files, f => Assert.Empty(f.Lines));
        var flat = await engine.SearchAsync(Options(fs, null) with { IncludeSubdirectories = false }); Assert.Single(flat.Files);
    }
    [Fact]
    public async Task Empty_long_zero_length_regex_and_late_binary_or_invalid_encoding_are_safe()
    {
        var fs = new FakeFileSystem(); fs.File("empty", ""); fs.File("long", new string('x', 300_000) + "needle");
        fs.File("late-nul", "needle\n" + new string('a', 9000) + "\0");
        fs.File("bad", "", bytes: Encoding.UTF8.GetBytes("needle\n" + new string('a', 9000)).Concat(new byte[] { 255 }).ToArray());
        var result = await new SearchEngine(fs).SearchAsync(Options(fs));
        Assert.EndsWith("long", Assert.Single(result.Files).FullPath); Assert.Equal(300000, result.Files[0].Lines[0].Spans[0].Start);
        Assert.Equal(1, result.Progress.BinaryFilesSkipped); Assert.Equal(1, result.Progress.Errors);
        fs = new(); fs.File("zero", "abc");
        result = await new SearchEngine(fs).SearchAsync(Options(fs, "^|$") with { UseRegex = true });
        Assert.Equal(new[] { new MatchSpan(0, 0), new MatchSpan(3, 0) }, result.Files[0].Lines[0].Spans);
    }
    [Fact]
    public async Task All_supported_encodings_are_searched_and_encoding_is_reported()
    {
        var fs = new FakeFileSystem();
        foreach (var encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), new UnicodeEncoding(false, true), new UnicodeEncoding(true, true), new UnicodeEncoding(false, false), new UnicodeEncoding(true, false) })
            fs.File(Guid.NewGuid().ToString(), "", bytes: encoding.GetPreamble().Concat(encoding.GetBytes("before\nneedle Türkçe\nafter")).ToArray());
        var result = await new SearchEngine(fs).SearchAsync(Options(fs)); Assert.Equal(6, result.Files.Count); Assert.Empty(result.Issues);
        Assert.All(result.Files, f => { Assert.NotNull(f.EncodingName); Assert.Equal(2, f.Lines[0].LineNumber); });
    }
    [Fact]
    public async Task Inaccessible_deleted_files_and_directory_errors_are_counted_without_losing_siblings()
    {
        var fs = new FakeFileSystem(); fs.File("good", "needle"); fs.File("denied", "needle"); fs.File("gone", "needle"); var blocked = fs.Directory("blocked");
        fs.BeforeOpen = (path, _) => { if (path.EndsWith("denied")) throw new UnauthorizedAccessException(); if (path.EndsWith("gone")) throw new FileNotFoundException(); };
        fs.BeforeEnumerate = (path, _) => { if (path == blocked) throw new UnauthorizedAccessException(); };
        var result = await new SearchEngine(fs).SearchAsync(Options(fs)); Assert.Single(result.Files); Assert.Equal(3, result.Progress.Errors); Assert.Equal(3, result.Issues.Count);
    }
    [Fact]
    public async Task Cancellation_stops_under_one_second_and_partial_results_match_final_counts()
    {
        var fs = new FakeFileSystem(); for (int i = 0; i < 100; i++) fs.File($"f{i}", "needle");
        using var entered = new ManualResetEventSlim(); using var cancel = new CancellationTokenSource();
        fs.BeforeOpen = (_, token) => { entered.Set(); token.WaitHandle.WaitOne(); token.ThrowIfCancellationRequested(); };
        var task = new SearchEngine(fs).SearchAsync(Options(fs) with { QueueCapacity = 1 }, cancellationToken: cancel.Token);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5))); var timer = Stopwatch.StartNew(); cancel.Cancel();
        var result = await task.WaitAsync(TimeSpan.FromSeconds(2)); timer.Stop();
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(1)); Assert.True(result.IsCancelled); Assert.Equal(result.Files.Count, result.Progress.FilesMatched); Assert.True(result.Progress.IsFinal);
    }
    [Fact]
    public async Task Live_results_arrive_before_completion_and_parallelism_is_bounded()
    {
        var fs = new FakeFileSystem(); for (int i = 0; i < 12; i++) fs.File($"f{i}", "needle");
        int active = 0, maximum = 0; var seen = new ConcurrentBag<string>();
        fs.BeforeOpen = (_, _) => { var count = Interlocked.Increment(ref active); int previous; do { previous = maximum; } while (count > previous && Interlocked.CompareExchange(ref maximum, count, previous) != previous); Thread.Sleep(15); Interlocked.Decrement(ref active); };
        var engine = new SearchEngine(fs); var progress = new ConcurrentQueue<SearchProgress>();
        var result = await engine.SearchAsync(Options(fs) with { MaxParallelism = 4, QueueCapacity = 2 }, new Receiver<FileSearchResult>(f => seen.Add(f.FullPath)), new Receiver<SearchProgress>(progress.Enqueue));
        Assert.Equal(12, seen.Count); Assert.InRange(maximum, 2, 4); Assert.Equal(12, result.Progress.FilesExamined);
        Assert.Contains(progress, p => !p.IsFinal && p.FilesMatched > 0 && p.FilesMatched < 12);
        Assert.True(progress.Last().IsFinal);
    }
    [Fact]
    public async Task Bad_and_hostile_regexes_are_validated_or_time_out_and_callback_failure_does_not_hang_queue()
    {
        var fs = new FakeFileSystem(); fs.File("hostile", new string('a', 30000) + "!"); var engine = new SearchEngine(fs);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => engine.SearchAsync(Options(fs, "[") with { UseRegex = true }));
        var result = await engine.SearchAsync(Options(fs, "(a+)+$") with { UseRegex = true, RegexTimeout = TimeSpan.FromMilliseconds(10) }).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(result.Files); Assert.Equal("RegexTimeout", Assert.Single(result.Issues).Kind);
        fs = new(); for (int i = 0; i < 100; i++) fs.File($"f{i}", "needle");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SearchEngine(fs).SearchAsync(Options(fs) with { QueueCapacity = 1 }, new Receiver<FileSearchResult>(_ => throw new InvalidOperationException("consumer"))).WaitAsync(TimeSpan.FromSeconds(5)));
    }
    [Fact]
    public async Task Invalid_ranges_and_already_cancelled_request_do_not_start_io()
    {
        var fs = new FakeFileSystem(); var engine = new SearchEngine(fs);
        foreach (var options in new[] { Options(fs) with { MinimumBytes = -1 }, Options(fs) with { MinimumBytes = 5, MaximumBytes = 1 }, Options(fs) with { MaxParallelism = 0 }, Options(fs) with { QueueCapacity = 0 }, Options(fs) with { RegexTimeout = Timeout.InfiniteTimeSpan } })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => engine.SearchAsync(options));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        var result = await engine.SearchAsync(Options(fs), cancellationToken: cancellation.Token); Assert.True(result.IsCancelled); Assert.Equal(0, fs.Opens);
    }
}
