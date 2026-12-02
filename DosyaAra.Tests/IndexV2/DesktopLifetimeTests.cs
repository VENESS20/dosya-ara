using DosyaAra.App.Services;
using System.Collections.Concurrent;
using System.Windows.Input;

namespace DosyaAra.Tests.IndexV2;

public sealed class DesktopLifetimeTests
{
    [Fact]
    public void Closing_hides_and_cancels_foreground_work_until_explicit_exit()
    {
        var shown = 0; var hidden = 0; var cancelled = 0;
        var lifetime = new DesktopLifetime(() => shown++, () => hidden++, () => cancelled++);
        Assert.True(lifetime.RequestClose());
        Assert.False(lifetime.IsVisible); Assert.Equal(1, hidden); Assert.Equal(1, cancelled);
        Assert.True(lifetime.RequestClose()); Assert.Equal(1, hidden); Assert.Equal(1, cancelled);
        lifetime.Toggle(); Assert.True(lifetime.IsVisible); Assert.Equal(1, shown);
        lifetime.Toggle(); Assert.False(lifetime.IsVisible); Assert.Equal(2, cancelled);
        lifetime.BeginExit(); Assert.False(lifetime.RequestClose()); Assert.True(lifetime.IsExiting);
        lifetime.Show(); lifetime.Toggle(); Assert.Equal(1, shown);
        lifetime.BeginExit(); Assert.Equal(3, cancelled);
    }

