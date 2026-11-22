using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.ViewModels;

/// <summary>One row in the details list of a finding.</summary>
public sealed class FindingItemViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private bool _isSelected;

    public FindingItemViewModel(FindingItem item, Action onChanged)
    {
        Item = item;
        _onChanged = onChanged;
    }

    public FindingItem Item { get; }

    public string Name => Item.DisplayName;

    public string Folder => Path.GetDirectoryName(Item.Path) ?? Item.Path;

    public string SizeText => SizeFormatter.Format(Item.Bytes);

    public string ModifiedText => Item.LastWriteFileTime == 0
        ? string.Empty
        : DateTime.FromFileTimeUtc(Item.LastWriteFileTime).ToLocalTime().ToString("d", System.Globalization.CultureInfo.CurrentCulture);

    public string NoteText => Item.Note ?? string.Empty;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                _onChanged();
            }
        }
    }
}
