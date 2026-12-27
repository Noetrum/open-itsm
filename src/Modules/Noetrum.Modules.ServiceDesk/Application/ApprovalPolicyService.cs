using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Manages approval policies (<c>approvals.manage</c>). Approvals already requested keep the stages they started
/// with, so editing or deleting a policy only affects later requests.
/// </summary>
public sealed partial class ApprovalPolicyService(
    ServiceDeskDbContext db, ITypeCatalog catalog, ICurrentCaller currentCaller, TimeProvider timeProvider, ILogger<ApprovalPolicyService> logger)
{
    /// <summary>The core types approval policies can cover.</summary>
    /// <summary>
    /// Policies decide who must approve changes before work starts, so only people change them: an integration that
    /// can also update changes could otherwise remove the approval its own changes need.
    /// </summary>
    private async Task<WorkItemError?> RefuseIntegrationsAsync(CancellationToken cancellationToken) =>
        (await currentCaller.GetAsync(cancellationToken)).IsServicePrincipal
            ? WorkItemError.Forbidden("Approval policies are managed by people, not integrations.")
            : null;

    public static readonly IReadOnlySet<string> SupportedCoreTypes = new HashSet<string>(StringComparer.Ordinal) { ApprovalGate.Change, ApprovalGate.ServiceRequest };

    public async Task<IReadOnlyList<ApprovalPolicyDto>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await db.ApprovalPolicies.AsNoTracking().OrderBy(p => p.Key).ToListAsync(cancellationToken)).Select(ToDto)];

    public async Task<VersionedApprovalPolicy?> GetAsync(string key, CancellationToken cancellationToken) =>
        await db.ApprovalPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.Key == key, cancellationToken) is { } policy
            ? new VersionedApprovalPolicy(ToDto(policy), policy.Version)
            : null;

    public async Task<WorkItemResult<VersionedApprovalPolicy>> CreateAsync(CreateApprovalPolicyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await RefuseIntegrationsAsync(cancellationToken) is { } refused)
        {
            return refused;
        }

        var coreType = request.CoreTypeKey ?? ApprovalGate.Change;
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (request.Key is null || !KeyPattern().IsMatch(request.Key))
        {
            errors["key"] = ["Use 2 to 63 lowercase letters, digits and underscores, starting with a letter."];
        }

        if (!SupportedCoreTypes.Contains(coreType))
        {
            errors["coreTypeKey"] = ["Approval policies cover changes ('change') or service requests ('service_request')."];
        }

        Validate(coreType, request.Name, request.Description, request.ChangeType, request.Stages, errors);
        await ValidateChangeTypeAsync(coreType, request.ChangeType, unchanged: null, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        if (await db.ApprovalPolicies.AnyAsync(p => p.Key == request.Key, cancellationToken))
        {
            return WorkItemError.Conflict($"An approval policy with key '{request.Key}' already exists.");
        }

        var now = timeProvider.GetUtcNow();
        var policy = new ApprovalPolicy(OrderedIds.Next(now), request.Key!, request.Name.Trim(), coreType, request.ChangeType, now)
        {
            Description = request.Description?.Trim(),
            IsActive = request.IsActive,
            Stages = [.. request.Stages!.Select(Normalize)],
        };
        db.ApprovalPolicies.Add(policy);
        if (await SaveAsync(policy, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogCreated(logger, policy.Key, policy.ChangeType, policy.Stages.Count);
        return new VersionedApprovalPolicy(ToDto(policy), policy.Version);
    }

    public async Task<WorkItemResult<VersionedApprovalPolicy>> UpdateAsync(string key, UpdateApprovalPolicyRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await RefuseIntegrationsAsync(cancellationToken) is { } refused)
        {
            return refused;
        }

        var (policy, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        Validate(policy!.CoreTypeKey, request.Name, request.Description, request.ChangeType, request.Stages, errors);
        await ValidateChangeTypeAsync(policy.CoreTypeKey, request.ChangeType, unchanged: policy.ChangeType, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return WorkItemError.Invalid(errors);
        }

        if (!request.IsActive && await InUseAsync(policy, activeOnly: true, cancellationToken) is { } inUse)
        {
            return inUse;
        }

        policy.Name = request.Name.Trim();
        policy.Description = request.Description?.Trim();
        policy.ChangeType = request.ChangeType;
        policy.IsActive = request.IsActive;
        policy.Stages = [.. request.Stages!.Select(Normalize)];
        policy.Touch(timeProvider.GetUtcNow());
        if (await SaveAsync(policy, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogUpdated(logger, policy.Key, policy.ChangeType, policy.IsActive, policy.Stages.Count);
        return new VersionedApprovalPolicy(ToDto(policy), policy.Version);
    }

    public async Task<WorkItemError?> DeleteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        if (await RefuseIntegrationsAsync(cancellationToken) is { } refused)
        {
            return refused;
        }

        var (policy, error) = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (await InUseAsync(policy!, activeOnly: false, cancellationToken) is { } inUse)
        {
            return inUse;
        }

        db.ApprovalPolicies.Remove(policy!);
        if (await SaveAsync(policy!, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogDeleted(logger, key);
        return null;
    }

    /// <summary>
    /// Refuses to retire a policy catalog items still name, or delete one that requests not yet closed were submitted under: those
    /// requests could never be approved (a resolved one can be reopened). The catalog items' foreign key backs this up against a concurrent edit.
    /// </summary>
    private async Task<WorkItemError?> InUseAsync(ApprovalPolicy policy, bool activeOnly, CancellationToken cancellationToken)
    {
        var items = await db.CatalogItems.Where(c => c.ApprovalPolicyId == policy.Id && (c.IsActive || !activeOnly))
            .OrderBy(c => c.Name).Select(c => c.Name).Take(5).ToListAsync(cancellationToken);
        if (items.Count > 0)
        {
            return WorkItemError.Conflict($"Catalog items use this policy: {string.Join(", ", items)}. Give them another policy first.");
        }

        var waiting = activeOnly ? 0 : await db.CatalogRequests
            .Where(r => r.ApprovalPolicyId == policy.Id)
            .CountAsync(r => db.WorkItems.Any(w => w.Id == r.WorkItemId && w.StateCategory != StateCategory.Closed), cancellationToken);
        return waiting > 0
            ? WorkItemError.Conflict($"{waiting} requests that aren't closed were submitted under this policy. Deactivate it instead, and delete it once they are closed.")
            : null;
    }

    private async Task<(ApprovalPolicy? Policy, WorkItemError? Error)> FindForWriteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, WorkItemError.PreconditionRequired);
        }

        var policy = await db.ApprovalPolicies.SingleOrDefaultAsync(p => p.Key == key, cancellationToken);
        if (policy is null)
        {
            return (null, WorkItemError.Missing($"Approval policy '{key}' does not exist."));
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != policy.Version)
        {
            return (null, WorkItemError.PreconditionFailed);
        }

        return (policy, null);
    }

    private async Task<WorkItemError?> SaveAsync(ApprovalPolicy policy, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return WorkItemError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            db.ChangeTracker.Clear();
            return WorkItemError.Conflict("A catalog item started using this policy a moment ago. Give it another policy first.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique)
        {
            db.ChangeTracker.Clear();
            return unique.ConstraintName == "ix_approval_policies_one_active"
                ? WorkItemError.Conflict($"Another active policy already covers change type '{policy.ChangeType}'. Deactivate it first.")
                : WorkItemError.Conflict($"An approval policy with key '{policy.Key}' already exists.");
        }
    }

    /// <summary>
    /// The change type must be an active value of the change_type list, so a typo can't leave changes ungated. A policy
    /// keeping a value an admin has since deactivated is left alone.
    /// </summary>
    private async Task ValidateChangeTypeAsync(string coreType, string? changeType, string? unchanged, Dictionary<string, string[]> errors, CancellationToken cancellationToken)
    {
        if (errors.ContainsKey("changeType") || errors.ContainsKey("coreTypeKey") || changeType is null || changeType == unchanged)
        {
            return;
        }

        var choices = await catalog.GetCoreChoicesAsync(coreType, Metadata.Contracts.CoreTypeFields.ChangeType, cancellationToken) ?? [];
        if (!choices.Contains(changeType, StringComparer.Ordinal))
        {
            errors["changeType"] = [$"'{changeType}' isn't an active value of the change_type list (GET /api/v1/lists/change_type)."];
        }
    }

    private static void Validate(string coreType, string? name, string? description, string? changeType, IReadOnlyList<ApprovalStage>? stages, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > ApprovalPolicy.NameMaxLength)
        {
            errors["name"] = [$"A name of at most {ApprovalPolicy.NameMaxLength} characters is required."];
        }

        if (description is { Length: > ApprovalPolicy.DescriptionMaxLength })
        {
            errors["description"] = [$"At most {ApprovalPolicy.DescriptionMaxLength} characters."];
        }

        if (coreType == ApprovalGate.ServiceRequest)
        {
            if (changeType is not null)
            {
                errors["changeType"] = ["Policies for service requests have no change type: catalog items name the policy they need."];
            }
        }
        else if (changeType is null || !KeyPattern().IsMatch(changeType))
        {
            errors["changeType"] = ["Choose the change type (a value of the change_type list, such as normal) the policy covers."];
        }

        if (stages is null || stages.Count == 0 || stages.Count > ApprovalPolicy.MaxStages)
        {
            errors["stages"] = [$"A policy needs between 1 and {ApprovalPolicy.MaxStages} stages. Items needing no approval need no policy."];
            return;
        }

        for (var i = 0; i < stages.Count; i++)
        {
            if (StageProblem(stages[i]) is { } problem)
            {
                errors[$"stages[{i}]"] = [problem];
            }
        }

        if (stages.Where(s => s is not null).Select(s => s.Key).Distinct(StringComparer.Ordinal).Count() != stages.Count)
        {
            errors["stages"] = ["Each stage key may appear once."];
        }
    }

    private static string? StageProblem(ApprovalStage? stage) => stage switch
    {
        null => "A stage is required.",
        { Key: var key } when key is null || !KeyPattern().IsMatch(key) => "The stage key must be 2 to 63 lowercase letters, digits and underscores.",
        { Name: var name } when string.IsNullOrWhiteSpace(name) || name.Trim().Length > ApprovalPolicy.NameMaxLength => $"The stage needs a name of at most {ApprovalPolicy.NameMaxLength} characters.",
        { Source: var source } when !Enum.IsDefined(source) => "Source must be AssignmentGroup, TeamApprovers, Group, Person or RequesterManager.",
        { Source: ApproverSource.Group, GroupKey: var groupKey } when groupKey is null || groupKey.Length > 63 => "Name the approving group by its key.",
        { Source: ApproverSource.Person, PersonId: null } => "Name the approving person by their id.",
        { Source: ApproverSource.TeamApprovers, ApproverGroupSuffix: var suffix } when suffix is null || !SuffixPattern().IsMatch(suffix)
            => $"Name the approvers group suffix: a hyphen or underscore, then up to {ApprovalStage.SuffixMaxLength - 1} lowercase letters, digits, hyphens and underscores, such as '{ApprovalStage.DefaultApproverGroupSuffix}'.",
        _ => null,
    };

    // Keep only what the source uses, so a stage never carries a stray group or person.
    private static ApprovalStage Normalize(ApprovalStage stage) => stage with
    {
        Name = stage.Name.Trim(),
        GroupKey = stage.Source == ApproverSource.Group ? stage.GroupKey : null,
        PersonId = stage.Source == ApproverSource.Person ? stage.PersonId : null,
        ApproverGroupSuffix = stage.Source == ApproverSource.TeamApprovers ? stage.ApproverGroupSuffix : null,
    };

    private static ApprovalPolicyDto ToDto(ApprovalPolicy p) =>
        new(p.Key, p.Name, p.Description, p.CoreTypeKey, p.ChangeType, p.IsActive, p.Stages, p.UpdatedAt);

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();

    // Starts with a separator, so team "net" never maps to an unrelated group such as "nets".
    [GeneratedRegex("^[-_][a-z0-9_-]{1,29}$")]
    private static partial Regex SuffixPattern();

    [LoggerMessage(EventId = 4080, Level = LogLevel.Information, Message = "Created approval policy {PolicyKey} for change type {ChangeType} with {StageCount} stages")]
    private static partial void LogCreated(ILogger logger, string policyKey, string? changeType, int stageCount);

    [LoggerMessage(EventId = 4081, Level = LogLevel.Information, Message = "Updated approval policy {PolicyKey}: change type {ChangeType}, active {IsActive}, {StageCount} stages")]
    private static partial void LogUpdated(ILogger logger, string policyKey, string? changeType, bool isActive, int stageCount);

    [LoggerMessage(EventId = 4082, Level = LogLevel.Information, Message = "Deleted approval policy {PolicyKey}")]
    private static partial void LogDeleted(ILogger logger, string policyKey);
}
