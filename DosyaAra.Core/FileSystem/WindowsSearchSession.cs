namespace DosyaAra.Core.FileSystem;

public sealed partial class WindowsSearchFileSystem
{
    // Per-search bounded LRU. Cached parents stay pinned; active borrowers cannot be evicted.
    private sealed class SearchSession(WindowsSearchFileSystem owner) : ISearchFileSystemSession
    {
        private const int Capacity = 128;
        private readonly object gate = new();
        private readonly Dictionary<string, Entry> directories = new(StringComparer.Ordinal);
        private long age;
        private bool disposed;
        private sealed class Entry(Lease lease, long age)
        {
            public Lease Lease { get; } = lease;
            public long Age = age;
            public int Borrowers;
            public bool Retired;
        }
        public SearchEntry GetEntry(string path, CancellationToken token) { Check(); return owner.GetEntry(path, token); }
        public IEnumerable<SearchEntry> EnumerateDirectory(string path, CancellationToken token)
        {
            Check();
            foreach (var entry in owner.EnumerateDirectory(path, token)) { Check(); yield return entry; }
        }
        public Stream OpenRead(string path, CancellationToken token)
        {
            path = Prepare(path, token);
            var parentPath = Path.GetDirectoryName(path);
            using var parent = parentPath is null ? null : Borrow(parentPath, token);
            var handle = Open(path, 0x80000000, directory: false);
            try { token.ThrowIfCancellationRequested(); return new FileStream(handle, FileAccess.Read, 16384, isAsync: false); }
            catch { handle.Dispose(); throw; }
        }
        private void Check() { lock (gate) ObjectDisposedException.ThrowIf(disposed, this); }
        private IDisposable Borrow(string path, CancellationToken token)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this); token.ThrowIfCancellationRequested();
                if (!directories.TryGetValue(path, out var entry))
                {
                    if (directories.Count >= Capacity)
                    {
                        var oldest = directories.Where(pair => pair.Value.Borrowers == 0).OrderBy(pair => pair.Value.Age).FirstOrDefault();
                        if (oldest.Value is null) return PinDirectory(path, token, protectLeafWrites: true); // bounded fallback if every cached lease is in use
                        directories.Remove(oldest.Key); oldest.Value.Retired = true; oldest.Value.Lease.Dispose();
                    }
                    entry = new(PinDirectory(path, token, protectLeafWrites: true), ++age); directories.Add(path, entry);
                }
                entry.Age = ++age; entry.Borrowers++;
                return new Borrowed(() =>
                {
                    lock (gate) { entry.Borrowers--; if (entry.Borrowers == 0 && entry.Retired) entry.Lease.Dispose(); }
                });
            }
        }
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return; disposed = true;
                foreach (var entry in directories.Values)
                {
                    entry.Retired = true; if (entry.Borrowers == 0) entry.Lease.Dispose();
                }
                directories.Clear();
            }
        }
        private sealed class Borrowed(Action release) : IDisposable
        {
            private Action? action = release;
            public void Dispose() => Interlocked.Exchange(ref action, null)?.Invoke();
        }
    }
}
