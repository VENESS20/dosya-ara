using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DosyaAra.Core.Index;

public interface IUserStateProvider
{
    bool ShouldPauseBackgroundWork { get; }
    bool IsIdle => false;
}

internal static class BackgroundGate
{
    internal static void Wait(IUserStateProvider? provider, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); BackgroundPriority.Renew();
        if (provider is null) return;
        while (provider.ShouldPauseBackgroundWork)
            if (token.WaitHandle.WaitOne(100)) token.ThrowIfCancellationRequested();
    }
}

/// <summary>At most five native state checks a second, only while a scan is alive.</summary>
public sealed class WindowsUserStateProvider : IUserStateProvider
{
    public bool IsIdle
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            var input = new Native.LastInput { Size = (uint)Marshal.SizeOf<Native.LastInput>() };
            return Native.GetLastInputInfo(ref input) && unchecked((uint)Environment.TickCount - input.Time) >= 300_000;
        }
    }
    private readonly object gate = new();
    private long nextCheck;
    private volatile bool paused;
    public bool ShouldPauseBackgroundWork
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return false;
            // Scanners ask for every entry; only an expired state may take the shared lock.
            if (Environment.TickCount64 < Volatile.Read(ref nextCheck)) return paused;
            lock (gate)
            {
                long now = Environment.TickCount64;
                if (now >= nextCheck)
                {
                    int hr = Native.SHQueryUserNotificationState(out int state);
                    // On an unavailable shell, conservatively leave background work paused.
                    paused = hr < 0 || state is 2 or 3 or 4 or 7;
                    Volatile.Write(ref nextCheck, now + 200);
                }
                return paused;
            }
        }
    }
}

public sealed record IndexWorkerState(int ManagedThreadId, ThreadPriority RequestedPriority, bool WindowsBackgroundMode);

internal sealed class BackgroundPriority : IDisposable
{
    [ThreadStatic] private static int depth;
    [ThreadStatic] private static bool throttled;
    private readonly bool native;
    private bool disposed;
    /// <param name="observer">Told how the worker actually runs.</param>
    /// <param name="fast">Keep below-normal CPU priority, but skip background mode, which also throttles disk access.</param>
    internal BackgroundPriority(Action<IndexWorkerState>? observer, bool fast = false)
    {
        if (depth > 0)
        {
            depth++;
            try { observer?.Invoke(new(Environment.CurrentManagedThreadId, ThreadPriority.BelowNormal, throttled)); }
            catch { Dispose(); throw; }
            return;
        }
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        var managedPriority = Thread.CurrentThread.Priority;
        if (OperatingSystem.IsWindows() && !fast)
        {
            if (!Native.SetThreadPriority(Native.GetCurrentThread(), 0x10000)) throw new Win32Exception(Marshal.GetLastWin32Error());
            native = throttled = true;
        }
        depth++;
        try { observer?.Invoke(new(Environment.CurrentManagedThreadId, managedPriority, native)); }
        catch { Dispose(); throw; }
    }
    public void Dispose() { if (disposed) return; disposed = true; depth--; if (native) { throttled = false; Native.SetThreadPriority(Native.GetCurrentThread(), 0x20000); } }
    /// <summary>
    /// A garbage collection started by this thread leaves it at normal priority: the runtime cannot restore the
    /// special background level. Workers therefore renew their level at every pause check.
    /// </summary>
    internal static void Renew()
    {
        if (depth == 0 || !OperatingSystem.IsWindows()) return;
        int level = Native.GetThreadPriority(Native.GetCurrentThread());
        if (throttled)
        {
            if (level == -4) return;
            Native.SetThreadPriority(Native.GetCurrentThread(), 0x20000); Native.SetThreadPriority(Native.GetCurrentThread(), 0x10000);
        }
        else if (level >= 0) Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
    }
    /// <summary>Leaves background mode on this thread until disposed; no-op when it was not active.</summary>
    internal static IDisposable Lift() => new Lifted();
    private sealed class Lifted : IDisposable
    {
        private bool restore = throttled && Native.SetThreadPriority(Native.GetCurrentThread(), 0x20000);
        internal Lifted() { if (restore) throttled = false; }
        public void Dispose() { if (!restore) return; restore = false; throttled = Native.SetThreadPriority(Native.GetCurrentThread(), 0x10000); }
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] internal struct LastInput { internal uint Size, Time; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("shell32.dll")] internal static extern int SHQueryUserNotificationState(out int state);
    [DllImport("kernel32.dll")] internal static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] internal static extern int GetThreadPriority(IntPtr thread);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetThreadPriority(IntPtr thread, int priority);
}
