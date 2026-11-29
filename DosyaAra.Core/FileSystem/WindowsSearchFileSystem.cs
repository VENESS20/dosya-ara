using System.ComponentModel;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using NativeEntry = System.IO.Enumeration.FileSystemEntry;
namespace DosyaAra.Core.FileSystem;
public sealed partial class WindowsSearchFileSystem : ISearchFileSystem, ISearchSessionFactory
{
    public ISearchFileSystemSession CreateSearchSession() => new SearchSession(this);
    /// <summary>Pins an existing local directory and its ancestors without following reparse points.</summary>
    public static IDisposable AcquireDirectoryReadLease(string path, CancellationToken token = default)
        => PinDirectory(Prepare(path, token), token, protectLeafWrites: true);
    public SearchEntry GetEntry(string path, CancellationToken token)
    {
        path = Prepare(path, token);
        using var parents = PinDirectory(Path.GetDirectoryName(path), token);
        var attributes = File.GetAttributes(path);
        bool link = (attributes & FileAttributes.ReparsePoint) != 0, directory = (attributes & FileAttributes.Directory) != 0;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        name = string.IsNullOrEmpty(name) ? path : name;
        if (link) return new(path, name, directory, true, 0, DateTimeOffset.UnixEpoch);
        using var handle = Open(path, directory ? 0x81u : 0x80u, directory);
        if (!GetFileInformationByHandle(handle, out var info)) throw new IOException(new Win32Exception(Marshal.GetLastPInvokeError()).Message);
        var modified = DateTime.FromFileTimeUtc(((long)(uint)info.Write.dwHighDateTime << 32) | (uint)info.Write.dwLowDateTime);
        return new(path, name, directory, false, directory ? 0 : checked((long)(((ulong)info.SizeHigh << 32) | info.SizeLow)), modified)
        { DirectoryIdentity = directory ? DirectoryIdentity(handle, info) : null };
    }
    public IEnumerable<SearchEntry> EnumerateDirectory(string path, CancellationToken token)
    {
        path = Prepare(path, token);
        using var lease = PinDirectory(path, token);
        var entries = new FileSystemEnumerable<SearchEntry>(path, (ref NativeEntry entry) =>
        {
            bool link = (entry.Attributes & FileAttributes.ReparsePoint) != 0;
            return new(entry.ToFullPath(), entry.FileName.ToString(), entry.IsDirectory, link, entry.IsDirectory || link ? 0 : entry.Length, entry.LastWriteTimeUtc);
        }, new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0, ReturnSpecialDirectories = false });
        foreach (var entry in entries) { token.ThrowIfCancellationRequested(); yield return entry; }
    }
    public Stream OpenRead(string path, CancellationToken token)
    {
        path = Prepare(path, token);
        using var parents = PinDirectory(Path.GetDirectoryName(path), token);
        var handle = Open(path, 0x80000000, directory: false);
        try { token.ThrowIfCancellationRequested(); return new FileStream(handle, FileAccess.Read, 16384, isAsync: false); }
        catch { handle.Dispose(); throw; }
    }
    private static Lease PinDirectory(string? path, CancellationToken token, bool protectLeafWrites = false)
    {
        var pending = new Stack<string>();
        for (var current = path; current is not null; current = Path.GetDirectoryName(current)) pending.Push(current);
        var handles = new List<SafeFileHandle>();
        try
        {
            while (pending.TryPop(out var parent))
            {
                token.ThrowIfCancellationRequested();
                handles.Add(Open(parent, 0x81, directory: true, share: protectLeafWrites && StringComparer.Ordinal.Equals(parent, path) ? 0x1u : 0x3u));
            }
            return new(handles);
        }
        catch { foreach (var handle in handles) handle.Dispose(); throw; }
    }
    private static SafeFileHandle Open(string path, uint access, bool directory, uint share = 0x3)
    {
        var native = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
        // OPEN_REPARSE_POINT; LIST_DIRECTORY/read access makes no-share-delete effective.
        var handle = CreateFileW(native, access, share, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        try
        {
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var data))
            {
                var error = Marshal.GetLastPInvokeError();
                if (error == 5) throw new UnauthorizedAccessException(path);
                throw new IOException(path + ": " + new Win32Exception(error).Message);
            }
            if ((data.Attributes & FileAttributes.ReparsePoint) != 0 || ((data.Attributes & FileAttributes.Directory) != 0) != directory)
                throw new IOException("Bağlantı veya değişmiş girdi türü takip edilmez: " + path);
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }
    private static string Prepare(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows okuyucusu Windows gerektirir.");
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var ordinary = fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? fullPath[4..] : fullPath;
        if (ordinary.StartsWith(@"\\", StringComparison.Ordinal) || ordinary.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Ağ yolları bu sürümün kapsamı dışındadır.");
        var root = Path.GetPathRoot(ordinary);
        if (string.IsNullOrEmpty(root) || new DriveInfo(root).DriveType == DriveType.Network)
            throw new IOException("Yerel bir sürücü yolu gerekir.");
        return fullPath;
    }
    private static string DirectoryIdentity(SafeFileHandle handle, HandleData info)
    {
        var path = new StringBuilder(512);
        uint length = GetFinalPathNameByHandleW(handle, path, (uint)path.Capacity, 1); // VOLUME_NAME_GUID
        if (length >= path.Capacity)
        {
            path = new StringBuilder(checked((int)length + 1));
            length = GetFinalPathNameByHandleW(handle, path, (uint)path.Capacity, 1);
        }
        if (length == 0 || length >= path.Capacity) throw new IOException("Dizin kimliği okunamadı.");
        var value = path.ToString(); var volumeEnd = value.IndexOf('\\', 4);
        if (!value.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) || volumeEnd < 0) throw new IOException("Yerel birim kimliği bulunamadı.");
        return $"{value[..volumeEnd].ToUpperInvariant()}:{info.IndexHigh:X8}{info.IndexLow:X8}";
    }
    private sealed class Lease(List<SafeFileHandle> handles) : IDisposable { public void Dispose() { foreach (var handle in handles) handle.Dispose(); } }
    [StructLayout(LayoutKind.Sequential)]
    private struct HandleData
    {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out HandleData data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint length, uint flags);
}
