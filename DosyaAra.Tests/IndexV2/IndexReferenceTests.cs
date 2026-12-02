using DosyaAra.Core.Index;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DosyaAra.Tests.IndexV2;

[Collection("IndexV2")]
public sealed class IndexReferenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private sealed record Row(string Name, string Path, bool Directory, long Size, DateTime Modified);
    private static string Fold(string text) => text.Replace('İ', 'I').Replace('ı', 'I').ToUpperInvariant();
    private static bool Contains(string text, string value) => Fold(text).Contains(Fold(value), StringComparison.Ordinal);
    private static bool Glob(string text, string pattern) => Regex.IsMatch(Fold(text), "^" + Regex.Escape(Fold(pattern)).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    [Fact]
    public async Task Twenty_thousand_real_entries_match_independent_enumeration_for_every_query_and_sort()
    {
        using var fixture = new IndexFixture();
        for (int dir = 0; dir < 40; dir++)
        {
            string folder = Directory.CreateDirectory(Path.Combine(fixture.Root, $"grup {dir:00}")).FullName;
            for (int n = 0; n < 500; n++)
            {
                string name = (n % 5) switch { 0 => $"İŞ rapor {n:000}.txt", 1 => $"ışık-{n:000}.md", 2 => $"not-{n:000}.log", 3 => $"RESIM-{n:000}.bin", _ => $"taslak-{n:000}" };
                string path = Path.Combine(folder, name);
                using (var stream = File.Create(path)) stream.SetLength(n % 4 * 1024);
                File.SetLastWriteTimeUtc(path, Now.UtcDateTime.Date.AddDays(-(n % 10)));
            }
        }
        string excluded = Directory.CreateDirectory(Path.Combine(fixture.Root, "$Recycle.Bin")).FullName;
        File.WriteAllText(Path.Combine(excluded, "hidden.txt"), "test");
        string winsxs = Directory.CreateDirectory(Path.Combine(fixture.Root, "Windows", "WinSxS")).FullName;
        File.WriteAllText(Path.Combine(winsxs, "hidden.txt"), "test");
        Directory.CreateDirectory(Path.Combine(fixture.Root, "Windows", "Keep"));
        File.WriteAllText(Path.Combine(fixture.Root, "Windows", "Keep", "keep.txt"), "keep");
        using (var boundary = File.Create(Path.Combine(fixture.Root, "limit.bin"))) boundary.SetLength(10 * 1048576 + 1);
        // NTFS can expose deferred directory creation times differently via Find and GetAttributes.
        // Freeze directory metadata after fixture creation, as with the file timestamps above.
        foreach (string directory in Directory.EnumerateDirectories(fixture.Root, "*", SearchOption.AllDirectories))
            Directory.SetLastWriteTimeUtc(directory, new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc));
        var scanTimer = System.Diagnostics.Stopwatch.StartNew();
        var build = await new FileIndexBuilder().BuildAsync(new() { Roots = [fixture.Root, Path.Combine(fixture.Root, "grup 00")] }, new ActiveUser());
        scanTimer.Stop();
        Console.WriteLine($"Real disk index: {build.Index.Count} entries; {scanTimer.Elapsed.TotalMilliseconds:F3} ms; {build.WorkerCount} background workers; fixture creation and reference enumeration excluded.");
        var expected = Enumerate(fixture.Root).ToArray();
        Assert.True(expected.Length >= 20000);
        Assert.Equal(0, build.SkippedErrors);
        Assert.Equal(expected.Length + 1, build.Index.Count);
        Assert.True(build.Index.StorageBytes < build.Index.Count * 150L, "Kayıtlar ve ad havuzu beklenenden büyük.");
        Assert.Equal(expected.Sum(r => r.Name.Length) + fixture.Root.Length, build.Index.NameCharacterCount);
        var byPath = Enumerable.Range(1, build.Index.Count - 1).ToDictionary(build.Index.GetPath);
        foreach (var row in expected)
        {
            var actual = build.Index[byPath[row.Path]];
            Assert.True(row.Modified.Ticks == actual.ModifiedUtcTicks,
                $"Metadata {row.Path}: reference {row.Modified:O} ({row.Modified.Ticks}), enum {new DateTime(actual.ModifiedUtcTicks, DateTimeKind.Utc):O} ({actual.ModifiedUtcTicks})");
        }
        var engine = new IndexSearchEngine();
        var cases = new (string Query, Func<Row, bool> Predicate)[]
        {
            ("", _ => true), ("iş", r => Contains(r.Name, "iş")), ("IS", r => Contains(r.Name, "IS")),
            ("ışık", r => Contains(r.Name, "ışık")), ("iŞ rapor", r => Contains(r.Name, "iŞ") && Contains(r.Name, "rapor")),
            ("\"İŞ rapor\"", r => Contains(r.Name, "İŞ rapor")),
            ("*.txt", r => Glob(r.Name, "*.txt")), ("not-00?.log", r => Glob(r.Name, "not-00?.log")),
            ("!taslak !ext:bin", r => !Contains(r.Name, "taslak") && !( !r.Directory && Contains(Path.GetExtension(r.Name), ".bin"))),
            ("ext:txt;md", r => !r.Directory && new[] { ".TXT", ".MD" }.Contains(Fold(Path.GetExtension(r.Name)))),
            ("ext:.TXT", r => !r.Directory && Fold(Path.GetExtension(r.Name)) == ".TXT"),
            ("size:>10mb", r => !r.Directory && r.Size > 10 * 1048576),
            ("size:1kb..5mb", r => !r.Directory && r.Size >= 1024 && r.Size <= 5 * 1048576),
            ("size:>=2kb size:<=3kb", r => !r.Directory && r.Size >= 2048 && r.Size <= 3072),
            ("size:<1kb", r => !r.Directory && r.Size < 1024), ("size:=0", r => !r.Directory && r.Size == 0),
            ("dm:bugun", r => r.Modified.Date == Now.UtcDateTime.Date),
            ("dm:son7gun", r => r.Modified >= Now.UtcDateTime.Date.AddDays(-6) && r.Modified < Now.UtcDateTime.Date.AddDays(1)),
            ("dm:2026-11-23..2026-11-25", r => r.Modified >= new DateTime(2026,11,23) && r.Modified < new DateTime(2026,11,26)),
            ("klasor:", r => r.Directory), ("dosya:", r => !r.Directory),
            ("klasor:grup", r => r.Directory && Contains(r.Name, "grup")),
            ("dosya:ışık !ext:txt", r => !r.Directory && Contains(r.Name, "ışık") && Fold(Path.GetExtension(r.Name)) != ".TXT"),
            ("yol:\"grup 03\" ext:log", r => Contains(r.Path, "grup 03") && !r.Directory && Fold(Path.GetExtension(r.Name)) == ".LOG"),
            ("regex:^ışık-[0-9]+[.]md$", r => Regex.IsMatch(Fold(r.Name), "^IŞIK-[0-9]+[.]MD$", RegexOptions.CultureInvariant)),
            ("!regex:taslak", r => !Regex.IsMatch(Fold(r.Name), "TASLAK", RegexOptions.CultureInvariant)),
            ("*.txt !yol:\"grup 03\"", r => Glob(r.Name, "*.txt") && !Contains(r.Path, "grup 03"))
        };
        foreach (var (text, predicate) in cases)
        {
            var query = IndexQueryParser.Parse(text, Now, TimeZoneInfo.Utc);
            var result = engine.Search(build.Index, query);
            Assert.True(result.Succeeded, result.Error);
            Assert.Equal(expected.Where(predicate).Select(r => r.Path).OrderBy(p => p, StringComparer.Ordinal),
                result.Ids.Select(build.Index.GetPath).OrderBy(p => p, StringComparer.Ordinal));
        }
        foreach (var sort in new[] { IndexSort.Name, IndexSort.Path, IndexSort.Size, IndexSort.Modified })
            foreach (bool desc in new[] { false, true })
            {
                int ReferenceCompare(Row a, Row b)
                {
                    int cmp = sort switch
                    {
                        IndexSort.Name => string.CompareOrdinal(Fold(a.Name), Fold(b.Name)),
                        IndexSort.Path => string.CompareOrdinal(Fold(a.Path), Fold(b.Path)),
                        IndexSort.Size => a.Size.CompareTo(b.Size),
                        _ => a.Modified.Ticks.CompareTo(b.Modified.Ticks)
                    };
                    return cmp == 0 ? string.CompareOrdinal(Fold(a.Path), Fold(b.Path)) : desc ? -cmp : cmp;
                }
                var result = engine.Search(build.Index, IndexQueryParser.Parse(""), sort, desc);
                var ordered = expected.Order(Comparer<Row>.Create(ReferenceCompare)).ToArray();
                for (int i = 0; i < ordered.Length; i++)
                {
                    var actual = build.Index[result.Ids[i]];
                    Assert.True(ordered[i].Path == build.Index.GetPath(result.Ids[i]),
                        $"{sort} descending={desc}, row {i}: expected {ordered[i]} / actual {build.Index.GetPath(result.Ids[i])}, size {actual.Size}, ticks {actual.ModifiedUtcTicks}");
                }
            }
    }

    // Deliberately independent: no Core filesystem, parser or matching helper is used.
    private static IEnumerable<Row> Enumerate(string root)
    {
        foreach (string path in Directory.EnumerateFileSystemEntries(root))
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
            bool dir = (attributes & FileAttributes.Directory) != 0;
            string name = Path.GetFileName(path);
            if (dir && (name == "$Recycle.Bin" || name == "System Volume Information" ||
                (name == "WinSxS" && Path.GetFileName(root) == "Windows"))) continue;
            yield return new(name, path, dir, dir ? 0 : new FileInfo(path).Length, File.GetLastWriteTimeUtc(path));
            if (dir) foreach (var child in Enumerate(path)) yield return child;
        }
    }
}

internal sealed class ActiveUser : IUserStateProvider { public bool ShouldPauseBackgroundWork => false; }
internal sealed class IndexFixture : IDisposable
{
    public string Root { get; }
    public IndexFixture()
    {
        string project = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        if (!File.Exists(Path.Combine(project, "docs", "SPEC-V2.md"))) throw new InvalidOperationException("Proje kökü doğrulanamadı.");
        Root = Directory.CreateDirectory(Path.Combine(project, "work", "index-" + Guid.NewGuid().ToString("N"))).FullName;
    }
    public void Dispose() => Directory.Delete(Root, true);
}
