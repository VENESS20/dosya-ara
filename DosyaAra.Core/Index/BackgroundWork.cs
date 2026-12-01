using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DosyaAra.Core.Index;

public interface IUserStateProvider { bool ShouldPauseBackgroundWork { get; } }

/// <summary>At most five native state checks a second, only while a scan is alive.</summary>
public sealed class WindowsUserStateProvider : IUserStateProvider
{
    private readonly object gate = new();
    private long nextCheck;
    private bool paused;
    public bool ShouldPauseBackgroundWork
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            lock (gate)
            {
                long now = Environment.TickCount64;
                if (now >= nextCheck)
                {
                    int hr = Native.SHQueryUserNotificationState(out int state);
                    // On an unavailable shell, conservatively leave background work paused.
                    paused = hr < 0 || state is 2 or 3 or 4 or 7;
                    nextCheck = now + 200;
                }
                return paused;
            }
        }
    }
}

public sealed record IndexWorkerState(int ManagedThreadId, ThreadPriority RequestedPriority, bool WindowsBackgroundMode);

internal sealed class BackgroundPriority : IDisposable
{
    private readonly bool native;
    internal BackgroundPriority(Action<IndexWorkerState>? observer)
    {
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        var managedPriority = Thread.CurrentThread.Priority;
        if (OperatingSystem.IsWindows())
        {
            if (!Native.SetThreadPriority(Native.GetCurrentThread(), 0x10000)) throw new Win32Exception(Marshal.GetLastWin32Error());
            native = true;
        }
        try { observer?.Invoke(new(Environment.CurrentManagedThreadId, managedPriority, native)); }
        catch { Dispose(); throw; }
    }
    public void Dispose() { if (native) Native.SetThreadPriority(Native.GetCurrentThread(), 0x20000); }
}

internal static class Native
{
    [DllImport("shell32.dll")] internal static extern int SHQueryUserNotificationState(out int state);
    [DllImport("kernel32.dll")] internal static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetThreadPriority(IntPtr thread, int priority);
}
