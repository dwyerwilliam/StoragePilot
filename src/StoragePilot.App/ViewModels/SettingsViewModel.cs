using System.IO;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using StoragePilot.App.Services;
using StoragePilot.Core.Rules;
using StoragePilot.Core.Safety;

namespace StoragePilot.App.ViewModels;

/// <summary>Settings page (SCR-09). Theme, exclusions, minimum ages, large-file threshold and personal-files mode.</summary>
public sealed partial class SettingsViewModel : ObservableObject, INavigationAware
{
    private readonly SettingsService _settings;
    private readonly ThemeService _theme;
    private readonly DialogService _dialogs;
    private readonly ILogger _log;
    private readonly RuleCatalog _catalog;
    private bool _loading;

    public SettingsViewModel(SettingsService settings, ThemeService theme, DialogService dialogs, RuleCatalog catalog, ILogger log)
    {
        _settings = settings;
        _theme = theme;
        _dialogs = dialogs;
        _catalog = catalog;
        _log = log;

        ThemeOptions =
        [
            new ThemeOption(ThemeChoice.System, "Match Windows"),
            new ThemeOption(ThemeChoice.Light, "Light"),
            new ThemeOption(ThemeChoice.Dark, "Dark"),
        ];

        PersonalFilesOptions =
        [
            new PersonalFilesOption(DeleteMode.RecycleBin, "Move to the Recycle Bin (recommended)"),
            new PersonalFilesOption(DeleteMode.Permanent, "Delete permanently"),
        ];

        LargeFileOptions =
        [
            new SizeOption(100L << 20, "100 MB"),
            new SizeOption(500L << 20, "500 MB"),
            new SizeOption(1L << 30, "1 GB"),
            new SizeOption(5L << 30, "5 GB"),
            new SizeOption(10L << 30, "10 GB"),
        ];

        AgeRows =
        [
            CreateAgeRow("user.temp", "Temporary files, older than (days)"),
            CreateAgeRow("user.downloads-installers", "Downloaded installers, older than (days)"),
            CreateAgeRow("user.old-outlook-ost", "Old Outlook offline files, older than (days)"),
            CreateAgeRow("user.onedrive-free-up-space", "OneDrive files not changed for (days)"),
        ];

        LoadFromSettings();
    }

    public IReadOnlyList<ThemeOption> ThemeOptions { get; }

    public IReadOnlyList<PersonalFilesOption> PersonalFilesOptions { get; }

    public IReadOnlyList<SizeOption> LargeFileOptions { get; }

    /// <summary>Minimum-age rows. A value can only be raised above the catalog minimum (§18.6.1).</summary>
    public IReadOnlyList<AgeLimitRow> AgeRows { get; }

    [ObservableProperty] private PersonalFilesOption? _selectedPersonalFiles;

    [ObservableProperty] private SizeOption? _selectedLargeFile;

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
            SelectedPersonalFiles = PersonalFilesOptions.First(option => option.Value == current.PersonalFilesMode);
            SelectedLargeFile = LargeFileOptions
                .OrderBy(option => Math.Abs(option.Bytes - current.LargeFileThresholdBytes))
                .First();

            foreach (AgeLimitRow row in AgeRows)
            {
                row.Text = EffectiveDays(row.RuleId, current).ToString(CultureInfo.InvariantCulture);
            }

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
                PersonalFilesMode = SelectedPersonalFiles?.Value ?? DeleteMode.RecycleBin,
                LargeFileThresholdBytes = SelectedLargeFile?.Bytes ?? _settings.Current.LargeFileThresholdBytes,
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

    partial void OnSelectedLargeFileChanged(SizeOption? value)
    {
        if (!_loading && value is not null)
        {
            Save();
        }
    }

    partial void OnSelectedPersonalFilesChanged(PersonalFilesOption? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        if (value.Value == DeleteMode.Permanent && !_dialogs.Confirm(
                "Delete permanently?",
                "Files that Storage Pilot would move to the Recycle Bin, such as downloaded installers and large files, " +
                "would be deleted for good. Continue?"))
        {
            _loading = true;
            try
            {
                SelectedPersonalFiles = PersonalFilesOptions.First(option => option.Value == _settings.Current.PersonalFilesMode);
            }
            finally
            {
                _loading = false;
            }

            return;
        }

        Save();
    }

    [RelayCommand]
    private void SaveAgeLimits()
    {
        UserSettings current = _settings.Current;
        var overrides = new Dictionary<string, int>(current.MinAgeOverrides);
        foreach (AgeLimitRow row in AgeRows)
        {
            if (!int.TryParse(row.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int days)
                || days < row.MinimumDays)
            {
                Message = $"{row.Label} Enter a whole number, at least {row.MinimumDays}.";
                return;
            }

            if (days > row.MinimumDays)
            {
                overrides[row.RuleId] = days;
            }
            else
            {
                overrides.Remove(row.RuleId);
            }
        }

        try
        {
            _settings.Save(current with { MinAgeOverrides = overrides });
            Message = "Saved.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(ex, "Could not save age limits");
            _dialogs.ShowError("Storage Pilot could not save your settings. Details are in the log file.");
        }
    }

    private AgeLimitRow CreateAgeRow(string ruleId, string label)
    {
        RuleDefinition rule = _catalog.Find(ruleId)
            ?? throw new InvalidOperationException($"The catalog has no rule {ruleId}.");
        int minimum = rule.Id == "user.onedrive-free-up-space"
            ? int.Parse(rule.Action.Parameters["minDaysSinceWrite"], CultureInfo.InvariantCulture)
            : rule.Targets.Max(target => target.MinAgeDays);
        return new AgeLimitRow(ruleId, label, minimum);
    }

    private int EffectiveDays(string ruleId, UserSettings current)
    {
        AgeLimitRow row = AgeRows.First(r => r.RuleId == ruleId);
        return current.MinAgeOverrides.TryGetValue(ruleId, out int days) ? Math.Max(days, row.MinimumDays) : row.MinimumDays;
    }

    /// <summary>A theme choice and its label, as shown in the combo box.</summary>
    public sealed record ThemeOption(ThemeChoice Value, string Text);

    /// <summary>A personal-files mode and its label.</summary>
    public sealed record PersonalFilesOption(DeleteMode Value, string Text);

    /// <summary>A large-file threshold and its label.</summary>
    public sealed record SizeOption(long Bytes, string Text);

    /// <summary>One minimum-age field. Text is what the user typed. MinimumDays is the catalog value, which cannot be lowered.</summary>
    public sealed class AgeLimitRow : ObservableObject
    {
        private string _text = string.Empty;

        public AgeLimitRow(string ruleId, string label, int minimumDays)
        {
            RuleId = ruleId;
            Label = label;
            MinimumDays = minimumDays;
        }

        public string RuleId { get; }

        public string Label { get; }

        public int MinimumDays { get; }

        public string Text
        {
            get => _text;
            set => SetProperty(ref _text, value);
        }
    }
}
