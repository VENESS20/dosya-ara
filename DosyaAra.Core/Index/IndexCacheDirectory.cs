using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace DosyaAra.Core.Index;

/// <summary>Cache-only handle-relative IO. Never used by the metadata scanner or watcher.</summary>
internal sealed class IndexCacheDirectory : IDisposable
{
    private readonly List<SafeFileHandle> handles = new();
    private SafeFileHandle Leaf => handles[^1];
    internal IndexCacheDirectory(string path, bool create, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows gerekir.");
        path = Path.GetFullPath(path);
        if (path.StartsWith(@"\\") || path.Length < 3 || path[1] != ':' || new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network)
            throw new IOException("Yerel standart önbellek yolu gerekir.");
        try
        {
            token.ThrowIfCancellationRequested();
            handles.Add(Open(@"\??\" + Path.GetPathRoot(path), IntPtr.Zero, directory: true, create: false, write: false));
            foreach (string part in path[3..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                token.ThrowIfCancellationRequested(); ValidateName(part);
                handles.Add(OpenRelative(part, directory: true, create, write: false));
            }
        }
        catch { Dispose(); throw; }
    }
    internal static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.EndsWith('.') || name.EndsWith(' ') || name.IndexOfAny(['\\', '/', ':', '\0', '*', '?', '"', '<', '>', '|']) >= 0)
            throw new IOException("Geçersiz önbellek bileşeni.");
    }
    internal FileStream Read(string name)
    {
        ValidateName(name);
        return new FileStream(OpenRelative(name, false, false, false), FileAccess.Read, 65536, false);
    }
    internal FileStream Create(string name)
    {
        ValidateName(name);
        return new FileStream(OpenRelative(name, false, true, true), FileAccess.ReadWrite, 65536, false);
    }
    private SafeFileHandle OpenRelative(string name, bool directory, bool create, bool write)
    {
        var parent = Leaf;
        bool added = false;
        try
        {
            parent.DangerousAddRef(ref added);
            return Open(name, parent.DangerousGetHandle(), directory, create, write);
        }
        finally { if (added) parent.DangerousRelease(); }
    }
    internal void Replace(SafeFileHandle source, string name)
    {
        ValidateName(name);
        // FILE_RENAME_INFO: relative name anchored to the already opened cache directory.
        int rootOffset = IntPtr.Size == 8 ? 8 : 4, lengthOffset = rootOffset + IntPtr.Size, nameOffset = lengthOffset + 4;
        byte[] nameBytes = Encoding.Unicode.GetBytes(name);
        IntPtr memory = Marshal.AllocHGlobal(nameOffset + nameBytes.Length);
        var parent = Leaf;
        bool added = false;
        try
        {
            parent.DangerousAddRef(ref added);
            Marshal.Copy(new byte[nameOffset], 0, memory, nameOffset);
            // REPLACE_IF_EXISTS | POSIX_SEMANTICS: existing readers retain their old file handle.
            Marshal.WriteInt32(memory, 3); Marshal.WriteIntPtr(memory, rootOffset, parent.DangerousGetHandle());
            Marshal.WriteInt32(memory, lengthOffset, nameBytes.Length); Marshal.Copy(nameBytes, 0, memory + nameOffset, nameBytes.Length);
            int status = NtSetInformationFile(source, out _, memory, (uint)(nameOffset + nameBytes.Length), 65); // FileRenameInformationEx
            if (status < 0) throw Error((int)RtlNtStatusToDosError(status));
        }
        finally { if (added) parent.DangerousRelease(); Marshal.FreeHGlobal(memory); }
    }
    internal static void RemoveOwnedTemporary(SafeFileHandle file)
    {
        IntPtr memory = Marshal.AllocHGlobal(4);
        try { Marshal.WriteInt32(memory, 1); if (!SetFileInformationByHandle(file, 4, memory, 4)) throw Error(Marshal.GetLastPInvokeError()); }
        finally { Marshal.FreeHGlobal(memory); }
    }
    private static SafeFileHandle Open(string name, IntPtr parent, bool directory, bool create, bool write)
    {
        IntPtr text = Marshal.StringToHGlobalUni(name), unicode = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        try
        {
            Marshal.StructureToPtr(new UnicodeString { Length = checked((ushort)(name.Length * 2)), MaximumLength = checked((ushort)(name.Length * 2 + 2)), Buffer = text }, unicode, false);
            var attributes = new ObjectAttributes { Length = Marshal.SizeOf<ObjectAttributes>(), RootDirectory = parent, ObjectName = unicode, Attributes = 0x1040 }; // DONT_REPARSE | CASE_INSENSITIVE
            uint access = directory ? 0x1000A1u : write ? 0xC0110000u : 0x80100000u;
            // FILE_OPEN_REPARSE_POINT; single component relative to a checked directory handle.
            int status = NtCreateFile(out var handle, access, ref attributes, out _, IntPtr.Zero, 0x80,
                write ? 5u : directory ? 3u : 7u, create ? directory ? 3u : 2u : 1u,
                0x200020u | (directory ? 1u : 0x40u), IntPtr.Zero, 0);
            if (status < 0) { handle?.Dispose(); throw Error((int)RtlNtStatusToDosError(status)); }
            try
            {
                if (!GetFileInformationByHandle(handle, out var info)) throw Error(Marshal.GetLastPInvokeError());
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0 || ((info.Attributes & FileAttributes.Directory) != 0) != directory ||
                    (!directory && (info.Links > 1 || write && info.Links != 1)))
                    throw new IOException("Bağlantı/çoklu link veya değişmiş önbellek türü reddedildi.");
                return handle;
            }
            catch { handle.Dispose(); throw; }
        }
        finally { Marshal.FreeHGlobal(unicode); Marshal.FreeHGlobal(text); }
    }
    private static Exception Error(int code) => code is 2 or 3 ? new FileNotFoundException("Önbellek bulunamadı.") :
        code == 5 ? new UnauthorizedAccessException("Önbelleğe erişilemiyor.") : new IOException(new Win32Exception(code).Message);
    public void Dispose() { for (int i = handles.Count - 1; i >= 0; i--) handles[i].Dispose(); handles.Clear(); }
    [StructLayout(LayoutKind.Sequential)] private struct UnicodeString { internal ushort Length, MaximumLength; internal IntPtr Buffer; }
    [StructLayout(LayoutKind.Sequential)] private struct ObjectAttributes { internal int Length; internal IntPtr RootDirectory, ObjectName; internal uint Attributes; internal IntPtr SecurityDescriptor, SecurityQualityOfService; }
    [StructLayout(LayoutKind.Sequential)] private struct IoStatus { internal IntPtr Status, Information; }
    [StructLayout(LayoutKind.Sequential)] private struct HandleData
    {
        internal FileAttributes Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("ntdll.dll")] private static extern int NtCreateFile(out SafeFileHandle file, uint access, ref ObjectAttributes attributes, out IoStatus io,
        IntPtr allocation, uint fileAttributes, uint share, uint disposition, uint options, IntPtr ea, uint eaLength);
    [DllImport("ntdll.dll")] private static extern uint RtlNtStatusToDosError(int status);
    [DllImport("ntdll.dll")] private static extern int NtSetInformationFile(SafeFileHandle file, out IoStatus io, IntPtr info, uint size, int type);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleData info);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int type, IntPtr info, uint size);
}
