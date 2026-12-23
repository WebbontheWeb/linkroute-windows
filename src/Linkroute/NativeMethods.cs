using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Linkroute;

internal static class NativeMethods
{
    public const uint ASFW_ANY = unchecked((uint)-1);
    public const int VK_SHIFT = 0x10;

    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    public const int SHCNE_ASSOCCHANGED = 0x08000000;
    public const uint SHCNF_IDLIST = 0x0000;

    public delegate void WinEventProc(
        IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    public static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr module, WinEventProc callback, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    public static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    public static extern bool AllowSetForegroundWindow(uint processId);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int key);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll")]
    public static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetNamedPipeServerProcessId(SafeHandle pipe, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCommandLineW();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        SafeHandle token, int informationClass, out int information, int length, out int returnLength);

    [DllImport("shell32.dll")]
    public static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    public static bool IsKeyDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    /// <summary>This process's command line, unmodified (<see cref="Environment.CommandLine"/> is rebuilt).</summary>
    public static string RawCommandLine() => Marshal.PtrToStringUni(GetCommandLineW()) ?? "";

    /// <summary>
    /// True when this process runs as administrator while the user's ordinary apps don't.
    /// False when UAC is off, since then everything runs at the same level.
    /// </summary>
    public static bool IsElevatedByUac()
    {
        const int TokenElevationType = 18;
        const int TokenElevationTypeFull = 2;
        using var identity = WindowsIdentity.GetCurrent();
        return GetTokenInformation(identity.AccessToken, TokenElevationType, out var type, sizeof(int), out _)
            && type == TokenElevationTypeFull;
    }

    /// <summary>Full path of a process's executable, or null if it can't be read (e.g. an elevated process).</summary>
    public static string? ProcessImagePath(uint processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var size = (uint)buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, (int)size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}
