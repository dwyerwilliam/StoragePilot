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
    private bool _suppressItemEvents;
    private ObservableCollection<FindingItemViewModel> _items;

    public FindingViewModel(Finding finding, PolicySettings policy, Action<FindingViewModel> onRetry,
                            Action<FindingViewModel> onDetails, Action onSelectionChanged)
    {
        Finding = finding;
        _policy = policy;
        _onRetry = onRetry;
        _onDetails = onDetails;
        _onSelectionChanged = onSelectionChanged;
        _isSelected = finding.DefaultSelected;
        _items = BuildItems(finding.Items, finding.DefaultSelected);
        RetryCommand = new RelayCommand(() => _onRetry(this));
        DetailsCommand = new RelayCommand(() => _onDetails(this));
    }

    public Finding Finding { get; private set; }

    public IRelayCommand RetryCommand { get; }

    public IRelayCommand DetailsCommand { get; }

    /// <summary>The per-item rules (§13.3). Their row checkbox and item checkboxes are one selection.</summary>
    public bool IsPerItem => Finding.Rule.Action.ItemSelection == ItemSelection.PerItem;

    /// <summary>Available or NeedsAdmin (with elevation allowed), never InfoOnly, never report-only (§18.6).</summary>
    public bool IsSelectable =>
        !_policy.ReportOnly
        && Finding.Rule.Safety != SafetyLevel.InfoOnly
        && (Finding.Status == FindingStatus.Available
            || (Finding.Status == FindingStatus.NeedsAdmin && !_policy.DisableElevation));

    /// <summary>Item checkboxes in the details panel are enabled only for selectable per-item findings (§18.6).</summary>
    public bool CanSelectItems => IsPerItem && IsSelectable;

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

    /// <summary>"Size unknown" when unknown, "about" when approximate (§18.6).
    /// A partly selected per-item row shows "{selected} of {total}".</summary>
    public string SizeText
    {
        get
        {
            if (Finding.Confidence == SizeConfidence.Unknown)
            {
                return "Size unknown";
            }

            string prefix = Finding.Confidence == SizeConfidence.Approximate ? "about " : string.Empty;
            if (IsPartlySelected)
            {
                return prefix + SizeFormatter.Format(SelectedBytes) + " of " + SizeFormatter.Format(Finding.EstimatedBytes);
            }

            return prefix + SizeFormatter.Format(Finding.EstimatedBytes);
        }
    }

    /// <summary>SizeText in words for screen readers (§18.8 Phase 10 pass).</summary>
    public string SizeSpeechText
    {
        get
        {
            if (Finding.Confidence == SizeConfidence.Unknown)
            {
                return "Size unknown";
            }

            string prefix = Finding.Confidence == SizeConfidence.Approximate ? "about " : string.Empty;
            if (IsPartlySelected)
            {
                return prefix + SizeFormatter.FormatForSpeech(SelectedBytes) + " of " + SizeFormatter.FormatForSpeech(Finding.EstimatedBytes);
            }

            return prefix + SizeFormatter.FormatForSpeech(Finding.EstimatedBytes);
        }
    }

    /// <summary>"{total} items", or "{selected} of {total} items" while a per-item row is partly selected.</summary>
    public string ItemCountText
    {
        get
        {
            if (IsPartlySelected)
            {
                return $"{SelectedItemCount:N0} of {_items.Count:N0} items";
            }

            return Finding.ItemCount == 0 ? string.Empty : $"{Finding.ItemCount:N0} items";
        }
    }

    /// <summary>
    /// Row checkbox state (§18.6). Per-item rows: true = every item selected, false = none, null = some.
    /// Bulk rows: true or false only. Setting it selects all items for true or null and clears all for false.
    /// </summary>
    public bool? CheckState
    {
        get
        {
            if (!IsPerItem)
            {
                return _isSelected;
            }

            int selected = SelectedItemCount;
            if (selected == 0)
            {
                return false;
            }

            return selected == _items.Count ? true : null;
        }
        set
        {
            // WPF's ToggleButton turns a click on a partly checked box into false (OnToggle: null -> false). The user chose
            // "a click on a partly checked row selects every item", so any write while partly selected selects all;
            // the next click (from checked) clears all.
            bool select = value != false || (IsPerItem && IsPartlySelected);
            if (!IsSelectable)
            {
                OnPropertyChanged(nameof(CheckState));
                OnPropertyChanged(nameof(IsSelected));
                return;
            }

            if (!IsPerItem)
            {
                if (_isSelected == select)
                {
                    OnPropertyChanged(nameof(CheckState));
                    return;
                }

                _isSelected = select;
                RaiseSelectionChanged();
                return;
            }

            // Change every item first, with item events suppressed, then notify once (avoids an event storm).
            bool changed = false;
            _suppressItemEvents = true;
            try
            {
                foreach (FindingItemViewModel item in _items)
                {
                    if (item.IsSelected != select)
                    {
                        item.IsSelected = select;
                        changed = true;
                    }
                }
            }
            finally
            {
                _suppressItemEvents = false;
            }

            if (!changed)
            {
                OnPropertyChanged(nameof(CheckState));
                return;
            }

            RaiseSelectionChanged();
        }
    }

    /// <summary>Selection for the header totals and CleanCommand: any item selected for per-item rules.</summary>
    public bool IsSelected => IsPerItem ? _items.Any(item => item.IsSelected) : _isSelected;

    /// <summary>The items for the details panel. Always created with the finding (§18.6).</summary>
    public ObservableCollection<FindingItemViewModel> Items => _items;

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
                return _items.Where(item => item.IsSelected).Sum(item => item.Item.Bytes);
            }

            return _isSelected ? Finding.EstimatedBytes : 0;
        }
    }

    public bool HasUnknownSelected => Finding.Confidence == SizeConfidence.Unknown && IsSelected;

    private int SelectedItemCount => _items.Count(item => item.IsSelected);

    /// <summary>True when a per-item row has some, but not all, of its items selected.</summary>
    private bool IsPartlySelected
    {
        get
        {
            if (!IsPerItem)
            {
                return false;
            }

            int selected = SelectedItemCount;
            return selected > 0 && selected < _items.Count;
        }
    }

    /// <summary>Replaces the finding after a retry and refreshes every displayed value.</summary>
    public void UpdateFinding(Finding finding)
    {
        bool itemsChanged = !ReferenceEquals(finding.Items, Finding.Items);
        Finding = finding;
        if (itemsChanged)
        {
            _items = BuildItems(finding.Items, finding.DefaultSelected);
        }

        OnPropertyChanged(string.Empty);
        _onSelectionChanged();
    }

    /// <summary>Creates the item rows. Each starts with the finding's DefaultSelected, without raising header updates.</summary>
    private ObservableCollection<FindingItemViewModel> BuildItems(IReadOnlyList<FindingItem> items, bool defaultSelected)
    {
        _suppressItemEvents = true;
        try
        {
            var rows = new ObservableCollection<FindingItemViewModel>(
                items.Select(item => new FindingItemViewModel(item, ItemSelectionChanged)));
            foreach (FindingItemViewModel row in rows)
            {
                row.IsSelected = defaultSelected;
            }

            return rows;
        }
        finally
        {
            _suppressItemEvents = false;
        }
    }

    private void ItemSelectionChanged()
    {
        if (_suppressItemEvents)
        {
            return;
        }

        RaiseSelectionChanged();
    }

    private void RaiseSelectionChanged()
    {
        OnPropertyChanged(nameof(CheckState));
        OnPropertyChanged(nameof(IsSelected));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(SizeSpeechText));
        OnPropertyChanged(nameof(ItemCountText));
        _onSelectionChanged();
    }
}
