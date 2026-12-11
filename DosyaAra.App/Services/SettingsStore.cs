using System.IO;
using System.Text.Json;
using DosyaAra.Core.Search;
using DosyaAra.Core.FileSystem;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace DosyaAra.App.Services;
public sealed record RecentSearch(SearchOptions Options, DateTimeOffset When)
{
    public string Label => $"{(string.IsNullOrEmpty(Options.ContentPattern) ? "Ad araması" : Options.ContentPattern)} • {Options.NamePattern} • {Options.Roots.Count} klasör";
}
public sealed record WindowSettings
{
    public double Width { get; init; } = 1400;
    public double Height { get; init; } = 900;
    public double? Left { get; init; }
    public double? Top { get; init; }
    public bool Maximized { get; init; }
    public SearchOptions Query { get; init; } = new();
    public IReadOnlyList<RecentSearch> Recent { get; init; } = [];
    public IReadOnlyList<string>? IndexRoots { get; init; }
    public IReadOnlyList<string> IndexExclusions { get; init; } = ["$Recycle.Bin", "System Volume Information", @"Windows\WinSxS"];
    public bool DefaultNameMode { get; init; } = true;
    public string Hotkey { get; init; } = "Ctrl+Alt+Space";
    public bool StartWithWindows { get; init; }
    public string NameQuery { get; init; } = "";
}
public sealed class SettingsStore(string directory)
{
    public static string DefaultDirectory => Environment.GetEnvironmentVariable("DOSYAARA_SETTINGS_DIRECTORY")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DosyaAra");
    public string FilePath { get; } = Path.Combine(Path.GetFullPath(directory), "settings.json");
    public string? Warning { get; private set; }
    public WindowSettings Load()
    {
        Warning = null;
        try
        {
            using var lease = AcquireDirectory(Path.GetDirectoryName(FilePath)!, create: false);
            if (lease is null || !CheckFile(FilePath)) return new();
            using var stream = new WindowsSearchFileSystem().OpenRead(FilePath, default);
            if (stream.Length > 1024 * 1024) throw new IOException("Ayar dosyası çok büyük.");
            using var reader = new StreamReader(stream);
            return Normalize(JsonSerializer.Deserialize<WindowSettings>(reader.ReadToEnd()) ?? new());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { Warning = "Ayarlar okunamadı; varsayılanlar kullanılıyor. " + ex.Message; return new(); }
    }
    public void Save(WindowSettings value)
    {
        value = Normalize(value);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, new JsonSerializerOptions { WriteIndented = true });
        if (bytes.Length > 1024 * 1024) throw new IOException("Ayar dosyası çok büyük.");
        using var lease = AcquireDirectory(Path.GetDirectoryName(FilePath)!, create: true);
        CheckFile(FilePath);
        // OPEN_ALWAYS does not truncate: validate the no-follow handle before writing.
        // Direct write keeps the directory's reparse-write protection held throughout.
        var native = FilePath.StartsWith(@"\\?\", StringComparison.Ordinal) ? FilePath : @"\\?\" + FilePath;
        using var handle = CreateFileW(native, 0x40000000, 0, IntPtr.Zero, 4, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info))
            throw new IOException("Ayar dosyası açılamadı.", new Win32Exception(Marshal.GetLastWin32Error()));
        if ((info.Attributes & (0x400u | 0x10u)) != 0 || info.Links != 1) throw new IOException("Bağlantılı veya dizin türündeki ayar dosyasına yazılmaz.");
        using var stream = new FileStream(handle, FileAccess.Write);
        stream.SetLength(0); stream.Write(bytes); stream.Flush(flushToDisk: true);
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct HandleData
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleData info);
    private static SearchOptions CleanQuery(SearchOptions? query)
    {
        query ??= new();
        return query with
        {
            ExplicitFiles = null, // transient selected file sets are never serialized as search history
            Roots = (query.Roots ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Take(128).ToArray(),
            Extensions = (query.Extensions ?? []).Where(p => p is not null).Take(128).ToArray(),
            ExcludedDirectories = (query.ExcludedDirectories ?? []).Where(p => p is not null).Take(128).ToArray(),
            NamePattern = query.NamePattern ?? "*", ContentPattern = query.ContentPattern ?? ""
        };
    }
    private static WindowSettings Normalize(WindowSettings value) => value with
    {
        Width = double.IsFinite(value.Width) ? Math.Clamp(value.Width, 900, 10000) : 1400,
        Height = double.IsFinite(value.Height) ? Math.Clamp(value.Height, 600, 10000) : 900,
        Left = value.Left is { } left && double.IsFinite(left) ? left : null,
        Top = value.Top is { } top && double.IsFinite(top) ? top : null,
        Query = CleanQuery(value.Query),
        IndexRoots = value.IndexRoots?.Where(IsLocalIndexRoot).Take(128).Select(Path.GetFullPath).ToArray(),
        IndexExclusions = (value.IndexExclusions ?? ["$Recycle.Bin", "System Volume Information", @"Windows\WinSxS"]).Where(p => !string.IsNullOrWhiteSpace(p?.Replace('/', Path.DirectorySeparatorChar).Trim(Path.DirectorySeparatorChar))).Take(128).ToArray(),
        Hotkey = HotkeyGesture.TryParse(value.Hotkey, out var gesture) ? gesture.ToString() : "Ctrl+Alt+Space",
        NameQuery = value.NameQuery is { Length: <= 8192 } nameQuery ? nameQuery : "",
        Recent = (value.Recent ?? []).Where(item => item is not null).Take(12).Select(item => item with { Options = CleanQuery(item.Options) }).ToArray()
    };
    private static bool IsLocalIndexRoot(string path)
    {
        try { return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\") && path.Length >= 3 && path[1] == ':' && !path.AsSpan(2).Contains(':') && Path.GetFullPath(path).Length > 0; }
        catch (ArgumentException) { return false; }
    }
    private static bool CheckFile(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Bağlantılı ayar dosyası kullanılmaz.");
            return true;
        }
        catch (FileNotFoundException) { return false; }
    }
    internal static IDisposable? AcquireDirectory(string directory, bool create)
    {
        var components = new Stack<string>();
        for (string? current = Path.GetFullPath(directory); current is not null; current = Path.GetDirectoryName(current)) components.Push(current);
        IDisposable? lease = null;
        try
        {
            while (components.TryPop(out var component))
            {
                if (lease is not null)
                {
                    bool exists;
                    try { File.GetAttributes(component); exists = true; }
                    catch (FileNotFoundException) { exists = false; }
                    catch (DirectoryNotFoundException) { exists = false; }
                    if (!exists)
                    {
                        if (!create) { lease.Dispose(); return null; }
                        // One direct child only; its parent remains pinned throughout creation.
                        Directory.CreateDirectory(component);
                    }
                }
                var next = WindowsSearchFileSystem.AcquireDirectoryReadLease(component);
                lease?.Dispose(); lease = next;
            }
            return lease;
        }
        catch { lease?.Dispose(); throw; }
    }
}
