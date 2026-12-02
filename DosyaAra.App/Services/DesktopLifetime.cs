using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace DosyaAra.App.Services;

/// <summary>Window policy only: hiding stops foreground work but leaves the index alive.</summary>
public sealed class DesktopLifetime
{
    private readonly Action show, hide, cancelUiWork;
    public bool IsVisible { get; private set; }
    public bool IsExiting { get; private set; }

    public DesktopLifetime(Action show, Action hide, Action cancelUiWork, bool initiallyVisible = true)
    {
        this.show = show; this.hide = hide; this.cancelUiWork = cancelUiWork;
        IsVisible = initiallyVisible;
    }

    public void Show() { if (IsExiting) return; IsVisible = true; show(); }
    public void Hide()
    {
        if (IsExiting || !IsVisible) return;
        IsVisible = false; cancelUiWork(); hide();
    }
    public void Toggle() { if (IsVisible) Hide(); else Show(); }
    /// <returns>True when the WPF closing event must be cancelled.</returns>
    public bool RequestClose() { if (IsExiting) return false; Hide(); return true; }
    public void BeginExit() { if (IsExiting) return; IsExiting = true; cancelUiWork(); }
}

/// <summary>One process per interactive user. Construct and dispose on the same UI thread.</summary>
public sealed class SingleInstanceGate : IDisposable
{
    private static readonly object OwnershipLock = new();
    private static readonly HashSet<string> OwnedNames = new(StringComparer.Ordinal);
    private readonly string name;
    private readonly Mutex mutex;
    private readonly EventWaitHandle activation;
    private readonly RegisteredWaitHandle? wait;
    private readonly EventWaitHandle exitRequest;
    private readonly RegisteredWaitHandle? exitWait;
    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private volatile bool disposed;
    public bool IsPrimary { get; }

    public static string DefaultName
    {
        get
        {
            var user = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
            return "Local\\DosyaAra." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user)))[..24];
        }
    }

    public SingleInstanceGate(IUiDispatcher dispatcher, Action activate, string? name = null, Action? requestExit = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher); ArgumentNullException.ThrowIfNull(activate);
        name ??= DefaultName;
        this.name = name;
        mutex = new Mutex(false, name + ".Mutex");
        lock (OwnershipLock)
        {
            // A Windows mutex is recursive on its owner thread. Prevent another gate in this
            // process from becoming a second primary, but acquire an existing unowned handle.
            if (!OwnedNames.Contains(name))
            {
                try { IsPrimary = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { IsPrimary = true; }
                if (IsPrimary) OwnedNames.Add(name);
            }
        }
        try
        {
            activation = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Activate");
            exitRequest = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Exit");
            if (IsPrimary)
            {
                wait = ThreadPool.RegisterWaitForSingleObject(activation, (_, _) =>
                {
                    if (!disposed) dispatcher.Post(() => { if (!disposed) activate(); });
                }, null, Timeout.Infinite, false);
                if (requestExit is not null)
                    exitWait = ThreadPool.RegisterWaitForSingleObject(exitRequest, (_, _) =>
                    {
                        if (!disposed) dispatcher.Post(() => { if (!disposed) requestExit(); });
                    }, null, Timeout.Infinite, false);
            }
        }
        catch
        {
            disposed = true;
            wait?.Unregister(null); exitWait?.Unregister(null);
            activation?.Dispose(); exitRequest?.Dispose();
            ReleaseOwnership(); mutex.Dispose(); throw;
        }
    }

    public void ActivatePrimary() { ObjectDisposedException.ThrowIf(disposed, this); activation.Set(); }
    public void RequestExitPrimary() { ObjectDisposedException.ThrowIf(disposed, this); exitRequest.Set(); }

    public void Dispose()
    {
        if (disposed) return;
        if (IsPrimary && Environment.CurrentManagedThreadId != ownerThread)
            throw new InvalidOperationException("SingleInstanceGate must be disposed on its creating thread.");
        disposed = true;
        wait?.Unregister(null); exitWait?.Unregister(null);
        activation.Dispose(); exitRequest.Dispose();
        ReleaseOwnership();
        mutex.Dispose();
    }

    private void ReleaseOwnership()
    {
        if (!IsPrimary) return;
        lock (OwnershipLock)
        {
            mutex.ReleaseMutex();
            OwnedNames.Remove(name);
        }
    }
}

public interface IStartupRegistrationBackend
{
    string? Read();
    void Write(string command);
    void Delete();
}

public sealed class WindowsStartupRegistrationBackend : IStartupRegistrationBackend
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public string? Read() { using var key = Registry.CurrentUser.OpenSubKey(RunKey); return key?.GetValue("DosyaAra") as string; }
    public void Write(string command) { using var key = Registry.CurrentUser.CreateSubKey(RunKey); key.SetValue("DosyaAra", command, RegistryValueKind.String); }
    public void Delete() { using var key = Registry.CurrentUser.OpenSubKey(RunKey, true); key?.DeleteValue("DosyaAra", false); }
}

/// <summary>Construction and reads never register startup. Only an explicit setting change writes HKCU.</summary>
public sealed class StartupRegistration
{
    private readonly IStartupRegistrationBackend backend;
    public string Command { get; }
    public bool IsEnabled => string.Equals(backend.Read(), Command, StringComparison.OrdinalIgnoreCase);

    public StartupRegistration(string executablePath, IStartupRegistrationBackend? backend = null, bool startInTray = false)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || executablePath.IndexOfAny(['"', '\r', '\n']) >= 0 ||
            !Path.IsPathFullyQualified(executablePath) || !string.Equals(Path.GetExtension(executablePath), ".exe", StringComparison.OrdinalIgnoreCase) ||
            executablePath.StartsWith(@"\\", StringComparison.Ordinal) || executablePath.AsSpan(2).Contains(':'))
            throw new ArgumentException("A local absolute application .exe path is required.", nameof(executablePath));
        Command = "\"" + Path.GetFullPath(executablePath) + "\"" + (startInTray ? " --tray" : "");
        this.backend = backend ?? new WindowsStartupRegistrationBackend();
    }

    public void SetEnabled(bool enabled) { if (enabled) backend.Write(Command); else backend.Delete(); }
}
