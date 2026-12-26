using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>
/// Starting approval policies following ITIL change enablement. Standard changes are pre-authorized, so they have no
/// policy. Normal changes are approved by the team doing the work, then by the change advisory board. Emergency
/// changes go to a smaller emergency board so they can move quickly. Administrators edit or replace these; the
/// <c>cab</c> and <c>ecab</c> groups have to exist before approval can be requested. <see cref="ApprovalPolicyUpgrades"/>
/// then moves the normal change's team stage, while unedited, to each team's approvers group; the seed stays as it
/// was so no migration rewrites a policy an administrator changed.
/// </summary>
internal static class ApprovalPolicySeed
{
    private static readonly DateTimeOffset Seeded = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

    public static readonly object[] Policies =
    [
        new
        {
            Id = new Guid("0194f3c0-0000-7000-8000-0000000000a1"),
            Key = "normal_change",
            Name = "Normal change",
            Description = (string?)"Assessed by the team doing the work, then authorized by the change advisory board.",
            CoreTypeKey = "change",
            ChangeType = (string?)"normal",
            IsActive = true,
            Revision = 1,
            Stages = new List<ApprovalStage>
            {
                new("team", "Team approval", ApproverSource.AssignmentGroup),
                new("cab", "Change advisory board", ApproverSource.Group, GroupKey: "cab"),
            },
            CreatedAt = Seeded,
            UpdatedAt = Seeded,
        },
        new
        {
            Id = new Guid("0194f3c0-0000-7000-8000-0000000000a2"),
            Key = "emergency_change",
            Name = "Emergency change",
            Description = (string?)"Authorized quickly by the emergency change advisory board.",
            CoreTypeKey = "change",
            ChangeType = (string?)"emergency",
            IsActive = true,
            Revision = 1,
            Stages = new List<ApprovalStage>
            {
                new("ecab", "Emergency change advisory board", ApproverSource.Group, GroupKey: "ecab"),
            },
            CreatedAt = Seeded,
            UpdatedAt = Seeded,
        },
    ];
}
