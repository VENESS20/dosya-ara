using System.Collections;
using System.Diagnostics;
using DosyaAra.App.Services;
using DosyaAra.Core.Index;
using DosyaAra.Core.Search;

namespace DosyaAra.App.ViewModels;

public sealed class NameSearchRow
{
    private readonly CompactFileIndex snapshot;
    internal object CollectionOwner { get; }
    internal int ResultPosition { get; }
    public int Id { get; }
    public string Name { get; }
    public string Path => snapshot.GetPath(Id);
    public bool IsDirectory => (snapshot[Id].Flags & IndexEntryFlags.Directory) != 0;
    public string Size => IsDirectory ? "" : $"{snapshot[Id].Size:N0} B";
    public string Modified => new DateTime(snapshot[Id].ModifiedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("g");
    public IReadOnlyList<MatchSpan> Spans { get; }
    internal NameSearchRow(CompactFileIndex snapshot, int id, IndexQuery query, object collectionOwner, int position)
    { this.snapshot = snapshot; CollectionOwner = collectionOwner; ResultPosition = position; Id = id; Name = snapshot.GetName(id).ToString(); Spans = IndexQueryHighlighter.GetSpans(Name, query); }
}

/// <summary>The first 1000 rows are prepared on a worker. Only 512 further rows are cached.</summary>
public sealed class NameResultCollection : IList, IReadOnlyList<NameSearchRow>
{
    private readonly CompactFileIndex snapshot;
    private readonly IndexQuery query;
    private readonly IReadOnlyList<int> ids;
    private readonly NameSearchRow[] initial;
    private readonly Dictionary<int, NameSearchRow> cache = new();
    private readonly Queue<int> order = new();
    private readonly object rowOwner = new();
    public int Count => ids.Count;
    public int CachedRowCount { get { lock (cache) return initial.Length + cache.Count; } }
    internal NameResultCollection(CompactFileIndex snapshot, IReadOnlyList<int> ids, IndexQuery query, CancellationToken token)
    {
        this.snapshot = snapshot; this.ids = ids; this.query = query;
        initial = new NameSearchRow[Math.Min(1000, ids.Count)];
        for (int i = 0; i < initial.Length; i++) { token.ThrowIfCancellationRequested(); initial[i] = new(snapshot, ids[i], query, rowOwner, i); }
    }
    public NameSearchRow this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (index < initial.Length) return initial[index];
            lock (cache)
            {
                if (cache.TryGetValue(index, out var row)) return row;
                row = new(snapshot, ids[index], query, rowOwner, index);
                if (cache.Count >= 512) cache.Remove(order.Dequeue());
                cache.Add(index, row); order.Enqueue(index); return row;
            }
        }
    }
    internal IEnumerable<string> FilePaths()
    {
        foreach (int id in ids)
            if ((snapshot[id].Flags & IndexEntryFlags.Directory) == 0) yield return snapshot.GetPath(id);
    }
    public IEnumerator<NameSearchRow> GetEnumerator() { for (int i = 0; i < Count; i++) yield return this[i]; }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    object? IList.this[int index] { get => this[index]; set => throw new NotSupportedException(); }
    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => cache;
    public int IndexOf(object? value)
    {
        if (value is not NameSearchRow row || !ReferenceEquals(row.CollectionOwner, rowOwner)) return -1;
        int position = row.ResultPosition;
        return (uint)position < (uint)Count && ids[position] == row.Id ? position : -1;
    }
    public bool Contains(object? value) => IndexOf(value) >= 0;
    public void CopyTo(Array array, int index) { for (int i = 0; i < Count; i++) array.SetValue(this[i], index + i); }
    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
}

