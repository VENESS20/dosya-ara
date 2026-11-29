using System.Diagnostics;
using System.Text.RegularExpressions;
using DosyaAra.Core.FileSystem;
using DosyaAra.Core.Search;
using Xunit.Abstractions;
using DosyaAra.App;
using DosyaAra.App.Services;
using DosyaAra.App.ViewModels;
using System.Windows.Threading;

namespace DosyaAra.Tests;
public sealed class PerformanceTests(ITestOutputHelper output)
{
    [Fact, Trait("Category", "Performance")]
    public async Task Fifty_thousand_real_files_report_search_speedup_and_first_result()
    {
        using var tree = new TempTree();
        const int count = 50_000;
        var body = string.Concat(Enumerable.Repeat(new string('a', 250) + "\n", 64));
        for (int i = 0; i < count; i++)
        {
            tree.File($"d{i % 250}/f{i}.txt", (i % 50 == 0 ? "needle\n" : "absent\n") + body);
            if ((i + 1) % 10000 == 0) Console.WriteLine($"Benchmark fixture {i + 1}/{count}");
        }
        var regex = new Regex("needle", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
        var timer = Stopwatch.StartNew(); int reference = 0;
        foreach (var path in Directory.EnumerateFiles(tree.Root, "*", SearchOption.AllDirectories))
            foreach (var line in File.ReadLines(path)) foreach (Match match in regex.Matches(line)) reference++;
        timer.Stop(); var referenceSeconds = timer.Elapsed.TotalSeconds;
        Console.WriteLine($"Reference phase finished in {referenceSeconds:F6}s; starting parallel search.");
        double firstMilliseconds = -1;
        timer.Restart();
        var result = await new SearchEngine(new WindowsSearchFileSystem()).SearchAsync(new() { Roots = [tree.Root], ContentPattern = "needle" },
            new Receiver<FileSearchResult>(_ => Interlocked.CompareExchange(ref firstMilliseconds, timer.Elapsed.TotalMilliseconds, -1)));
        timer.Stop(); var parallelSeconds = timer.Elapsed.TotalSeconds;
        var lineResult = $"50,000 files; payload≈{count * (body.Length + 7L)} bytes; reference={referenceSeconds:F6}s; parallel={parallelSeconds:F6}s; speedup={referenceSeconds / parallelSeconds:F4}x; files/sec={count / parallelSeconds:F0}; first Core result={firstMilliseconds:F2}ms";
        output.WriteLine(lineResult); Console.WriteLine(lineResult);
        Assert.Empty(result.Issues); Assert.Equal(count, result.Progress.FilesExamined);
        Assert.Equal(reference, result.Files.Sum(f => f.Lines.Sum(l => l.Spans.Count))); Assert.Equal(1000, result.Files.Count);
        Assert.True(referenceSeconds / parallelSeconds >= 2, lineResult);
        double firstUi = -1, firstUiArrival = -1;
        await StaTest.Run(async () =>
        {
            var model = new MainViewModel(new WindowsSearchFileSystem(), new WindowTests.NoActions(), new WpfUiDispatcher(Dispatcher.CurrentDispatcher));
            model.AddRoot(tree.Root); model.ContentPattern = "needle";
            var window = new MainWindow(model);
            try
            {
                WindowTests.Draw(window); var uiTimer = Stopwatch.StartNew(); var search = model.SearchAsync();
                while (model.Results.Count == 0 && !search.IsCompleted) await Task.Delay(10);
                firstUiArrival = uiTimer.Elapsed.TotalMilliseconds;
                WindowTests.Draw(window); Assert.True(window.RecordResultFrame()); firstUi = uiTimer.Elapsed.TotalMilliseconds;
                Assert.NotNull(model.FirstDisplayedMilliseconds); await search; Assert.Equal(1000, model.Results.Count);
            }
            finally { model.Cancel(); window.Close(); }
        });
        output.WriteLine($"First result UI frame: {firstUi:F2} ms; first UI collection arrival: {firstUiArrival:F2} ms; layout/raster increment: {firstUi - firstUiArrival:F2} ms; real MainWindow/TreeView templates + layout + 1400x900 RenderTargetBitmap raster; window construction/initial empty frame excluded; separate search on same fixture after Core timings.");
        Console.WriteLine($"First result UI frame: {firstUi:F2} ms");
    }
}
