using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using DosyaAra.App.Services;
using DosyaAra.Core.FileSystem;
using DosyaAra.Core.Search;
namespace DosyaAra.App.ViewModels;
public sealed class MainViewModel(ISearchFileSystem fileSystem, IFileActions actions, IUiDispatcher dispatcher) : ObservableObject
{
    private readonly SearchEngine engine = new(fileSystem);
    private CancellationTokenSource? cancellation;
    private int generation;
    private readonly Stopwatch clock = new();
    public ObservableCollection<string> Roots { get; } = [];
    public ObservableCollection<FileNode> Results { get; } = [];
    private IReadOnlyList<string>? explicitFiles;
    public IReadOnlyList<string>? ExplicitFiles => explicitFiles;
    public string FileScopeSummary => explicitFiles is null ? "Klasörlerde içerik araması" : $"Ad sonuçlarından {explicitFiles.Count:N0} dosyada ara";
    public bool HasFileScope => explicitFiles is not null;
    public Task ActiveSearch { get; private set; } = Task.CompletedTask;
    public void SetExplicitFiles(IReadOnlyList<string>? paths)
    {
        if (IsSearching) throw new InvalidOperationException("Önce devam eden içerik aramasını durdurun.");
        if (paths is not null && (paths.Count > 50_000 || paths.Any(p => string.IsNullOrWhiteSpace(p) || !Path.IsPathFullyQualified(p))))
            throw new ArgumentException("En çok 50.000 mutlak dosya yolu seçilebilir.");
        explicitFiles = paths?.Distinct(StringComparer.Ordinal).ToArray(); NotifyAll();
    }
    public string NamePattern { get; set; } = "*";
    public string ContentPattern { get; set; } = "";
    public string Extensions { get; set; } = "";
    public string Exclusions { get; set; } = "node_modules; .git; bin; obj";
    public string MinimumBytes { get; set; } = "";
    public string MaximumBytes { get; set; } = "";
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public bool IncludeSubdirectories { get; set; } = true;
    public bool CaseSensitive { get; set; }
    public bool WholeWord { get; set; }
    public bool UseRegex { get; set; }
    public bool IsSearching { get; private set; }
    public bool CanStart => !IsSearching;
    public SearchProgress Progress { get; private set; } = new(0, 0, 0, 0, false);
    public IReadOnlyList<SearchIssue> Issues { get; private set; } = [];
    public IResultNode? Selected { get; private set; }
    public LineMatch? PreviewLine => Selected?.Line ?? Selected?.File.Lines.FirstOrDefault();
    public string PreviewPath => Selected?.File.FullPath ?? "Bir dosya veya satır seçin.";
    public string Status { get; private set; } = "Klasör ekleyip aramayı başlatın.";
    public bool CanAct => Selected is not null;
    public string ResultSummary => $"{Results.Count:N0} eşleşen dosya";
    public string PreviewTitle => Selected is null ? "Sonuç listesinden bir öğe seçin." : PreviewLine is { } line ? $"Satır {line.LineNumber:N0} • {Selected.File.EncodingName}" : "Dosya adı eşleşmesi";
    public string PreviewBefore => Controls.HighlightSnippet.Create(PreviewLine?.Before, null, 2000).Text;
    public string PreviewAfter => Controls.HighlightSnippet.Create(PreviewLine?.After, null, 2000).Text;
    public double? FirstReceivedMilliseconds { get; private set; }
    public double? FirstDisplayedMilliseconds { get; private set; }
    public string FirstDisplayedText => FirstDisplayedMilliseconds is { } milliseconds ? $"İlk sonuç çizimi: {milliseconds:F0} ms" : "";
    public event EventHandler? FileAdded;
    public event EventHandler<SearchOptions>? SearchCompleted;
    public void AddRoot(string path)
    {
        if (IsSearching) return;
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Bir klasör yolu yazın.");
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Roots.Contains(path, StringComparer.Ordinal)) Roots.Add(path);
    }
    private static string[] Split(string text) => text.Split([';', ',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private static long? Size(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number)) throw new ArgumentException("Dosya boyutu negatif olmayan tam bayt sayısı olmalı.");
        return number;
    }
    public SearchOptions BuildOptions() => new()
    {
        Roots = Roots.ToArray(), NamePattern = string.IsNullOrEmpty(NamePattern) ? "*" : NamePattern,
        ExplicitFiles = explicitFiles,
        ContentPattern = ContentPattern, Extensions = Split(Extensions), ExcludedDirectories = Split(Exclusions),
        IncludeSubdirectories = IncludeSubdirectories, CaseSensitive = CaseSensitive, WholeWord = WholeWord, UseRegex = UseRegex,
        MinimumBytes = Size(MinimumBytes), MaximumBytes = Size(MaximumBytes),
        ModifiedFromUtc = FromDate is { } from ? new DateTimeOffset(DateTime.SpecifyKind(from.Date, DateTimeKind.Local)).ToUniversalTime() : null,
        ModifiedToUtc = ToDate is { } to ? new DateTimeOffset(DateTime.SpecifyKind(to.Date.AddDays(1).AddTicks(-1), DateTimeKind.Local)).ToUniversalTime() : null
    };
    public void Restore(SearchOptions options)
    {
        if (IsSearching) return;
        Roots.Clear(); foreach (var root in options.Roots) Roots.Add(root);
        explicitFiles = options.ExplicitFiles?.ToArray();
        NamePattern = options.NamePattern; ContentPattern = options.ContentPattern ?? "";
        Extensions = string.Join("; ", options.Extensions); Exclusions = string.Join("; ", options.ExcludedDirectories);
        MinimumBytes = options.MinimumBytes?.ToString(CultureInfo.InvariantCulture) ?? ""; MaximumBytes = options.MaximumBytes?.ToString(CultureInfo.InvariantCulture) ?? "";
        FromDate = options.ModifiedFromUtc?.LocalDateTime.Date; ToDate = options.ModifiedToUtc?.LocalDateTime.Date;
        IncludeSubdirectories = options.IncludeSubdirectories; CaseSensitive = options.CaseSensitive; WholeWord = options.WholeWord; UseRegex = options.UseRegex;
        NotifyAll();
    }
    public Task SearchAsync()
    {
        if (IsSearching) return Task.CompletedTask;
        return ActiveSearch = RunSearchAsync();
    }
    private async Task RunSearchAsync()
    {
        if (IsSearching) return;
        var run = ++generation;
        var pending = new ConcurrentQueue<FileSearchResult>(); int drainPosted = 0, progressPosted = 0;
        SearchProgress? latest = null;
        void Drain()
        {
            if (run != generation) return;
            int count = 0;
            while (count < 128 && pending.TryDequeue(out var file))
            {
                Results.Add(new(file)); count++;
                if (FirstReceivedMilliseconds is null) FirstReceivedMilliseconds = clock.Elapsed.TotalMilliseconds;
                FileAdded?.Invoke(this, EventArgs.Empty);
            }
            Interlocked.Exchange(ref drainPosted, 0);
            if (!pending.IsEmpty && Interlocked.CompareExchange(ref drainPosted, 1, 0) == 0) dispatcher.Post(() => Drain());
            if (count > 0) { Notify(nameof(ResultSummary)); Notify(nameof(FirstReceivedMilliseconds)); }
        }
        async Task Flush()
        {
            while (!pending.IsEmpty)
            {
                Drain();
                if (!pending.IsEmpty) await Task.Delay(1); // allow input/layout between final batches too
            }
        }
        using var owner = new CancellationTokenSource();
        try
        {
            var options = BuildOptions();
            cancellation = owner; clock.Restart();
            var task = engine.SearchAsync(options, new Receiver<FileSearchResult>(file =>
            {
                pending.Enqueue(file);
                if (Interlocked.CompareExchange(ref drainPosted, 1, 0) == 0) dispatcher.Post(() => Drain());
            }), new Receiver<SearchProgress>(value =>
            {
                Volatile.Write(ref latest, value);
                if (Interlocked.CompareExchange(ref progressPosted, 1, 0) != 0) return;
                dispatcher.Post(() =>
                {
                    Interlocked.Exchange(ref progressPosted, 0);
                    if (run != generation || Volatile.Read(ref latest) is not { } current) return;
                    Progress = current; Status = $"Aranıyor • {current.FilesExamined:N0} dosya • {current.FilesMatched:N0} eşleşen • {current.BinaryFilesSkipped:N0} ikili • {current.Errors:N0} atlanan";
                    Notify(nameof(Status)); Notify(nameof(Progress));
                });
            }), owner.Token);
            Results.Clear(); Selected = null; Issues = []; FirstReceivedMilliseconds = FirstDisplayedMilliseconds = null;
            IsSearching = true; Progress = new(0, 0, 0, 0, false); Status = "Aranıyor…"; NotifyAll();
            var result = await task;
            await Flush(); ++generation;
            Progress = result.Progress; Issues = result.Issues;
            Status = (result.IsCancelled ? "İptal edildi; kısmi sonuç korundu." : "Arama tamamlandı.")
                + $" {result.Progress.FilesExamined:N0} dosya • {Results.Count:N0} eşleşen • {result.Progress.BinaryFilesSkipped:N0} ikili • {Issues.Count:N0} atlanan";
            SearchCompleted?.Invoke(this, options);
        }
        catch (Exception ex)
        {
            await Flush(); ++generation;
            Status = "Arama başlatılamadı/tamamlanamadı: " + ex.Message;
        }
        finally { cancellation = null; IsSearching = false; NotifyAll(); }
    }
    public void RecordDisplayedFrame()
    {
        if (Results.Count > 0 && FirstDisplayedMilliseconds is null) { FirstDisplayedMilliseconds = clock.Elapsed.TotalMilliseconds; Notify(nameof(FirstDisplayedMilliseconds)); Notify(nameof(FirstDisplayedText)); }
    }
    public void Cancel() => cancellation?.Cancel();
    public void Select(IResultNode? node) { Selected = node; NotifyAll(); }
    public void ShowSelected() { if (Selected is { } node) actions.ShowInExplorer(node.File.FullPath); }
    public void CopySelected() { if (Selected is { } node) actions.CopyPath(node.File.FullPath); }
    public void OpenSelected() { if (Selected is { } node) actions.OpenDefault(node.File.FullPath); }
    private sealed class Receiver<T>(Action<T> receive) : IProgress<T> { public void Report(T value) => receive(value); }
}
