using System.Windows;
using System.Windows.Input;

namespace TableForge;

/// <summary>The review before a Fantasy Grounds Unity module is saved (see <see cref="ViewModels.FguExportReviewViewModel"/>): true means Save Module…</summary>
public partial class FguExportReviewWindow : Window
{
    public FguExportReviewWindow() => InitializeComponent();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        // A setting still being typed is applied first, so the module saved is the one the review shows.
        if (FocusManager.GetFocusedElement(this) is System.Windows.Controls.TextBox box)
            box.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        if (DataContext is not ViewModels.FguExportReviewViewModel { CanConfirmSave: true }) return;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
