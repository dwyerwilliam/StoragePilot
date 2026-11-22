using System.Windows;

namespace StoragePilot.App.Views;

/// <summary>Cleanup confirmation (SCR-04). Bindings live in ConfirmDialog.xaml and ConfirmViewModel.</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog()
    {
        InitializeComponent();
    }

    /// <summary>Closes the dialog with OK. The button is enabled only when CanConfirm is true.</summary>
    private void OnCleanClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
