using System.ComponentModel;
using System.Runtime.InteropServices;
using VoiceHub.Core;

namespace VoiceHub.UI;

internal sealed class GlobalKeyboardHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;

    private readonly LowLevelKeyboardProc _callback;
    private nint _hook;
    private bool _disposed;

    public GlobalKeyboardHook()
    {
        _callback = HookCallback;
    }

    public event EventHandler<GlobalKeyStateChangedEventArgs>? KeyStateChanged;

    public bool IsRunning => _hook != nint.Zero;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_hook != nint.Zero) return;

        _hook = SetWindowsHookEx(WhKeyboardLl, _callback, GetModuleHandle(null), 0);
        if (_hook == nint.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to install the global keyboard hook.");
        }
    }

    public void Stop()
    {
        var hook = _hook;
        _hook = nint.Zero;
        if (hook != nint.Zero) UnhookWindowsHookEx(hook);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }

    private nint HookCallback(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var messageId = unchecked((int)message);
            var isPressed = messageId switch
            {
                WmKeyDown or WmSysKeyDown => true,
                WmKeyUp or WmSysKeyUp => false,
                _ => (bool?)null,
            };
            if (isPressed is not null)
            {
                try
                {
                    var virtualKey = Marshal.ReadInt32(data);
                    KeyStateChanged?.Invoke(this, new GlobalKeyStateChangedEventArgs(virtualKey, isPressed.Value));
                }
                catch (Exception ex)
                {
                    RuntimeLog.Error("Global keyboard hook handler failed.", ex);
                }
            }
        }

        return CallNextHookEx(_hook, code, message, data);
    }

    private delegate nint LowLevelKeyboardProc(int code, nint message, nint data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookEx(
        int hookId,
        LowLevelKeyboardProc callback,
        nint module,
        uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint GetModuleHandle(string? moduleName);
}

internal sealed class GlobalKeyStateChangedEventArgs(int virtualKey, bool isPressed) : EventArgs
{
    public int VirtualKey { get; } = virtualKey;
    public bool IsPressed { get; } = isPressed;
}
