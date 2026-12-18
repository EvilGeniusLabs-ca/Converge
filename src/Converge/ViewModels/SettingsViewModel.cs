using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Converge.Data;

namespace Converge.ViewModels;

// Converge's own settings, for the base system (appearance.md: The Settings window).
// Appearance stays with each connection; persistence is not a setting.
public sealed record AppSettings(LogDetail LogLevel, int LogDaysKept, CommandKey CommandKey = CommandKey.WindowsKey, bool ShowSystemKeysNotice = true);

// The Settings window. Finishes with the settings chosen, or null on Cancel; the
// main window's view model applies them (MainWindowViewModel.OpenSettings).
public partial class SettingsViewModel : ObservableObject, IDialogViewModel<AppSettings?>
{
    public event Action<AppSettings?>? CloseRequested;

    public SettingsViewModel(AppSettings current)
    {
        _selectedLogLevel = LogLevels.First(l => Equals(l.Value, current.LogLevel));
        _logDaysKept = current.LogDaysKept;
        _selectedCommandKey = CommandKeys.First(k => Equals(k.Value, current.CommandKey));
        _showSystemKeysNotice = current.ShowSystemKeysNotice;
    }

    // The keyboard section: system keys are taken with a permission or a grab
    // that can be refused only on macOS and Linux; the Command key only on a Mac
    public bool ShowKeyboard { get; init; } = OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();
    public bool ShowCommandKey { get; init; } = OperatingSystem.IsMacOS();

    // The notice's "Don't show this again", reversed here
    [ObservableProperty]
    private bool _showSystemKeysNotice;

    // What the Mac's Command key is on a remote desktop that is not a Mac
    public IReadOnlyList<Choice> CommandKeys { get; } =
    [
        new("Windows key - the key in its place on a PC keyboard", CommandKey.WindowsKey),
        new("Ctrl - Cmd+C copies and Cmd+V pastes, as in Microsoft's Mac client", CommandKey.Control),
    ];

    [ObservableProperty]
    private Choice _selectedCommandKey;

    // Each level with what it writes, as the Help menu said them
    public IReadOnlyList<Choice> LogLevels { get; } =
    [
        new("Info - starts, connections by name, failures, and crashes", LogDetail.Info),
        new("Detailed - adds where each connection goes and what it agrees with the server", LogDetail.Detailed),
        new("Debug - everything, keys and traffic included; fills the log quickly", LogDetail.Debug),
        new("Off - nothing at all, crashes included; asks whether to delete the logs", LogDetail.Off),
    ];

    [ObservableProperty]
    private Choice _selectedLogLevel;

    // 0 keeps them forever
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DaysKeptMeaning))]
    private int _logDaysKept;

    public string DaysKeptMeaning => LogDaysKept == 0 ? "Logs are kept forever." : $"Logs older than {LogDaysKept} days are deleted.";

    [RelayCommand]
    private void Save() =>
        CloseRequested?.Invoke(new AppSettings((LogDetail)SelectedLogLevel.Value!, Math.Max(0, LogDaysKept), (CommandKey)SelectedCommandKey.Value!, ShowSystemKeysNotice));

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(null);
}
