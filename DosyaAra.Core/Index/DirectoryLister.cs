using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DosyaAra.Core.Index;

/// <summary>
/// Lists one directory with a single open. The handle is opened without following links, so a directory swapped
/// for a junction after it was queued lists as empty; no separate attribute query per directory is needed.
/// </summary>
internal sealed class DirectoryLister : IDisposable
{
    internal const int BufferSize = 64 * 1024;
    private const int FullDirectoryInfo = 14, NameOffset = 68;
    private readonly byte[] buffer;
    private readonly SafeFileHandle handle;
    private readonly string path;
    private int position = -1;

    internal DirectoryLister(string path, byte[] buffer)
    {
        (this.path, this.buffer) = (path, buffer);
        // FILE_LIST_DIRECTORY, share everything, OPEN_EXISTING, BACKUP_SEMANTICS | OPEN_REPARSE_POINT
        handle = CreateFileW(@"\\?\" + path, 1, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        if (handle.IsInvalid) { int error = Marshal.GetLastWin32Error(); handle.Dispose(); throw Failure(error); }
    }

    internal FileAttributes Attributes => (FileAttributes)Number(56);
    internal bool IsDirectory => (Attributes & FileAttributes.Directory) != 0;
    internal long Size => Math.Max(0, BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(position + 40)));
    internal ReadOnlySpan<char> Name => MemoryMarshal.Cast<byte, char>(buffer.AsSpan(position + NameOffset, Number(60)));
    internal long ModifiedUtcTicks
    {
        get
        {
            const long Epoch = 504_911_232_000_000_000; // 1601-01-01
            long time = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(position + 24));
            return time < 0 || time > DateTime.MaxValue.Ticks - Epoch ? 0 : time + Epoch;
        }
    }

    /// <summary>Moves to the next entry other than "." and "..".</summary>
    internal bool Next()
    {
        while (true)
        {
            int step = position < 0 ? 0 : Number(0);
            if (step > 0) position += step;
            else
            {
                if (!GetFileInformationByHandleEx(handle, FullDirectoryInfo, buffer, buffer.Length))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error is 18 or 2) return false; // no more files; an empty volume root reports "not found"
                    throw Failure(error);
                }
                position = 0;
            }
            if (Name is not ("." or "..")) return true;
        }
    }
    private int Number(int offset) => BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(position + offset));
    private Exception Failure(int error)
    {
        string text = new Win32Exception(error).Message + " (" + path + ")";
        return error == 5 ? new UnauthorizedAccessException(text) : new IOException(text, unchecked((int)0x80070000 | error));
    }
    public void Dispose() => handle.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, [Out] byte[] buffer, int size);
}
