using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using TrayIcon = System.Windows.Forms.NotifyIcon;
using TrayMenu = System.Windows.Forms.ContextMenuStrip;

namespace DosyaAra.App.Services;

[Flags]
public enum HotkeyModifiers : uint { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, Key Key)
{
    public static HotkeyGesture Default => new(HotkeyModifiers.Control | HotkeyModifiers.Alt, Key.Space);
    public bool IsValid => Modifiers != HotkeyModifiers.None && ((uint)Modifiers & ~15u) == 0 && Enum.IsDefined(Key) &&
        KeyInterop.VirtualKeyFromKey(Key) > 0 && Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.DeadCharProcessed);

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = HotkeyModifiers.None;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            var modifier = parts[i].ToUpperInvariant() switch
            { "CTRL" or "CONTROL" => HotkeyModifiers.Control, "ALT" => HotkeyModifiers.Alt,
              "SHIFT" => HotkeyModifiers.Shift, "WIN" or "WINDOWS" => HotkeyModifiers.Windows, _ => HotkeyModifiers.None };
            if (modifier == HotkeyModifiers.None || (modifiers & modifier) != 0) return false;
            modifiers |= modifier;
        }
        var keyToken = parts[^1];
        Key key;
        if (keyToken.Length == 1 && keyToken[0] is >= '0' and <= '9')
            key = (Key)((int)Key.D0 + keyToken[0] - '0');
        else if (keyToken.Length == 0 || !char.IsLetter(keyToken[0]) ||
            !Enum.TryParse(keyToken, true, out key) || !Enum.IsDefined(key)) return false;
        var candidate = new HotkeyGesture(modifiers, key);
        if (!candidate.IsValid) return false;
        gesture = candidate; return true;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Windows)) parts.Add("Win");
        parts.Add(Key.ToString()); return string.Join("+", parts);
    }
}

public interface IGlobalHotkeyNative
{
    bool Register(nint window, int id, uint modifiers, uint key);
    void Unregister(nint window, int id);
}

public sealed class WindowsGlobalHotkeyNative : IGlobalHotkeyNative
{
    public bool Register(nint window, int id, uint modifiers, uint key) => RegisterHotKey(window, id, modifiers, key);
    public void Unregister(nint window, int id) => UnregisterHotKey(window, id);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}

/// <summary>Registers a replacement first; conflict preserves the working registration.</summary>
public sealed class GlobalHotkeyRegistration : IDisposable
{
    private readonly nint window;
    private readonly IGlobalHotkeyNative native;
    private bool disposed;
    public int? ActiveId { get; private set; }
    public HotkeyGesture? Current { get; private set; }
    public string? Warning { get; private set; }
    public GlobalHotkeyRegistration(nint window, IGlobalHotkeyNative? native = null)
    { this.window = window; this.native = native ?? new WindowsGlobalHotkeyNative(); }
    public bool TrySet(HotkeyGesture gesture)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!gesture.IsValid) { Warning = "Geçersiz genel kısayol."; return false; }
        if (Current == gesture) { Warning = null; return true; }
        var nextId = ActiveId == 0x4D00 ? 0x4D01 : 0x4D00;
        if (!native.Register(window, nextId, (uint)gesture.Modifiers | 0x4000u, (uint)KeyInterop.VirtualKeyFromKey(gesture.Key)))
        { Warning = $"{gesture} kısayolu kaydedilemedi; başka bir uygulama kullanıyor olabilir."; return false; }
        if (ActiveId is int previous) native.Unregister(window, previous);
        ActiveId = nextId; Current = gesture; Warning = null; return true;
    }
    public void Dispose()
    { if (disposed) return; disposed = true; if (ActiveId is int id) native.Unregister(window, id); ActiveId = null; Current = null; }
}

/// <summary>Owns the tray and WPF hook. Create after SourceInitialized, on the UI thread.</summary>
public sealed class WindowsDesktopIntegration : IDisposable
{
    private readonly Window window;
    private readonly DesktopLifetime lifetime;
    private readonly Action exit;
    private readonly HwndSource source;
    private readonly GlobalHotkeyRegistration hotkey;
    private readonly TrayIcon tray;
    private readonly TrayMenu menu;
    private readonly System.Drawing.Icon icon;
    private bool disposed;
    public string? HotkeyWarning => hotkey.Warning;

    public WindowsDesktopIntegration(Window window, DesktopLifetime lifetime, Action reindex, Action exit,
        HotkeyGesture? gesture = null)
    {
        this.window = window; this.lifetime = lifetime; this.exit = exit;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        source = HwndSource.FromHwnd(handle) ?? throw new InvalidOperationException("Window handle is unavailable.");
        var cleanup = new Stack<Action>();
        try
        {
            hotkey = new GlobalHotkeyRegistration(handle);
            cleanup.Push(hotkey.Dispose);
            using var iconStream = typeof(WindowsDesktopIntegration).Assembly.GetManifestResourceStream("DosyaAra.App.Assets.DosyaAra.ico") ??
                throw new InvalidOperationException("DosyaAra application icon is unavailable.");
            using var originalIcon = new System.Drawing.Icon(iconStream);
            icon = (System.Drawing.Icon)originalIcon.Clone();
            cleanup.Push(icon.Dispose);
            menu = new TrayMenu();
            cleanup.Push(menu.Dispose);
            menu.Items.Add("Aç", null, (_, _) => OnUi(lifetime.Show));
            menu.Items.Add("Yeniden dizinle", null, (_, _) => OnUi(reindex));
            menu.Items.Add("Çıkış", null, (_, _) => OnUi(Exit));
            tray = new TrayIcon();
            cleanup.Push(() => { try { tray.Visible = false; } finally { tray.Dispose(); } });
            tray.Text = "DosyaAra"; tray.Icon = icon; tray.ContextMenuStrip = menu; tray.Visible = true;
            tray.DoubleClick += TrayDoubleClick;
            cleanup.Push(() => tray.DoubleClick -= TrayDoubleClick);
            cleanup.Push(() => { if (!source.IsDisposed) source.RemoveHook(WindowMessage); });
            source.AddHook(WindowMessage);
            cleanup.Push(() => window.Closing -= WindowClosing);
            window.Closing += WindowClosing;
            hotkey.TrySet(gesture ?? HotkeyGesture.Default);
        }
        catch
        {
            disposed = true;
            // Clean every acquired resource while preserving the construction failure.
            while (cleanup.TryPop(out var release))
                try { release(); } catch { }
            throw;
        }
    }

    public bool TrySetHotkey(HotkeyGesture gesture) => hotkey.TrySet(gesture);
    private void OnUi(Action action) { if (!disposed) window.Dispatcher.InvokeAsync(() => { if (!disposed) action(); }); }
    private void TrayDoubleClick(object? sender, EventArgs e) => OnUi(lifetime.Show);
    private void WindowClosing(object? sender, CancelEventArgs e) => e.Cancel = lifetime.RequestClose();
    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && hotkey.ActiveId == (int)wParam)
        { handled = true; if (!window.IsVisible || window.WindowState == WindowState.Minimized) lifetime.Show(); else lifetime.Hide(); }
        return 0;
    }
    private void Exit() { lifetime.BeginExit(); exit(); }
    public void Dispose()
    {
        if (disposed) return;
        window.Dispatcher.VerifyAccess(); disposed = true;
        window.Closing -= WindowClosing;
        if (!source.IsDisposed) source.RemoveHook(WindowMessage);
        hotkey.Dispose();
        tray.Visible = false; tray.DoubleClick -= TrayDoubleClick; tray.Dispose(); menu.Dispose(); icon.Dispose();
    }
}
