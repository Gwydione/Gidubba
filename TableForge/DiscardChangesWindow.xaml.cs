using System.Windows;

namespace TableForge;

public partial class DiscardChangesWindow : Window
{
    public DiscardChangesWindow() => InitializeComponent();

    private void Discard_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
