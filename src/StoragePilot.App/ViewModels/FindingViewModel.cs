using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Policy;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.ViewModels;

/// <summary>One finding row on the Plan page (§18.6, SCR-03).</summary>
public sealed class FindingViewModel : ObservableObject
{
    private readonly PolicySettings _policy;
    private readonly Action<FindingViewModel> _onRetry;
    private readonly Action<FindingViewModel> _onDetails;
    private readonly Action _onSelectionChanged;
    private bool _isSelected;
    private ObservableCollection<FindingItemViewModel>? _items;

    public FindingViewModel(Finding finding, PolicySettings policy, Action<FindingViewModel> onRetry,
                            Action<FindingViewModel> onDetails, Action onSelectionChanged)
    {
        Finding = finding;
        _policy = policy;
        _onRetry = onRetry;
        _onDetails = onDetails;
        _onSelectionChanged = onSelectionChanged;
        _isSelected = finding.DefaultSelected;
        RetryCommand = new RelayCommand(() => _onRetry(this));
        DetailsCommand = new RelayCommand(() => _onDetails(this));
    }

    public Finding Finding { get; private set; }

    public IRelayCommand RetryCommand { get; }

    public IRelayCommand DetailsCommand { get; }

    /// <summary>The per-item rules (§13.3). Their row checkbox is read-only; items are selected in the details panel.</summary>
    public bool IsPerItem => Finding.Rule.Action.ItemSelection == ItemSelection.PerItem;

    /// <summary>Available or NeedsAdmin (with elevation allowed), never InfoOnly, never report-only (§18.6).</summary>
    public bool IsSelectable =>
        !_policy.ReportOnly
        && Finding.Rule.Safety != SafetyLevel.InfoOnly
        && (Finding.Status == FindingStatus.Available
            || (Finding.Status == FindingStatus.NeedsAdmin && !_policy.DisableElevation));

    public bool MovesToRecycleBin => Finding.Rule.Action.DeleteMode == DeleteMode.RecycleBin;

    public string Title => Finding.Rule.Title;

    public string Summary => Finding.Rule.Summary;

    public string SafetyText => Finding.Rule.Safety switch
    {
        SafetyLevel.Safe => "Safe",
        SafetyLevel.Review => "Review",
        SafetyLevel.Advanced => "Advanced",
        _ => "For information",
    };

    public string? BlockReason => Finding.BlockReason;

    public bool CanRetry => Finding.Status == FindingStatus.Blocked;

    /// <summary>What happens to the items, from the action and delete mode (§18.6 details panel).</summary>
    public string HowCleanedText => Finding.Rule.Action.Type switch
    {
        ActionType.InfoOnly => "Nothing is changed. This is for information only.",
        ActionType.EmptyRecycleBin => "The Recycle Bin is emptied.",
        _ when MovesToRecycleBin => "Moved to the Recycle Bin. You can restore them until the Recycle Bin is emptied.",
        _ => "Deleted permanently. This cannot be undone.",
    };

    /// <summary>Chips in the order of §18.6: administrator, IT-managed, blocked, Recycle Bin.</summary>
    public IReadOnlyList<string> Chips
    {
        get
        {
            var chips = new List<string>();
            if (Finding.Status == FindingStatus.NeedsAdmin)
            {
                chips.Add("Needs administrator");
            }

            if (!string.IsNullOrEmpty(Finding.Rule.OwnedBy))
            {
                chips.Add("IT-managed: " + Finding.Rule.OwnedBy);
            }

            if (Finding.Status == FindingStatus.Blocked)
            {
                chips.Add("Blocked");
            }

            if (MovesToRecycleBin)
            {
                chips.Add("Moves to Recycle Bin");
            }

            return chips;
        }
    }

    /// <summary>"Size unknown" when unknown, "about" when approximate (§18.6).</summary>
    public string SizeText => Finding.Confidence switch
    {
        SizeConfidence.Unknown => "Size unknown",
        SizeConfidence.Approximate => "about " + SizeFormatter.Format(Finding.EstimatedBytes),
        _ => SizeFormatter.Format(Finding.EstimatedBytes),
    };

    public string ItemCountText => Finding.ItemCount == 0 ? string.Empty : $"{Finding.ItemCount:N0} items";

    /// <summary>Selection for the header totals. Per-item rules are selected through their items.</summary>
    public bool IsSelected
    {
        get => IsPerItem ? _items is not null && _items.Any(item => item.IsSelected) : _isSelected;
        set
        {
            if (IsPerItem)
            {
                if (!value && _items is not null)
                {
                    foreach (FindingItemViewModel item in _items)
                    {
                        item.IsSelected = false;
                    }
                }

                OnPropertyChanged(nameof(IsSelected));
                _onSelectionChanged();
                return;
            }

            if (!IsSelectable || _isSelected == value)
            {
                OnPropertyChanged(nameof(IsSelected));
                return;
            }

            _isSelected = value;
            OnPropertyChanged(nameof(IsSelected));
            _onSelectionChanged();
        }
    }

    /// <summary>Items for the details panel. Created the first time they are needed.</summary>
    public ObservableCollection<FindingItemViewModel> Items
    {
        get
        {
            if (_items is null)
            {
                _items = new ObservableCollection<FindingItemViewModel>(
                    Finding.Items.Select(item => new FindingItemViewModel(item, ItemSelectionChanged)));
            }

            return _items;
        }
    }

    public long SelectedBytes
    {
        get
        {
            if (!IsSelectable)
            {
                return 0;
            }

            if (IsPerItem)
            {
                return _items is null ? 0 : _items.Where(item => item.IsSelected).Sum(item => item.Item.Bytes);
            }

            return _isSelected ? Finding.EstimatedBytes : 0;
        }
    }

    public bool HasUnknownSelected => Finding.Confidence == SizeConfidence.Unknown && IsSelected;

    /// <summary>Replaces the finding after a retry and refreshes every displayed value.</summary>
    public void UpdateFinding(Finding finding)
    {
        Finding = finding;
        OnPropertyChanged(string.Empty);
        _onSelectionChanged();
    }

    private void ItemSelectionChanged()
    {
        OnPropertyChanged(nameof(IsSelected));
        _onSelectionChanged();
    }
}
