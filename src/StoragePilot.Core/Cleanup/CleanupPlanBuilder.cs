using StoragePilot.Core.Platform;
using StoragePilot.Core.Rules;

namespace StoragePilot.Core.Cleanup;

/// <summary>Turns the user's selection into a plan (TECHNICAL_SPEC 15.1). Static and pure: it reads nothing from disk.</summary>
public static class CleanupPlanBuilder
{
    public static CleanupPlan Build(
        IEnumerable<(Finding Finding, IReadOnlyList<FindingItem>? SelectedItems)> selections,
        EnvironmentInfo environment, DeleteMode personalFilesMode, IReadOnlyList<string> userExclusions)
    {
        ArgumentNullException.ThrowIfNull(selections);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(userExclusions);

        var actions = new List<CleanupAction>();
        foreach ((Finding finding, IReadOnlyList<FindingItem>? selectedItems) in selections)
        {
            if (finding.Status is not (FindingStatus.Available or FindingStatus.NeedsAdmin))
            {
                continue;
            }

            RuleDefinition rule = finding.Rule;
            if (rule.Action.Type == ActionType.InfoOnly || rule.Safety == SafetyLevel.InfoOnly)
            {
                continue;
            }

            IReadOnlyList<ApprovedItem>? approved = null;
            if (rule.Action.ItemSelection == ItemSelection.PerItem)
            {
                if (selectedItems is null || selectedItems.Count == 0)
                {
                    continue;
                }

                approved = selectedItems
                    .Select(item => new ApprovedItem(item.Kind, item.Path, item.Bytes, item.LogicalBytes, item.LastWriteFileTime, item.ExternalId))
                    .ToList();
            }

            // The only allowed change from the catalog: personal files go permanently when the user chose that (18.6.1).
            DeleteMode deleteMode = rule.Action.DeleteMode;
            if (rule.Action.Type == ActionType.RecycleItems && personalFilesMode == DeleteMode.Permanent)
            {
                deleteMode = DeleteMode.Permanent;
            }

            actions.Add(new CleanupAction
            {
                RuleId = rule.Id,
                ActionType = rule.Action.Type,
                Scope = rule.Scope,
                DeleteMode = deleteMode,
                ProfileSids = finding.Profiles.Select(profile => profile.Sid).ToList(),
                ApprovedItems = approved,
            });
        }

        return new CleanupPlan
        {
            PlanId = Guid.NewGuid(),
            CreatedUtc = DateTime.UtcNow,
            CreatedBySid = environment.ProcessUserSid,
            TargetUserSid = environment.TargetUserProfile?.Sid ?? environment.ProcessUserSid,
            Actions = actions,
            UserExclusions = userExclusions.ToList(),
        };
    }
}
