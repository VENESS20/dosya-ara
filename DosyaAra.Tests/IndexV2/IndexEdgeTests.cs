using DosyaAra.Core.Index;

namespace DosyaAra.Tests.IndexV2;

[CollectionDefinition("IndexV2", DisableParallelization = true)]
public sealed class IndexTestCollection;

[Collection("IndexV2")]
public sealed class IndexEdgeTests
{
    [Theory]
    [InlineData("!")]
    [InlineData("\"\"")]
    [InlineData("ext:txt;")]
    [InlineData("size:9kb..1kb")]
    [InlineData("size:999999999999999999999gb")]
    [InlineData("size:-1")]
    [InlineData("dm:2026-12-01..2026-11-01")]
    [InlineData("dm:9999-12-31")]
    [InlineData("yol:")]
    [InlineData("unknown:value")]
    public void Malformed_queries_return_errors(string text)
    {
        Assert.False(IndexQueryParser.TryParse(text, out var query, out var error));
        Assert.Null(query); Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Regex_timeout_aborts_whole_query_without_partial_results()
    {
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\fixture");
        builder.Add(root, "a", 0, DateTime.UtcNow);
        builder.Add(root, new string('a', 30000) + "!", 0, DateTime.UtcNow);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = new IndexSearchEngine().Search(builder.Build(), IndexQueryParser.Parse("regex:(a+)+$", regexTimeout: TimeSpan.FromMilliseconds(1)));
        Assert.False(result.Succeeded); Assert.Empty(result.Ids); Assert.Contains("zaman aşımı", result.Error);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void Regex_preserves_unicode_ranges_and_escaped_literals_with_turkish_casing()
    {
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\fixture");
        foreach (string name in new[] { "x", "İ", "i", "ı", "I", "Ş" }) builder.Add(root, name, 0, DateTime.UtcNow);
        var index = builder.Build(); var engine = new IndexSearchEngine();
        Assert.DoesNotContain(1, engine.Search(index, IndexQueryParser.Parse("regex:^[İ-Ş]$")).Ids);
        var literal = engine.Search(index, IndexQueryParser.Parse("regex:^İ$")).Ids;
        var escaped = engine.Search(index, IndexQueryParser.Parse(@"regex:^\u0130$")).Ids;
        Assert.Equal(literal.Order(), escaped.Order());
        Assert.Equal(new[] { 2, 3 }, literal.Order());
        Assert.Equal(new[] { 4 }, engine.Search(index, IndexQueryParser.Parse("regex:(?-i:^ı$)")).Ids);
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        IndexQueryParser.Parse("regex:i");
        Assert.Same(culture, System.Globalization.CultureInfo.CurrentCulture);
        Assert.False(IndexQueryParser.TryParse("regex:[", out _, out _));
        Assert.Same(culture, System.Globalization.CultureInfo.CurrentCulture);
    }

    [Fact]
    public async Task Snapshot_supports_concurrent_queries_cancellation_and_all_four_turkish_Is()
    {
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\fixture");
        foreach (string name in new[] { "İ.txt", "ı.txt", "i.txt", "I.txt", "xİ.txt", "mavİ.TXT" }) builder.Add(root, name, 0, DateTime.UtcNow);
        var index = builder.Build(); var engine = new IndexSearchEngine();
        foreach (string text in new[] { "i", "İ", "ı", "I", "ext:txt" })
            Assert.Equal(6, engine.Search(index, IndexQueryParser.Parse(text)).Ids.Count);
        foreach (string text in new[] { "regex:i", "regex:İ" }) Assert.Equal(4, engine.Search(index, IndexQueryParser.Parse(text)).Ids.Count);
        foreach (string text in new[] { "regex:ı", "regex:I" }) Assert.Equal(2, engine.Search(index, IndexQueryParser.Parse(text)).Ids.Count);
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => engine.Search(index, IndexQueryParser.Parse("i")))));
        Assert.All(results, result => Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, result.Ids.Order()));
        // Four prefixes first, then shorter substring name, then longer substring name.
        Assert.Equal(new[] { 1, 2, 3, 4 }.Order(), results[0].Ids.Take(4).Order());
        Assert.Equal(5, results[0].Ids[4]); Assert.Equal(6, results[0].Ids[5]);
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => engine.Search(index, IndexQueryParser.Parse(""), cancellationToken: canceled.Token));
    }

    [Fact]
    public void Parent_validation_root_separator_and_half_million_storage_budget()
    {
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\");
        int file = builder.Add(root, "a", 1, DateTime.UtcNow);
        Assert.Throws<ArgumentException>(() => builder.Add(file, "child", 0, DateTime.UtcNow));
        Assert.Throws<ArgumentException>(() => builder.Add(root, "../escape", 0, DateTime.UtcNow));
        for (int i = 0; i < 500000; i++) builder.Add(root, $"dosya-{i:000000}.txt", i, DateTime.UnixEpoch);
        var index = builder.Build();
        Assert.Equal(@"C:\a", index.GetPath(file));
        Assert.True(index.StorageBytes <= 90_000_000, $"Compact storage: {index.StorageBytes:N0} bytes");
        Assert.False(System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<IndexRecord>());
    }

    [Fact]
    public void Local_dates_use_injected_timezone_and_inclusive_end_day()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+3", TimeSpan.FromHours(3), "UTC+3", "UTC+3");
        var builder = new IndexSnapshotBuilder(); int root = builder.AddRoot(@"C:\fixture");
        var start = new DateTime(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
        builder.Add(root, "before", 0, start.AddTicks(-1)); builder.Add(root, "start", 0, start);
        builder.Add(root, "end", 0, start.AddDays(1).AddTicks(-1)); builder.Add(root, "after", 0, start.AddDays(1));
        var index = builder.Build();
        foreach (string text in new[] { "dm:bugun", "dm:2026-12-01..2026-12-01" })
        {
            var query = IndexQueryParser.Parse(text, new DateTimeOffset(start), zone);
            Assert.Equal(new[] { "end", "start" }, new IndexSearchEngine().Search(index, query, IndexSort.Name).Ids.Select(i => index.GetName(i).ToString()));
        }
    }

    [Theory]
    [InlineData("SİZE:>1kb")]
    [InlineData("Sıze:0..10")]
    [InlineData("SIZE:=0")]
    public void Query_field_names_accept_turkish_i_casing(string text)
    {
        Assert.True(IndexQueryParser.TryParse(text, out var query, out var error));
        Assert.NotNull(query); Assert.Null(error);
    }
}
