using System.Windows;
using StoragePilot.App.ViewModels;
using StoragePilot.App.Views;

namespace StoragePilot.App.Services;

/// <summary>Modal message boxes owned by the main window (§18.4.1).</summary>
public sealed class DialogService
{
    public void ShowError(string message)
    {
        Show(message, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public void ShowInfo(string message)
    {
        Show(message, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>OK/Cancel question. Returns true on OK.</summary>
    public bool Confirm(string title, string message)
    {
        return ShowWithTitle(message, title, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
    }

    /// <summary>The cleanup confirmation (SCR-04). Returns true when the user confirms.</summary>
    public bool ShowConfirmCleanup(ConfirmViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        var dialog = new ConfirmDialog
        {
            Owner = Application.Current?.MainWindow,
            DataContext = viewModel,
        };
        return dialog.ShowDialog() == true;
    }

    /// <summary>Save-file dialog owned by the main window (21.2). Returns the chosen path, or null when cancelled.</summary>
    public string? AskSavePath(string defaultFileName, string filter)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = defaultFileName,
            Filter = filter,
            AddExtension = true,
            OverwritePrompt = true,
        };
        bool? accepted = dialog.ShowDialog(Application.Current?.MainWindow);
        return accepted == true ? dialog.FileName : null;
    }

    /// <summary>Folder picker owned by the main window (§18.4.1). Returns the chosen folder, or null when cancelled.</summary>
    public string? AskFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose a folder to exclude",
            Multiselect = false,
        };
        bool? accepted = dialog.ShowDialog(Application.Current?.MainWindow);
        return accepted == true ? dialog.FolderName : null;
    }

    private static void Show(string message, MessageBoxButton buttons, MessageBoxImage icon)
    {
        ShowWithTitle(message, "Storage Pilot", buttons, icon);
    }

    private static MessageBoxResult ShowWithTitle(string message, string title, MessageBoxButton buttons, MessageBoxImage icon)
    {
        Window? owner = Application.Current?.MainWindow;
        return owner is null
            ? MessageBox.Show(message, title, buttons, icon)
            : MessageBox.Show(owner, message, title, buttons, icon);
    }
}
