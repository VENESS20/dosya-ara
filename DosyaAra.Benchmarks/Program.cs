using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DosyaAra.Core.Index;

namespace DosyaAra.Benchmarks;

internal static class Program
{
    private static readonly DateTime Date = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private sealed record QueryMetric(string Query, int Results, double FirstSearchMs, int WarmupSearches, double MedianMs, double P95Ms, double MaximumMs);
    private sealed record Report(int Entries, int NameCharacters, long CompactBytes, double BuildMs, long ManagedDeltaBytes,
        long WorkingSetDeltaBytes, long WholeProcessWorkingSetBytes, QueryMetric[] Queries, double SaveMs,
        double LoadMs = 0, string? CachePath = null);

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--diagnose") return ScanDiagnostics.Run(args[1]);
            int count = args.Length > 0 ? int.Parse(args[0]) : 500_000;
            if (count is < 1000 or > 2_000_000) throw new ArgumentException("Girdi sayısı1000–2000000 olmalı.");
            bool probe = args.Contains("--probe");
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            if (!File.Exists(Path.Combine(root, "docs", "SPEC-V2.md"))) throw new InvalidOperationException("Proje kökü doğrulanamadı.");
            string folder = Directory.CreateDirectory(Path.Combine(root, "work", "index-measurements", count + "-" + Guid.NewGuid().ToString("N"))).FullName;
            Warmup(folder);
            Report report = Measure(count, probe ? 1 : 30, folder);
            Collect(); // original snapshot/lookup are out of scope before the independent load measurement
            var timer = Stopwatch.StartNew();
            var loaded = new IndexSnapshotStore(report.CachePath!, "benchmark-" + count).Load();
            timer.Stop();
            if (loaded.Snapshot?.Count != count) throw new InvalidOperationException(loaded.Error ?? "Yüklenen girdi sayısı yanlış.");
            report = report with { LoadMs = timer.Elapsed.TotalMilliseconds };
            string json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(folder, "results.json"), json);
            Console.WriteLine(json); Console.WriteLine("Artifact: " + Path.Combine(folder, "results.json"));
            GC.KeepAlive(loaded);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Warmup(string folder)
    {
        var small = Build(2000, folder);
        foreach (string query in new[] { "rapor", "txt", "İŞ", "2026", "olmayan", "rapor 2026 ext:txt", "*rapor*2026*.txt", "regex:^rapor.*[.]txt$" })
            _ = new IndexSearchEngine().Search(small, IndexQueryParser.Parse(query));
        var store = new IndexSnapshotStore(Path.Combine(folder, "warmup.bin")); store.Save(small); _ = store.Load();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Report Measure(int count, int repeats, string folder)
    {
        Collect(); using var process = Process.GetCurrentProcess(); process.Refresh();
        long baselineWorking = process.WorkingSet64, baselineManaged = GC.GetTotalMemory(false);
        var buildTimer = Stopwatch.StartNew(); var snapshot = Build(count, folder); snapshot.PrepareSearch(); var lookup = new IndexNodeMap(snapshot); buildTimer.Stop();
        // Lookup and complete result IDs are production costs. Query caches/pools are included below.
        var metrics = Queries(snapshot, repeats);
        Collect(); process.Refresh();
        long managed = GC.GetTotalMemory(false) - baselineManaged, working = process.WorkingSet64 - baselineWorking;
        string file = Path.Combine(folder, "index.bin"); var save = Stopwatch.StartNew(); new IndexSnapshotStore(file, "benchmark-" + count).Save(snapshot); save.Stop();
        var report = new Report(snapshot.Count, snapshot.NameCharacterCount, snapshot.StorageBytes, buildTimer.Elapsed.TotalMilliseconds,
            managed, working, process.WorkingSet64, metrics, save.Elapsed.TotalMilliseconds, CachePath: file);
        GC.KeepAlive(snapshot); GC.KeepAlive(lookup); return report;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static QueryMetric[] Queries(CompactFileIndex snapshot, int repeats)
    {
        var reports = new List<QueryMetric>(); var engine = new IndexSearchEngine();
        foreach (string text in new[] { "rapor", "txt", "İŞ", "2026", "olmayan", "rapor 2026 ext:txt", "*rapor*2026*.txt", "regex:^rapor.*[.]txt$" })
        {
            var query = IndexQueryParser.Parse(text, new DateTimeOffset(Date), TimeZoneInfo.Utc);
            var firstTimer = Stopwatch.StartNew(); var first = engine.Search(snapshot, query); firstTimer.Stop();
            if (!first.Succeeded) throw new InvalidOperationException(first.Error);
            // Report first-query cost separately; warm the complete loop before steady-state percentiles.
            const int warmupSearches = 30;
            for (int warm = 0; warm < warmupSearches; warm++)
            {
                var found = engine.Search(snapshot, query);
                if (!found.Succeeded || found.Ids.Count != first.Ids.Count) throw new InvalidOperationException("Isınma sorgusu tutarsız.");
            }
            var times = new double[repeats]; int results = first.Ids.Count;
            for (int i = 0; i < repeats; i++)
            {
                var timer = Stopwatch.StartNew(); var found = engine.Search(snapshot, query); timer.Stop();
                if (!found.Succeeded || found.Ids.Count != results) throw new InvalidOperationException("Sorgu sonuçları tutarsız.");
                times[i] = timer.Elapsed.TotalMilliseconds;
            }
            Array.Sort(times);
            reports.Add(new(text, results, firstTimer.Elapsed.TotalMilliseconds, warmupSearches, times[times.Length / 2], times[(int)Math.Ceiling(times.Length * .95) - 1], times[^1]));
            Console.WriteLine($"Query {text}: {results:N0} rows; p95={reports[^1].P95Ms:F3}ms ({repeats} samples)");
        }
        return reports.ToArray();
    }
    private static CompactFileIndex Build(int count, string folder)
    {
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(Path.Combine(folder, "metadata-root"), Date);
        int file = 0, group = 0;
        while (builder.Count < count)
        {
            int parent = builder.Add(root, $"grup-{group++:0000}", 0, Date, IndexEntryFlags.Directory);
            for (int item = 0; item < 500 && builder.Count < count; item++, file++)
            {
                string stem = (file % 5) switch { 0 => "rapor", 1 => "İŞ", 2 => "foto", 3 => "not", _ => "yedek" };
                string ext = (file / 5 % 3) switch { 0 => "txt", 1 => "md", _ => "png" };
                uint number = (uint)((long)file * 2654435761L % 10_000_000); // bijective modulo10M, no sibling duplicates
                builder.Add(parent, $"{stem}-{2024 + file / 7 % 3}-{number:0000000}.{ext}", file % 10000 * 1024L, Date.AddDays(-(file % 30)));
            }
        }
        return builder.Build();
    }
    private static void Collect() { GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); GC.Collect(2, GCCollectionMode.Forced, true, true); }
}
