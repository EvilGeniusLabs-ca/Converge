using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;

namespace Converge.Views
{
    // macOS keeps some key combinations for itself before any program sees them:
    // Cmd+Tab, Cmd+Space, Cmd+Q, the Cmd+Shift+3/4/5 screenshots, Control+arrows for
    // Mission Control and Spaces. While a remote desktop has the keyboard, a Quartz
    // event tap takes those keys first and hands them to the session instead
    // (Decisions.md: System keys on macOS and Linux). Which keys are taken, and why,
    // is in MacOSKeys.cs; this file is the tap itself.
    //
    // The tap sits at the head of the login session's event stream
    // (kCGSessionEventTap), ahead of the window server's own shortcuts, and runs on
    // the main run loop - Avalonia's UI thread - so the handler is called on the UI
    // thread, as on Windows. It must answer quickly: while it is on, every key typed
    // in any program passes through it, and macOS switches off a tap that is slow
    // (it is switched back on). So the tap is on only while a session has the
    // keyboard or a taken key is still down, and off otherwise; it is installed once
    // and kept, as the Windows hook is.
    //
    // A tap that can change key events needs Accessibility permission (System
    // Settings, Privacy & Security, Accessibility). Without it Capture takes nothing
    // and Converge works as before - Send Keys still sends the combinations - and
    // AccessibilityRefused is raised once so the window can say so.
    public static partial class SystemKeys
    {
        // True while captures cannot start because Converge does not have
        // Accessibility permission (as of the last capture tried). macOS only.
        public static bool AccessibilityMissing { get; private set; }

        // Raised once per run, on the UI thread, the first time a capture could not
        // start for want of Accessibility permission. macOS only.
        public static event Action? AccessibilityRefused;

        // Whether macOS's own permission prompt may be shown: off when the user has
        // asked not to be told (KeyboardSettings)
        public static bool AskForPermission { get; set; } = true;

        [SupportedOSPlatform("macos")]
        private static IDisposable CaptureMacOS(TopLevel topLevel, Action<PhysicalKey, bool> handler)
        {
            if (topLevel.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle platform)
                return Nothing.Instance;
            if (!MacTap.Installed)
            {
                var trusted = MacTap.Install();
                if (!trusted && !AccessibilityMissing)
                {
                    AccessibilityMissing = true;
                    // macOS's own prompt, once per run: it lists Converge under
                    // Accessibility, so the user only has to switch it on
                    if (AskForPermission)
                        MacTap.AskForAccessibility();
                    AccessibilityRefused?.Invoke();
                }
                if (trusted)
                    AccessibilityMissing = false;
                if (!MacTap.Installed)
                    return Nothing.Instance;
            }
            return MacTap.Start(platform.GetNSWindowRetained(), handler);
        }

        [SupportedOSPlatform("macos")]
        private static class MacTap
        {
            private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
            private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
            private const string ApplicationServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
            private const string ObjC = "/usr/lib/libobjc.A.dylib";

            private const uint kCGSessionEventTap = 1, kCGHeadInsertEventTap = 0, kCGEventTapOptionDefault = 0;
            private const uint kCGEventKeyDown = 10, kCGEventKeyUp = 11, kCGEventFlagsChanged = 12;
            private const uint kCGEventTapDisabledByTimeout = 0xFFFFFFFE, kCGEventTapDisabledByUserInput = 0xFFFFFFFF;
            private const uint kCGKeyboardEventKeycode = 9;

            private delegate IntPtr TapProc(IntPtr proxy, uint type, IntPtr cgEvent, IntPtr userInfo);

            // Kept in a field: macOS holds only a pointer to it
            private static TapProc? _proc;
            private static IntPtr _tap;
            private static bool _on;

            private static Action<PhysicalKey, bool>? _handler;
            // The capture's NSWindow, retained while the capture lives
            private static IntPtr _window;
            private static IntPtr _app, _isActive, _isKeyWindow, _release;

            private static readonly MacOSKeys _keys = new();

            public static bool Installed => _tap != IntPtr.Zero;

            // False when Converge does not have Accessibility permission
            public static bool Install()
            {
                // Checked first: without permission the tap cannot be made, or on
                // some versions is made and never sees a key
                if (!AXIsProcessTrusted())
                    return false;
                _proc = OnEvent;
                const ulong mask = (1UL << (int)kCGEventKeyDown) | (1UL << (int)kCGEventKeyUp) | (1UL << (int)kCGEventFlagsChanged);
                var tap = CGEventTapCreate(kCGSessionEventTap, kCGHeadInsertEventTap, kCGEventTapOptionDefault, mask, _proc, IntPtr.Zero);
                if (tap == IntPtr.Zero)
                    return true;
                var source = CFMachPortCreateRunLoopSource(IntPtr.Zero, tap, 0);
                CFRunLoopAddSource(CFRunLoopGetMain(), source, Constant(CoreFoundation, "kCFRunLoopCommonModes"));
                CFRelease(source);

                _app = Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
                _isActive = sel_registerName("isActive");
                _isKeyWindow = sel_registerName("isKeyWindow");
                _release = sel_registerName("release");
                _tap = tap;
                _on = true;
                Switch();
                return true;
            }