public sealed class NameSearchViewModel : ObservableObject, IDisposable
{
    private readonly Func<CompactFileIndex> snapshots;
    private readonly IFileActions actions;
    private readonly IUiDispatcher dispatcher;
    private readonly LiveFileIndex? live;
    private CancellationTokenSource? pending;
    private long generation;
    private volatile bool disposed, visible = true;
    private int indexNotificationPending;
    private CompactFileIndex? observedSnapshot;
    private double searchMilliseconds;
    private string? statusNotice;
    private string query = "";
    private IndexSort sort = IndexSort.Relevance;
    private bool descending;
    public NameSearchViewModel(Func<CompactFileIndex> snapshots, IFileActions actions, IUiDispatcher dispatcher)
    { this.snapshots = snapshots; this.actions = actions; this.dispatcher = dispatcher; }
    public NameSearchViewModel(LiveFileIndex index, IFileActions actions, IUiDispatcher dispatcher) : this(() => index.Snapshot, actions, dispatcher)
    { live = index; live.Changed += IndexChanged; }
    public string Query { get => query; set { if (query == value) return; query = value ?? ""; Notify(); Schedule(); } }
    public IndexSort Sort { get => sort; set { if (sort == value) return; sort = value; Notify(); Schedule(); } }
    public bool Descending { get => descending; set { if (descending == value) return; descending = value; Notify(); Schedule(); } }
    public bool IsVisible
    {
        get => visible;
        set
        {
            if (visible == value) return; visible = value; Notify();
            if (value) Schedule();
            else { CancelPending(); Results = null; observedSnapshot = null; Notify(nameof(Results)); }
        }
    }
    public NameResultCollection? Results { get; private set; }
    public string Status { get; private set; } = "Ad veya sorgu yazın.";
    public string? Error { get; private set; }
    public bool IsIndexing { get; private set; }
    public event EventHandler<IReadOnlyList<string>>? FileScopeRequested;
    public event EventHandler<IReadOnlyList<string>>? DragRequested;
    public event EventHandler<IReadOnlyList<string>>? ClipboardRequested;
    private void IndexChanged(object? sender, EventArgs args) => NotifyIndexChanged();
    public void NotifyIndexChanged()
    {
        if (disposed || !visible || Interlocked.CompareExchange(ref indexNotificationPending, 1, 0) != 0) return;
        dispatcher.Post(() =>
        {
            Interlocked.Exchange(ref indexNotificationPending, 0);
            if (disposed || !visible) return;
            var current = snapshots();
            if (!ReferenceEquals(current, observedSnapshot)) { observedSnapshot = current; Schedule(); }
            else RefreshStatus();
        });
    }
    private void CancelPending()
    { Interlocked.Increment(ref generation); var old = Interlocked.Exchange(ref pending, null); try { old?.Cancel(); } catch (ObjectDisposedException) { } }
    private void Schedule() { if (disposed) return; CancelPending(); if (visible) _ = RunAsync(100); }
    public Task SearchNowAsync() { CancelPending(); return disposed || !visible ? Task.CompletedTask : RunAsync(0); }
    private async Task RunAsync(int delay)
    {
        var owner = new CancellationTokenSource();
        var replaced = Interlocked.Exchange(ref pending, owner);
        try { replaced?.Cancel(); } catch (ObjectDisposedException) { }
        var token = owner.Token; long run = Volatile.Read(ref generation);
        string text = query; var ordering = sort; bool reverse = descending;
        try
        {
            if (delay > 0) await Task.Delay(delay, token).ConfigureAwait(false);
            var snapshot = snapshots();
            var output = await Task.Run(() =>
            {
                var watch = Stopwatch.StartNew();
                var parsed = IndexQueryParser.Parse(text);
                var found = new IndexSearchEngine().Search(snapshot, parsed, ordering, reverse, token);
                var rows = found.Succeeded ? new NameResultCollection(snapshot, found.Ids, parsed, token) : null;
                return (Rows: rows, found.Error, Elapsed: watch.Elapsed.TotalMilliseconds);
            }, token).ConfigureAwait(false);
            await PublishAsync(() =>
            {
                if (!Current()) return;
                if (!ReferenceEquals(snapshot, snapshots())) { Schedule(); return; }
                observedSnapshot = snapshot; Results = output.Rows; Error = output.Error; statusNotice = null;
                searchMilliseconds = output.Elapsed; RefreshStatus();
                NotifyAll();
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            await PublishAsync(() => { if (Current()) { Results = null; Error = ex.Message; Status = ex.Message; NotifyAll(); } }).ConfigureAwait(false);
        }
        finally { Interlocked.CompareExchange(ref pending, null, owner); owner.Dispose(); }
        bool Current() => !disposed && visible && !token.IsCancellationRequested && run == Volatile.Read(ref generation);
    }
    private void RefreshStatus()
    {
        if (observedSnapshot is null) return;
        var state = live?.Status;
        string indexStatus = state?.IsPaused == true ? "duraklatıldı" : state?.IsScanning == true ? $"taranıyor yaklaşık %{state.ProgressPercent}" : "güncel";
        Status = Error ?? statusNotice ?? $"{observedSnapshot.SearchableCount:N0} öğe • {indexStatus} • {Results?.Count ?? 0:N0} sonuç • {searchMilliseconds:F0} ms";
        Notify(nameof(Status));
        bool indexing = state is { IsScanning: true, IsPaused: false };
        if (indexing != IsIndexing) { IsIndexing = indexing; Notify(nameof(IsIndexing)); }
    }
    private Task PublishAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher.Post(() => { try { action(); completion.TrySetResult(); } catch (Exception ex) { completion.TrySetException(ex); } });
        return completion.Task;
    }
    public async Task RequestFileScopeAsync(IEnumerable<NameSearchRow>? selection = null)
    {
        if (disposed || !visible) return;
        long request = Volatile.Read(ref generation);
        var result = Results;
        var selected = selection?.ToArray();
        if (selected is not null && selected.Any(row => result is null || !result.Contains(row))) return;
        var paths = await Task.Run(() => (selected is null ? result?.FilePaths() ?? [] : selected.Where(r => !r.IsDirectory).Select(r => r.Path)).Take(50_001).ToArray());
        if (disposed || !visible || request != Volatile.Read(ref generation) || !ReferenceEquals(result, Results)) return;
        if (paths.Length > 50_000) { statusNotice = Status = "İçerik araması için en çok 50.000 dosya seçin veya sorguyu daraltın."; Notify(nameof(Status)); return; }
        if (paths.Length > 0) FileScopeRequested?.Invoke(this, paths);
    }
    public void Open(NameSearchRow row) => Act(() => actions.OpenDefault(row.Path));
    public void ShowInExplorer(NameSearchRow row) => Act(() => actions.ShowInExplorer(row.Path));
    public void CopyPaths(IEnumerable<NameSearchRow> rows)
    {
        var paths = rows.Select(r => r.Path).ToArray();
        if (paths.Length == 1) Act(() => actions.CopyPath(paths[0]));
        else if (paths.Length > 1) ClipboardRequested?.Invoke(this, paths);
    }
    public void RequestDrag(IEnumerable<NameSearchRow> rows)
    { var paths = rows.Select(r => r.Path).ToArray(); if (paths.Length > 0) DragRequested?.Invoke(this, paths); }
    private void Act(Action action) { try { action(); } catch (Exception ex) { statusNotice = Status = ex.Message; Notify(nameof(Status)); } }
    public void Dispose() { if (disposed) return; disposed = true; if (live is not null) live.Changed -= IndexChanged; CancelPending(); Results = null; observedSnapshot = null; }
}




