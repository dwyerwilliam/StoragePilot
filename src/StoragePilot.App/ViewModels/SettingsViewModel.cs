using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Safety;

namespace StoragePilot.App.ViewModels;

/// <summary>Settings page (SCR-09). Theme and exclusions only in Phase 5.</summary>
public sealed partial class SettingsViewModel : ObservableObject, INavigationAware
{
    private readonly SettingsService _settings;
    private readonly ThemeService _theme;
    private readonly DialogService _dialogs;
    private readonly ILogger _log;
    private bool _loading;

    public SettingsViewModel(SettingsService settings, ThemeService theme, DialogService dialogs, ILogger log)
    {
        _settings = settings;
        _theme = theme;
        _dialogs = dialogs;
        _log = log;

        ThemeOptions =
        [
            new ThemeOption(ThemeChoice.System, "Match Windows"),
            new ThemeOption(ThemeChoice.Light, "Light"),
            new ThemeOption(ThemeChoice.Dark, "Dark"),
        ];

        LoadFromSettings();
    }

    public IReadOnlyList<ThemeOption> ThemeOptions { get; }

    public ObservableCollection<string> Exclusions { get; } = new();

    [ObservableProperty] private ThemeOption? _selectedTheme;

    [ObservableProperty] private string _newExclusion = string.Empty;

    [ObservableProperty] private string? _selectedExclusion;

    [ObservableProperty] private string _message = string.Empty;

    public Task OnNavigatedToAsync()
    {
        LoadFromSettings();
        return Task.CompletedTask;
    }

    partial void OnSelectedThemeChanged(ThemeOption? value)
    {
        if (!_loading && value is not null)
        {
            Save();
        }
    }

    [RelayCommand]
    private void AddExclusion()
    {
        string text = NewExclusion.Trim();
        if (text.Length == 0)
        {
            return;
        }

        string path;
        try
        {
            path = PathUtil.Normalize(text);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Message = "Enter a full folder path, such as C:\\Data.";
            return;
        }

        if (Exclusions.Any(e => PathUtil.PathEquals(e, path)))
        {
            Message = "That folder is already excluded.";
            return;
        }

        Exclusions.Add(path);
        NewExclusion = string.Empty;
        Save();
    }

    [RelayCommand]
    private void RemoveExclusion()
    {
        if (SelectedExclusion is null)
        {
            return;
        }

        Exclusions.Remove(SelectedExclusion);
        SelectedExclusion = null;
        Save();
    }

    private void LoadFromSettings()
    {
        _loading = true;
        try
        {
            UserSettings current = _settings.Current;
            SelectedTheme = ThemeOptions.First(option => option.Value == current.Theme);

            Exclusions.Clear();
            foreach (string entry in current.Exclusions)
            {
                Exclusions.Add(entry);
            }
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Saves the settings and applies the theme at once.</summary>
    private void Save()
    {
        try
        {
            UserSettings updated = _settings.Current with
            {
                Theme = SelectedTheme?.Value ?? ThemeChoice.System,
                Exclusions = Exclusions.ToList(),
            };

            _settings.Save(updated);
            _theme.Apply(_settings.Current);
            Message = "Saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(ex, "Could not save settings");
            _dialogs.ShowError("Storage Pilot could not save your settings. Details are in the log file.");
        }
    }

    /// <summary>A theme choice and its label, as shown in the combo box.</summary>
    public sealed record ThemeOption(ThemeChoice Value, string Text);
}
