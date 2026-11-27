namespace Linkroute;

/// <summary>
/// Reports the executable of each window that comes to the foreground, the Windows equivalent of
/// NSWorkspace.didActivateApplicationNotification.
/// </summary>
/// <remarks>
/// Must be created on a thread with a message loop (the UI thread): out-of-context WinEvent
/// callbacks are delivered through it.
/// </remarks>
internal sealed class ForegroundTracker : IDisposable
{
    // Held in a field so the GC doesn't collect the delegate while native code still calls it.
    private readonly NativeMethods.WinEventProc _callback;
    private readonly IntPtr _hook;
    private readonly Action<string> _onActivated;
    private uint _lastProcessId;

    public ForegroundTracker(Action<string> onActivated)
    {
        _onActivated = onActivated;
        _callback = OnEvent;
        _hook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _callback,
            0, 0, NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero) Log.Error("Couldn't watch foreground changes; follow mode won't update");
    }

    private void OnEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero) return;
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        // Switching between windows of the same app fires repeatedly; only look up a new process.
        if (pid == 0 || pid == _lastProcessId) return;
        _lastProcessId = pid;
        if (NativeMethods.ProcessImagePath(pid) is { } path) _onActivated(path);

        // TODO: Chrome and Edge give each profile's windows their own AppUserModelID when several
        // profiles are in use (SHGetPropertyStoreForWindow + PKEY_AppUserModel_ID). If that holds up,
        // follow mode could track the exact profile, not just the browser. Needs testing on Windows.
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) NativeMethods.UnhookWinEvent(_hook);
    }
}
