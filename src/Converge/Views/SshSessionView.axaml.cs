using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Interactivity;
using Converge.Sessions;

namespace Converge.Views;

// Shows an SSH session's terminal. Visual behaviour only: attach the session's
// screen (TerminalModels), show it in the session's font and size, and turn the
// copy, paste, and text-size keys into actions.
public partial class SshSessionView : UserControl
{
    // The fixed-width fonts tried in turn when the connection names none
    public const string DefaultFonts = "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace";

    private SshSession? _session;

    public SshSessionView()
    {
        InitializeComponent();
        TerminalView.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => Attach(DataContext as SshSession);
        AttachedToVisualTree += (_, _) => TerminalView.Focus();
        DetachedFromVisualTree += (_, _) => Attach(null);
    }

    private void Attach(SshSession? session)
    {
        if (ReferenceEquals(session, _session))
            return;
        if (_session is not null)
            _session.PropertyChanged -= OnSessionChanged;
        _session = session;
        if (session is null)
            return;
        TerminalView.Model = TerminalModels.For(session);
        session.PropertyChanged += OnSessionChanged;
        ApplyFont();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Session.Appearance))
            ApplyFont();
    }

    // The terminal measures the new font, works out its rows and columns again,
    // and the session tells the server (TerminalModels)
    private void ApplyFont()
    {
        if (_session is null)
            return;
        var appearance = _session.Appearance;
        TerminalView.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(appearance.TerminalFont) ? DefaultFonts : appearance.TerminalFont);
        TerminalView.FontSize = appearance.TerminalFontSize;
    }

    // Every common convention works (Richard, 2026-09-30); rebinding them is for a
    // later version. Paste: Shift+Insert, Ctrl+Shift+V, Ctrl+V, and Cmd+V on macOS.
    // Copy: Ctrl+Shift+C, Cmd+C on macOS, and Ctrl+C when text is selected - with
    // nothing selected, Ctrl+C goes to the server as usual (interrupt).
    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // The control clears its selection on every key press, a bare modifier
        // included, so pressing Ctrl to start Ctrl+C lost the selection before C
        // arrived. A modifier on its own sends nothing, so keep it from the control.
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin)
        {
            e.Handled = true;
            return;
        }

        var mods = e.KeyModifiers;
        var ctrl = mods == KeyModifiers.Control;
        var ctrlShift = mods == (KeyModifiers.Control | KeyModifiers.Shift);
        var cmd = OperatingSystem.IsMacOS() && mods == KeyModifiers.Meta;

        // Text size: Ctrl+plus and Ctrl+minus (Cmd on macOS), the main keys or the
        // number pad; plus is the = key, with or without Shift
        var zoomMods = mods is KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift)
                       || (OperatingSystem.IsMacOS() && mods is KeyModifiers.Meta or (KeyModifiers.Meta | KeyModifiers.Shift));
        if (zoomMods && _session is not null && e.Key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract)
        {
            e.Handled = true;
            await _session.ChangeFontSizeAsync(e.Key is Key.OemPlus or Key.Add ? 1 : -1);
            return;
        }

        var paste = (e.Key == Key.Insert && mods == KeyModifiers.Shift)
                    || (e.Key == Key.V && (ctrl || ctrlShift || cmd));
        var copy = e.Key == Key.C && (ctrlShift || cmd || (ctrl && TerminalView.HasSelection));

        if (paste)
        {
            e.Handled = true;
            await TerminalView.PasteFromClipboardAsync();
        }
        else if (copy)
        {
            e.Handled = true;
            if (TerminalView.HasSelection)
                await TerminalView.CopySelectionAsync();
        }
    }
}
