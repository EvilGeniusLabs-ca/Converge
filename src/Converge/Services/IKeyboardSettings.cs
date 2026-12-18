using System;
using Converge.Data;

namespace Converge.Services
{
    // Keyboard settings kept in converge.config: what a Mac's Command key is on a
    // remote desktop (CommandKeyMap), and whether to say when system keys cannot be
    // taken (SystemKeys)
    public interface IKeyboardSettings
    {
        CommandKey CommandKey { get; }

        // Takes effect at once and is remembered in converge.config
        void SetCommandKey(CommandKey key);

        bool ShowSystemKeysNotice { get; }

        // Remembered in converge.config
        void SetShowSystemKeysNotice(bool show);

        // At most once a run, on the UI thread: system keys cannot be taken for a
        // remote desktop (macOS: no Accessibility permission; Linux: another program
        // holds the keyboard). The text says why and what to do.
        event Action<string>? SystemKeysUnavailable;
    }
}
