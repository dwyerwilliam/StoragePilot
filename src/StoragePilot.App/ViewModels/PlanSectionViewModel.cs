using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.ViewModels;

/// <summary>One section of the Plan page: Recommended, Review, Advanced, or Explains your space (§18.6).</summary>
public sealed partial class PlanSectionViewModel : ObservableObject
{
    private bool _isExpanded;

    public PlanSectionViewModel(string title, SafetyLevel level, string noteText, bool isExpanded)
    {
        Title = title;
        Level = level;
        NoteText = noteText;
        _isExpanded = isExpanded;
    }

    public string Title { get; }

    public SafetyLevel Level { get; }

    public string NoteText { get; }

    public ObservableCollection<FindingViewModel> Findings { get; } = new();

    public string TotalText => SizeFormatter.Format(Findings.Sum(finding => finding.Finding.EstimatedBytes));

    /// <summary>Raises TotalText after the findings change.</summary>
    public void RefreshTotal() => OnPropertyChanged(nameof(TotalText));

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }
}
