using System.Diagnostics;
using DosyaAra.Core.Index;

namespace DosyaAra.Benchmarks;

internal static class ScanDiagnostics
{
    internal static int Run(string file)
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string full = Path.GetFullPath(file);
        if (!full.StartsWith(Path.Combine(root, "work") + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Tanı dosyası proje work dizininde olmalı.");
        var snapshot = new IndexSnapshotStore(full, "benchmark-500000").Load().Snapshot ?? throw new InvalidDataException("Cache yüklenemedi.");
        var order = snapshot.GetPathOrder(null, default); var engine = new IndexSearchEngine();
        foreach (string text in new[] { "rapor", "İŞ", "olmayan" })
        {
            var query = IndexQueryParser.Parse(text); var pattern = query.Terms[0].Prepared!;
            int expected = engine.Search(snapshot, query).Ids.Count;
            foreach (string variant in new[] { "sequential", "length-order", "engine" })
            {
                int Search()
                {
                    if (variant == "engine") return engine.Search(snapshot, query).Ids.Count;
                    int count = 0;
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        int id = variant == "sequential" ? i : order.LengthOrder[i];
                        ref readonly var entry = ref snapshot.RecordUnchecked(id);
                        if ((entry.Flags & (IndexEntryFlags.Root | IndexEntryFlags.Deleted)) != 0) continue;
                        if (pattern.Matches(snapshot.GetName(in entry), (entry.Flags & IndexEntryFlags.AsciiName) != 0)) count++;
                    }
                    return count;
                }
                for (int i = 0; i < 10; i++) if (Search() != expected) throw new InvalidDataException("Tanı sonuç kümesi farklı.");
                using var process = Process.GetCurrentProcess(); var cpu = process.TotalProcessorTime; var wall = Stopwatch.StartNew();
                var times = new double[30];
                for (int i = 0; i < times.Length; i++)
                {
                    var timer = Stopwatch.StartNew(); int found = Search(); timer.Stop();
                    if (found != expected) throw new InvalidDataException("Tanı sonuç kümesi farklı.");
                    times[i] = timer.Elapsed.TotalMilliseconds;
                }
                wall.Stop(); cpu = process.TotalProcessorTime - cpu; Array.Sort(times);
                Console.WriteLine($"{text} {variant}: count={expected}; p50={times[15]:F3} p95={times[28]:F3}; cpu={cpu.TotalMilliseconds:F1} wall={wall.Elapsed.TotalMilliseconds:F1}");
            }
        }
        return 0;
    }
}
