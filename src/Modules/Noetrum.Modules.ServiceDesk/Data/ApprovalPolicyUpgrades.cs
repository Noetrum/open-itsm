using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>
/// Moves seeded approval policies nobody has edited to the current defaults. Changing the seed itself would need a
/// migration that overwrites the policy even after an administrator edited it, so this checks first.
/// </summary>
internal sealed partial class ApprovalPolicyUpgrades(ServiceDeskDbContext db, ILogger<ApprovalPolicyUpgrades> logger) : IStartupSeed
{
    internal static readonly Guid NormalChangeId = new("0194f3c0-0000-7000-8000-0000000000a1");

    /// <summary>The normal change policy's stages as first seeded.</summary>
    internal static readonly ApprovalStage[] OriginalNormalStages =
    [
        new("team", "Team approval", ApproverSource.AssignmentGroup),
        new("cab", "Change advisory board", ApproverSource.Group, GroupKey: "cab"),
    ];

    /// <summary>Team approval by the team's approvers group rather than any team member (least privilege).</summary>
    internal static readonly ApprovalStage[] CurrentNormalStages =
    [
        new("team", "Team approval", ApproverSource.TeamApprovers, ApproverGroupSuffix: ApprovalStage.DefaultApproverGroupSuffix),
        new("cab", "Change advisory board", ApproverSource.Group, GroupKey: "cab"),
    ];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var policy = await db.ApprovalPolicies.SingleOrDefaultAsync(p => p.Id == NormalChangeId, cancellationToken);
        if (policy is null || policy.Revision != 1 || !policy.Stages.SequenceEqual(OriginalNormalStages))
        {
            return;
        }

        // Not an edit: approvals already given under the policy stay valid, so the revision stays.
        policy.Stages = [.. CurrentNormalStages];
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another instance upgraded it, or an administrator saved it, a moment ago; either way it's not ours to change.
            db.ChangeTracker.Clear();
            LogUpgradeRaced(logger, policy.Key);
            return;
        }

        LogUpgraded(logger, policy.Key, ApprovalStage.DefaultApproverGroupSuffix);
    }

    [LoggerMessage(EventId = 4340, Level = LogLevel.Information, Message = "Seeded approval policy {PolicyKey} now takes team approval from each team's '{Suffix}' group")]
    private static partial void LogUpgraded(ILogger logger, string policyKey, string suffix);

    [LoggerMessage(EventId = 4341, Level = LogLevel.Information, Message = "Seeded approval policy {PolicyKey} changed while being upgraded; left as it is")]
    private static partial void LogUpgradeRaced(ILogger logger, string policyKey);
}
