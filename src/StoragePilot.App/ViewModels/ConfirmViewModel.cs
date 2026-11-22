using CommunityToolkit.Mvvm.ComponentModel;
using StoragePilot.Core.Cleanup;
using StoragePilot.Core.Formatting;
using StoragePilot.Core.Rules;

namespace StoragePilot.App.ViewModels;

/// <summary>One titled list in the confirmation: Permanent, Recycle Bin, Administrator or Long-running (SCR-04).</summary>
public sealed record ConfirmGroup(string Title, IReadOnlyList<string> Lines);

/// <summary>The cleanup confirmation (TECHNICAL_SPEC 18.6, SCR-04). CanConfirm needs every acknowledgement and, for stale
/// profiles, the exact typed word.</summary>
public sealed partial class ConfirmViewModel : ObservableObject
{
    public const string TypedWord = "REMOVE";

    public ConfirmViewModel(CleanupPlan plan, IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(findings);

        var permanent = new List<string>();
        var recycleBin = new List<string>();
        var administrator = new List<string>();
        var longRunning = new List<string>();
        var acknowledgements = new List<Acknowledgement>();

        foreach (CleanupAction action in plan.Actions)
        {
            Finding? finding = findings.FirstOrDefault(candidate => candidate.Rule.Id == action.RuleId);
            string title = finding?.Rule.Title ?? action.RuleId;
            string line = $"{title} ({SizeFormatter.Format(finding?.EstimatedBytes ?? 0)})";

            if (action.DeleteMode == DeleteMode.RecycleBin)
            {
                recycleBin.Add(line);
            }
            else
            {
                permanent.Add(line);
            }

            if (action.Scope == RuleScope.Machine)
            {
                administrator.Add(title);
            }

            if (finding?.Rule.LongRunning == true)
            {
                longRunning.Add(title);
            }

            if (finding?.Rule.Safety == SafetyLevel.Advanced)
            {
                acknowledgements.Add(new Acknowledgement("I understand: " + finding.Rule.Consequence));
            }
        }

        var groups = new List<ConfirmGroup>();
        AddGroup(groups, "Permanent. This cannot be undone.", permanent);
        AddGroup(groups, "Moved to the Recycle Bin", recycleBin);
        AddGroup(groups, "Needs administrator", administrator);
        AddGroup(groups, "Long-running. This can take several minutes.", longRunning);
        Groups = groups;

        Acknowledgements = acknowledgements;
        foreach (Acknowledgement acknowledgement in acknowledgements)
        {
            acknowledgement.PropertyChanged += (_, _) => OnPropertyChanged(nameof(CanConfirm));
        }

        RequiresTypedConfirmation = plan.Actions.Any(action => action.ActionType == Core.Rules.ActionType.RemoveUserProfiles);
    }

    public IReadOnlyList<ConfirmGroup> Groups { get; }

    public IReadOnlyList<Acknowledgement> Acknowledgements { get; }

    public bool RequiresTypedConfirmation { get; }

    public string TypedPrompt => $"Type {TypedWord} to confirm removing these profiles.";

    [ObservableProperty] private string _typedText = string.Empty;

    public bool CanConfirm => Acknowledgements.All(acknowledgement => acknowledgement.IsChecked)
                              && (!RequiresTypedConfirmation || TypedText == TypedWord);

    partial void OnTypedTextChanged(string value) => OnPropertyChanged(nameof(CanConfirm));

    private static void AddGroup(List<ConfirmGroup> groups, string title, List<string> lines)
    {
        if (lines.Count > 0)
        {
            groups.Add(new ConfirmGroup(title, lines));
        }
    }

    /// <summary>An "I understand" checkbox for an Advanced finding.</summary>
    public sealed partial class Acknowledgement : ObservableObject
    {
        public Acknowledgement(string text)
        {
            Text = text;
        }

        public string Text { get; }

        [ObservableProperty] private bool _isChecked;
    }
}
