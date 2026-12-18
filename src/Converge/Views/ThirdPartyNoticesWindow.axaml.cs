using Avalonia;
using Avalonia.Controls;

namespace Converge.Views;

// About --> Third-party notices. The entries are in ThirdPartyNoticesViewModel.
public partial class ThirdPartyNoticesWindow : Window
{
    public ThirdPartyNoticesWindow()
    {
        InitializeComponent();
    }

    // A newly chosen notice starts at its top, not where the last one was scrolled to
    private void Entries_SelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        TextScroller.Offset = default(Vector);
}