    [Theory]
    [InlineData("Ctrl+Alt+Space", "Ctrl+Alt+Space")]
    [InlineData("shift + CONTROL + F11", "Ctrl+Shift+F11")]
    [InlineData("Win+P", "Win+P")]
    [InlineData("Ctrl+Alt+0", "Ctrl+Alt+D0")]
    [InlineData("Ctrl+Alt+2", "Ctrl+Alt+D2")]
    [InlineData("Ctrl+9", "Ctrl+D9")]
    public void Gesture_roundtrips_configurable_keys(string input, string display)
    {
        Assert.True(HotkeyGesture.TryParse(input, out var gesture));
        Assert.Equal(display, gesture.ToString());
        Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var restored)); Assert.Equal(gesture, restored);
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("Space")] [InlineData("Ctrl+Ctrl+A")]
    [InlineData("Ctrl+Garbage")] [InlineData("Ctrl+LeftCtrl")] [InlineData("Ctrl+9999")]
    [InlineData("Ctrl+12")] [InlineData("Ctrl+01")] [InlineData("Ctrl+-1")]
    public void Invalid_gestures_are_rejected(string? input) => Assert.False(HotkeyGesture.TryParse(input, out _));

    [Fact]
    public void Hotkey_conflict_preserves_old_registration_and_disposal_unregisters_it_once()
    {
        var native = new FakeNative();
        var registration = new GlobalHotkeyRegistration(123, native);
        Assert.True(registration.TrySet(HotkeyGesture.Default));
        var original = registration.ActiveId;
        Assert.All(native.Attempts, call => Assert.NotEqual(0u, call.Modifiers & 0x4000));
        native.Succeed = false;
        Assert.False(registration.TrySet(new(HotkeyModifiers.Control, Key.F10)));
        Assert.Equal(original, registration.ActiveId); Assert.Equal(HotkeyGesture.Default, registration.Current);
        Assert.NotNull(registration.Warning); Assert.Empty(native.Unregistered);
        registration.Dispose(); registration.Dispose();
        Assert.Equal(new[] { original!.Value }, native.Unregistered);
    }

    [Fact]
    public void Successful_hotkey_change_registers_before_removing_old_key()
    {
        var native = new FakeNative(); using var registration = new GlobalHotkeyRegistration(123, native);
        Assert.True(registration.TrySet(HotkeyGesture.Default)); var original = registration.ActiveId;
        Assert.True(registration.TrySet(new(HotkeyModifiers.Control | HotkeyModifiers.Shift, Key.F12)));
        Assert.NotEqual(original, registration.ActiveId); Assert.Equal(new[] { original!.Value }, native.Unregistered);
        Assert.Equal(new[] { "register", "register", "unregister" }, native.Operations);
    }

    [Fact]
    public void Startup_is_read_only_until_explicit_setting_change_and_quotes_the_apphost()
    {
        var backend = new FakeStartup(); var registration = new StartupRegistration(@"C:\Program Files\DosyaAra\DosyaAra.exe", backend);
        Assert.False(registration.IsEnabled); Assert.Equal(0, backend.Writes);
        registration.SetEnabled(true);
        Assert.Equal("\"C:\\Program Files\\DosyaAra\\DosyaAra.exe\"", backend.Value);
        Assert.True(registration.IsEnabled); Assert.Equal(1, backend.Writes);
        registration.SetEnabled(false); Assert.Null(backend.Value); Assert.Equal(2, backend.Writes);
    }

    [Fact]
    public void Startup_can_explicitly_append_only_the_literal_tray_flag()
    {
        var backend = new FakeStartup();
        var registration = new StartupRegistration(@"C:\Program Files\DosyaAra\DosyaAra.exe", backend, startInTray: true);
        Assert.Equal("\"C:\\Program Files\\DosyaAra\\DosyaAra.exe\" --tray", registration.Command);
        Assert.Equal(0, backend.Writes);
        registration.SetEnabled(true); Assert.Equal(registration.Command, backend.Value); Assert.True(registration.IsEnabled);
    }

    [Theory]
    [InlineData("relative.exe")] [InlineData(@"C:\DosyaAra.cmd")]
    [InlineData("C:\\DosyaAra.exe\" --other")] [InlineData(@"\\server\share\DosyaAra.exe")]
    public void Startup_rejects_non_apphost_commands(string path)
        => Assert.Throws<ArgumentException>(() => new StartupRegistration(path, new FakeStartup()));

    [Fact]
    public void Secondary_instance_signals_primary_without_polling_and_resources_can_be_reopened()
    {
        var name = "Local\\DosyaAra.Tests." + Guid.NewGuid().ToString("N");
        using var activated = new ManualResetEventSlim();
        using (var primary = new SingleInstanceGate(new ImmediateDispatcher(), activated.Set, name))
        {
            Assert.True(primary.IsPrimary);
            using var secondary = new SingleInstanceGate(new ImmediateDispatcher(), () => throw new Exception("Secondary activation"), name);
            Assert.False(secondary.IsPrimary); secondary.ActivatePrimary();
            Assert.True(activated.Wait(TimeSpan.FromSeconds(5)));
        }
        using var replacement = new SingleInstanceGate(new ImmediateDispatcher(), () => { }, name);
        Assert.True(replacement.IsPrimary);
    }

    [Fact]
    public void Primary_disposal_requires_creating_thread_and_can_then_be_disposed_by_owner()
    {
        using var primary = new SingleInstanceGate(new ImmediateDispatcher(), () => { }, "Local\\DosyaAra.Tests." + Guid.NewGuid().ToString("N"));
        Exception? error = null;
        var thread = new Thread(() => { try { primary.Dispose(); } catch (Exception ex) { error = ex; } });
        thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(5))); Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Secondary_exit_request_is_dispatched_only_to_primary_callback()
    {
        var name = "Local\\DosyaAra.Tests." + Guid.NewGuid().ToString("N");
        using var dispatcher = new QueuedDispatcher();
        var primaryExits = 0; var secondaryExits = 0;
        using var primary = new SingleInstanceGate(dispatcher, () => { }, name, () => primaryExits++);
        using var secondary = new SingleInstanceGate(new ImmediateDispatcher(), () => { }, name, () => secondaryExits++);
        secondary.RequestExitPrimary();
        Assert.True(dispatcher.Posted.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, primaryExits); Assert.Equal(0, secondaryExits);
        dispatcher.Drain(); Assert.Equal(1, primaryExits); Assert.Equal(0, secondaryExits);
    }

    [Fact]
    public void Queued_exit_callback_is_suppressed_after_owner_disposal()
    {
        var name = "Local\\DosyaAra.Tests." + Guid.NewGuid().ToString("N");
        using var dispatcher = new QueuedDispatcher(); var exits = 0;
        using var primary = new SingleInstanceGate(dispatcher, () => { }, name, () => exits++);
        primary.RequestExitPrimary(); Assert.True(dispatcher.Posted.Wait(TimeSpan.FromSeconds(5)));
        primary.Dispose(); dispatcher.Drain(); Assert.Equal(0, exits);
        Assert.Throws<ObjectDisposedException>(primary.RequestExitPrimary);
        using var successor = new SingleInstanceGate(new ImmediateDispatcher(), () => { }, name);
        Assert.True(successor.IsPrimary);
    }

    [Fact]
    public void Primary_handoff_acquires_unowned_mutex_while_secondary_keeps_its_handle_open()
    {
        var name = "Local\\DosyaAra.Tests." + Guid.NewGuid().ToString("N");
        using var primary = new SingleInstanceGate(new ImmediateDispatcher(), () => { }, name);
        using var secondary = new SingleInstanceGate(new ImmediateDispatcher(), () => { }, name);
        Assert.True(primary.IsPrimary); Assert.False(secondary.IsPrimary);
        primary.Dispose();
        using var ready = new ManualResetEventSlim();
        using var activated = new ManualResetEventSlim();
        using var stop = new ManualResetEventSlim();
        Exception? error = null;
        var successorIsPrimary = false;
        var successorThread = new Thread(() =>
        {
            try
            {
                using var successor = new SingleInstanceGate(new ImmediateDispatcher(), activated.Set, name);
                successorIsPrimary = successor.IsPrimary;
                ready.Set();
                stop.Wait(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) { error = ex; ready.Set(); }
        });
        successorThread.Start();
        try
        {
            Assert.True(ready.Wait(TimeSpan.FromSeconds(5))); Assert.Null(error); Assert.True(successorIsPrimary);
            secondary.ActivatePrimary(); Assert.True(activated.Wait(TimeSpan.FromSeconds(5)));
        }
        finally { stop.Set(); Assert.True(successorThread.Join(TimeSpan.FromSeconds(5))); }
        Assert.Null(error);
    }

    private sealed class ImmediateDispatcher : IUiDispatcher { public void Post(Action action) => action(); }
    private sealed class QueuedDispatcher : IUiDispatcher, IDisposable
    {
        private readonly ConcurrentQueue<Action> actions = new();
        public ManualResetEventSlim Posted { get; } = new();
        public void Post(Action action) { actions.Enqueue(action); Posted.Set(); }
        public void Drain() { while (actions.TryDequeue(out var action)) action(); }
        public void Dispose() => Posted.Dispose();
    }
    private sealed class FakeStartup : IStartupRegistrationBackend
    {
        public string? Value; public int Writes;
        public string? Read() => Value;
        public void Write(string command) { Value = command; Writes++; }
        public void Delete() { Value = null; Writes++; }
    }
    private sealed class FakeNative : IGlobalHotkeyNative
    {
        public bool Succeed = true;
        public List<(int Id, uint Modifiers)> Attempts { get; } = new();
        public List<int> Unregistered { get; } = new();
        public List<string> Operations { get; } = new();
        public bool Register(nint window, int id, uint modifiers, uint key)
        { Attempts.Add((id, modifiers)); Operations.Add("register"); return Succeed; }
        public void Unregister(nint window, int id) { Unregistered.Add(id); Operations.Add("unregister"); }
    }
}
