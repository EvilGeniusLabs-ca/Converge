using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Converge.Views;

public partial class PromptDialog : Window
{
    public string? Result { get; private set; }

    // "Remember this password" was ticked (shown only when offered)
    public bool Remember => RememberBox.IsChecked == true;

    private readonly bool _hideInput;

    // Parameterless constructor for the XAML previewer and runtime loader only.
    public PromptDialog() : this(string.Empty, string.Empty) { }

    public PromptDialog(string title, string prompt, string initialText = "", bool hideInput = false, bool offerRemember = false)
    {
        InitializeComponent();
        _hideInput = hideInput;
        RememberBox.IsVisible = offerRemember;
        DataContext = this;
        Title = title;
        PromptText = prompt;
        InputBox.Text = initialText;
        if (hideInput)
            InputBox.PasswordChar = '●';
        Opened += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    private string _promptText = string.Empty;
    public string PromptText
    {
        get => _promptText;
        set
        {
            _promptText = value;
            PromptTextBlock.Text = value;
        }
    }


    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        // A password is taken exactly as typed: spaces at either end are part of it
        var input = _hideInput ? InputBox.Text : InputBox.Text?.Trim();
        if (!string.IsNullOrEmpty(input))
        {
            Result = input;
            Close(true);
        }
    }
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