            public static IDisposable Start(IntPtr window, Action<PhysicalKey, bool> handler)
            {
                if (window == IntPtr.Zero)
                    return Nothing.Instance;
                if (_window != IntPtr.Zero)
                    Send(_window, _release);
                _window = window;
                _handler = handler;
                Switch();
                return new Release(handler);
            }

            private sealed class Release(Action<PhysicalKey, bool> handler) : IDisposable
            {
                public void Dispose()
                {
                    if (!ReferenceEquals(_handler, handler))
                        return;
                    _handler = null;
                    Send(_window, _release);
                    _window = IntPtr.Zero;
                    Switch();
                }
            }

            // On while a session has the keyboard or a taken key is still down
            private static void Switch()
            {
                var on = _handler is not null || _keys.Holding;
                if (on != _on)
                {
                    CGEventTapEnable(_tap, on);
                    _on = on;
                }
            }

            private static IntPtr OnEvent(IntPtr proxy, uint type, IntPtr cgEvent, IntPtr userInfo)
            {
                // macOS switches off a tap it thinks too slow, or while secure input
                // is on; switch it back on if it should be
                if (type is kCGEventTapDisabledByTimeout or kCGEventTapDisabledByUserInput)
                {
                    if (_on)
                        CGEventTapEnable(_tap, true);
                    return cgEvent;
                }
                var kind = type switch
                {
                    kCGEventKeyDown => MacOSKeyEvent.Down,
                    kCGEventKeyUp => MacOSKeyEvent.Up,
                    _ => MacOSKeyEvent.FlagsChanged
                };
                var keyCode = (int)CGEventGetIntegerValueField(cgEvent, kCGKeyboardEventKeycode);
                var handler = _handler is not null && InFront() ? _handler : null;
                var taken = _keys.Take(kind, keyCode, CGEventGetFlags(cgEvent), handler);
                // The last taken key let go after the session lost the keyboard
                if (_handler is null)
                    Switch();
                return taken ? IntPtr.Zero : cgEvent;
            }

            // Converge is the active program and the capture's window has the keyboard
            private static bool InFront() => SendBool(_app, _isActive) && SendBool(_window, _isKeyWindow);

            // AXIsProcessTrustedWithOptions with kAXTrustedCheckOptionPrompt: macOS's
            // dialog that opens the Accessibility settings
            public static void AskForAccessibility()
            {
                var keys = new[] { Constant(ApplicationServices, "kAXTrustedCheckOptionPrompt") };
                var values = new[] { Constant(CoreFoundation, "kCFBooleanTrue") };
                var library = NativeLibrary.Load(CoreFoundation);
                var options = CFDictionaryCreate(IntPtr.Zero, keys, values, 1,
                    NativeLibrary.GetExport(library, "kCFTypeDictionaryKeyCallBacks"),
                    NativeLibrary.GetExport(library, "kCFTypeDictionaryValueCallBacks"));
                AXIsProcessTrustedWithOptions(options);
                CFRelease(options);
            }

            // The value of a framework's exported constant (a CFStringRef or CFBooleanRef)
            private static IntPtr Constant(string framework, string name) =>
                Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(framework), name));

            [DllImport(CoreGraphics)]
            private static extern IntPtr CGEventTapCreate(uint tap, uint place, uint options, ulong eventsOfInterest, TapProc callback, IntPtr userInfo);

            [DllImport(CoreGraphics)]
            private static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.I1)] bool enable);

            [DllImport(CoreGraphics)]
            private static extern long CGEventGetIntegerValueField(IntPtr cgEvent, uint field);

            [DllImport(CoreGraphics)]
            private static extern ulong CGEventGetFlags(IntPtr cgEvent);

            [DllImport(CoreFoundation)]
            private static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, nint order);

            [DllImport(CoreFoundation)]
            private static extern IntPtr CFRunLoopGetMain();

            [DllImport(CoreFoundation)]
            private static extern void CFRunLoopAddSource(IntPtr runLoop, IntPtr source, IntPtr mode);

            [DllImport(CoreFoundation)]
            private static extern IntPtr CFDictionaryCreate(IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint count, IntPtr keyCallBacks, IntPtr valueCallBacks);

            [DllImport(CoreFoundation)]
            private static extern void CFRelease(IntPtr cf);

            [DllImport(ApplicationServices)]
            [return: MarshalAs(UnmanagedType.I1)]
            private static extern bool AXIsProcessTrusted();

            [DllImport(ApplicationServices)]
            [return: MarshalAs(UnmanagedType.I1)]
            private static extern bool AXIsProcessTrustedWithOptions(IntPtr options);

            [DllImport(ObjC)]
            private static extern IntPtr objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

            [DllImport(ObjC)]
            private static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

            [DllImport(ObjC, EntryPoint = "objc_msgSend")]
            private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

            [DllImport(ObjC, EntryPoint = "objc_msgSend")]
            [return: MarshalAs(UnmanagedType.I1)]
            private static extern bool SendBool(IntPtr receiver, IntPtr selector);
        }
    }
}
