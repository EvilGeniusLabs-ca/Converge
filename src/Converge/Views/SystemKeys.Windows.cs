using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Input;

namespace Converge.Views
{
    // Windows keeps some key combinations for itself, before any program sees them:
    // Alt+Tab, Alt+Esc, the Windows key and its shortcuts, Ctrl+Esc. While a remote
    // desktop has the keyboard, a low-level keyboard hook takes those keys first and
    // hands them to the session instead, as mstsc does (Decisions.md: System keys go
    // to the remote desktop).
    //
    // Taken: left Alt (Windows never sees it held, so Alt+Tab, Alt+Esc, Alt+F4 and
    // Alt+Space never form locally, and Converge's menu bar never opens on it),
    // both Windows keys, Esc while Ctrl is held, and Print Screen with or without
    // modifiers (2026-10-05: otherwise a local screenshot tool such as ShareX took it
    // through its global hotkey, so the screenshot was of the host, not the remote).
    // Everything else reaches the
    // session view the normal way. Right Alt is left alone: it is AltGr on many
    // layouts, which VNC needs locally to type characters. Ctrl+Alt+Del and
    // Windows+L cannot be taken by any program.
    //
    // The hook runs on the UI thread (it is installed there and Windows calls it
    // through that thread's message loop) and must answer quickly, or Windows drops it.
    public static partial class SystemKeys
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int LLKHF_UP = 0x80;
        private const int VK_ESCAPE = 0x1B, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_CONTROL = 0x11, VK_LMENU = 0xA4, VK_SNAPSHOT = 0x2C;

        private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

        // Kept in a field: Windows holds only a pointer to it
        private static HookProc? _proc;
        private static IntPtr _hook;

        private static Action<PhysicalKey, bool>? _handler;
        private static IntPtr _window;

        // Keys whose press was taken: their release is taken too, wherever the
        // keyboard has gone since, so Windows never sees half a key
        private static readonly HashSet<int> _taken = [];

        [SupportedOSPlatform("windows")]
        private static IDisposable CaptureWindows(TopLevel topLevel, Action<PhysicalKey, bool> handler)
        {
            if (topLevel.TryGetPlatformHandle()?.Handle is not { } window)
                return Nothing.Instance;
            // Installed once and kept: removing it while a taken key is still down
            // would hand Windows that key's release alone
            if (_hook == IntPtr.Zero)
            {
                _proc = OnKey;
                _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
                if (_hook == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not install the keyboard hook.");
            }
            _handler = handler;
            _window = window;
            return new Release(handler);
        }

        private sealed class Release(Action<PhysicalKey, bool>? handler) : IDisposable
        {
            public void Dispose()
            {
                if (handler is not null && ReferenceEquals(_handler, handler))
                {
                    _handler = null;
                    _window = IntPtr.Zero;
                }
            }
        }

        private static IntPtr OnKey(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0)
            {
                var vk = Marshal.ReadInt32(data);
                var flags = Marshal.ReadInt32(data, 8);
                var released = (flags & LLKHF_UP) != 0;
                if (released)
                {
                    if (_taken.Remove(vk))
                    {
                        if (Key(vk) is { } key)
                            _handler?.Invoke(key, false);
                        return 1;
                    }
                }
                // A held key repeats its press. A key that was taken stays taken until
                // it is released, even once the session has lost the keyboard:
                // passing a repeat on would let Windows see the key go down and never
                // come up - a stuck local Alt (seen 2026-10-02: Alt+Space then opened
                // the local launcher)
                else if (_taken.Contains(vk))
                {
                    if (_handler is { } handler && GetForegroundWindow() == _window && Key(vk) is { } key)
                        handler(key, true);
                    return 1;
                }
                else if (_handler is { } handler && GetForegroundWindow() == _window && Taken(vk) && Key(vk) is { } key)
                {
                    _taken.Add(vk);
                    handler(key, true);
                    return 1;
                }
            }
            return CallNextHookEx(_hook, code, message, data);
        }

        private static bool Taken(int vk) => vk switch
        {
            VK_LMENU or VK_LWIN or VK_RWIN or VK_SNAPSHOT => true,
            VK_ESCAPE => (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0,
            _ => false
        };

        private static PhysicalKey? Key(int vk) => vk switch
        {
            VK_LMENU => PhysicalKey.AltLeft,
            VK_LWIN => PhysicalKey.MetaLeft,
            VK_RWIN => PhysicalKey.MetaRight,
            VK_ESCAPE => PhysicalKey.Escape,
            VK_SNAPSHOT => PhysicalKey.PrintScreen,
            _ => null
        };

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int hook, HookProc proc, IntPtr module, uint threadId);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? name);
    }
}
