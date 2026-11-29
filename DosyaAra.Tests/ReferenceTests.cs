using System.Text;
using System.Text.RegularExpressions;
using DosyaAra.Core.FileSystem;
using DosyaAra.Core.Search;

namespace DosyaAra.Tests;
public sealed class ReferenceTests
{
    [Fact]
    public async Task Five_thousand_real_files_match_independent_ReadLines_Regex_reference_exactly()
    {
        using var tree = new TempTree();
        Encoding[] encodings = [new UTF8Encoding(false), new UTF8Encoding(true), new UnicodeEncoding(false, true), new UnicodeEncoding(true, true)];
        for (int i = 0; i < 5000; i++) tree.File($"d{i % 25}/file{i}.txt", $"first {i}\r\n" + (i % 7 == 0 ? "absent" : "needle NEEDLE cat concatenate İ ı") + "\nlast", encodings[i % 4]);
        Assert.Equal(5000, Directory.EnumerateFiles(tree.Root, "*", SearchOption.AllDirectories).Count());
        foreach (var query in new[] { ("needle", false, false, false), ("NEEDLE", false, true, false), ("cat", false, false, true), ("n[a-z]+|İ|ı", true, false, false) })
        {
            var options = new SearchOptions { Roots = [tree.Root], ContentPattern = query.Item1, UseRegex = query.Item2, CaseSensitive = query.Item3, WholeWord = query.Item4 };
            // Independent implementation: no production detector, matcher, filter or traversal calls.
            var pattern = query.Item2 ? query.Item1 : Regex.Escape(query.Item1);
            if (query.Item4) pattern = @"(?<![\p{L}\p{M}\p{Nd}\p{Pc}])(?:" + pattern + @")(?![\p{L}\p{M}\p{Nd}\p{Pc}])";
            var referenceRegex = new Regex(pattern, RegexOptions.CultureInvariant | (query.Item3 ? RegexOptions.None : RegexOptions.IgnoreCase), TimeSpan.FromMilliseconds(100));
            var expected = new List<string>();
            foreach (var file in Directory.EnumerateFiles(tree.Root, "*.txt", SearchOption.AllDirectories))
            {
                long number = 0;
                foreach (var line in System.IO.File.ReadLines(file))
                {
                    ++number;
                    foreach (Match match in referenceRegex.Matches(line)) expected.Add($"{file}|{number}|{line}|{match.Index}|{match.Length}");
                }
            }
            var actual = await new SearchEngine(new WindowsSearchFileSystem()).SearchAsync(options);
            var found = actual.Files.SelectMany(f => f.Lines.SelectMany(l => l.Spans.Select(s => $"{f.FullPath}|{l.LineNumber}|{l.Text}|{s.Start}|{s.Length}")));
            Assert.Empty(actual.Issues); Assert.Equal(5000, actual.Progress.FilesExamined);
            Assert.Equal(expected.Order(StringComparer.Ordinal), found.Order(StringComparer.Ordinal));
            Assert.All(actual.Files.SelectMany(f => f.Lines), line => { Assert.StartsWith("first ", line.Before); Assert.Equal("last", line.After); Assert.Equal(2, line.LineNumber); });
        }
    }
}
