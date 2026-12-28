using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Data;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Sla.Application;
using Noetrum.Modules.Sla.Data;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.Host.ConfigurationPackages;

/// <summary>
/// Exports configuration from every module as one package, and imports packages. It lives in the host because only the
/// host knows every module. Entries are saved through each module's own service, so an import can do nothing its
/// endpoints wouldn't allow. All of it happens in one transaction, which a dry run or a refused package rolls back:
/// that is how a dry run can check a policy against a calendar that only exists in the package.
/// </summary>
internal sealed partial class ConfigurationPackageService(
    MetadataPackageService metadata,
    SlaCalendarService calendars,
    SlaPolicyService slaPolicies,
    ApprovalPolicyService approvalPolicies,
    CatalogItemService catalogItems,
    WorkItemCommandService commands,
    AutomationRuleService automationRules,
    CiCommandService cmdbCommands,
    PackageMapper mapper,
    MetadataDbContext metadataDb,
    SlaDbContext slaDb,
    ServiceDeskDbContext serviceDeskDb,
    AutomationDbContext automationDb,
    CmdbDbContext cmdbDb,
    ILogger<ConfigurationPackageService> logger)
{
    /// <summary>Most entries in each section besides types and value lists, which have their own limits.</summary>
    public const int MaxEntries = 500;

    /// <summary>Namespace of the import's advisory lock, so it never collides with a module's.</summary>
    private const int LockSpace = 0x504b47;

    private const string CoreTypeProblem = "coreTypeKey can't change. Use another key for the new policy.";

    /// <summary>Exports the named sections; the others are null in the package.</summary>
    public async Task<ConfigurationPackage> ExportAsync(IReadOnlySet<string> sections, CancellationToken cancellationToken)
    {
        var types = sections.Contains(PackageSections.Types);
        var lists = sections.Contains(PackageSections.ValueLists);
        var exported = types || lists ? await metadata.ExportAsync(cancellationToken) : null;

        var package = new ConfigurationPackage(
            MetadataPackage.CurrentFormatVersion,
            lists ? exported!.ValueLists : null,
            types ? await MapAsync(exported!.Types!, t => mapper.ToPackageAsync(t, cancellationToken)) : null,
            sections.Contains(PackageSections.SlaCalendars) ? [.. (await calendars.ListAsync(cancellationToken)).OrderBy(c => c.Key, StringComparer.Ordinal).Select(PackageMapper.ToRequest)] : null,
            sections.Contains(PackageSections.SlaPolicies) ? await MapAsync(ByKey(await slaPolicies.ListAsync(cancellationToken), p => p.Key), p => mapper.ToPackageAsync(p, cancellationToken)) : null,
            sections.Contains(PackageSections.ApprovalPolicies) ? await MapAsync(ByKey(await approvalPolicies.ListAsync(cancellationToken), p => p.Key), p => mapper.ToPackageAsync(p, cancellationToken)) : null,
            sections.Contains(PackageSections.CatalogItems) ? await MapAsync(ByKey(await catalogItems.ListAsync(cancellationToken), c => c.Key), c => mapper.ToPackageAsync(c, cancellationToken)) : null,
            sections.Contains(PackageSections.Commands) ? await MapAsync(ByKey(await commands.ListAsync(cancellationToken), c => c.Key), c => mapper.ToPackageAsync(c, cancellationToken)) : null,
            sections.Contains(PackageSections.AutomationRules) ? await MapAsync(ByKey(await automationRules.ListAsync(cancellationToken), r => r.Key), r => mapper.ToPackageAsync(r, cancellationToken)) : null,
            sections.Contains(PackageSections.CmdbCommands) ? await MapAsync(ByKey(await cmdbCommands.ListAsync(cancellationToken), c => c.Key), c => mapper.ToPackageAsync(c, cancellationToken)) : null);
        LogExported(logger, sections);
        return package;
    }

    public async Task<MetadataResult<MetadataImportResult>> ImportAsync(ConfigurationPackage package, bool dryRun, PackageImportMode mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (CheckShape(package) is { } malformed)
        {
            return malformed;
        }

        var results = new List<PackageItemResult>();
        try
        {
            await using var transaction = await SharedTransaction.BeginAsync([metadataDb, slaDb, serviceDeskDb, automationDb, cmdbDb], cancellationToken);

            // One import at a time, so two can't each hold rows the other needs.
            await metadataDb.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockSpace}, 0)", cancellationToken);

            var (plan, invalid) = await PlanMetadataAsync(package, mode, results, cancellationToken);
            if (plan is null)
            {
                return invalid!;
            }

            // Saved before the other modules' entries, whose failures make this forget what isn't saved yet.
            if (!Failed(results) && await metadata.SaveAsync(cancellationToken) is { } raced)
            {
                return raced;
            }

            using (metadata.Preview(plan))
            {
                var importer = new PackageImporter(transaction, results, update: mode == PackageImportMode.Update);
                await ImportSlasAsync(importer, package, cancellationToken);
                await ImportApprovalsAndCatalogAsync(importer, package, cancellationToken);
                await ImportCommandsAsync(importer, package, cancellationToken);
                await ImportCmdbCommandsAsync(importer, package, cancellationToken);
                await ImportAutomationAsync(importer, package, cancellationToken);
            }

            var changes = results.Count(r => r.Outcome is PackageOutcome.Created or PackageOutcome.Updated);
            var failed = results.Count(IsFailure);
            var applied = !dryRun && failed == 0;
            if (applied)
            {
                await transaction.CommitAsync(cancellationToken);
                LogImported(logger, mode, changes);
            }
            else
            {
                LogNotApplied(logger, dryRun, mode, changes, failed);
            }

            return MetadataResult.Success(new MetadataImportResult(applied, dryRun, results, mode));
        }
        finally
        {
            // After the transaction has ended, so other requests don't cache what it replaced.
            metadata.Invalidate();
        }
    }

    /// <summary>Ordered by key, so an export kept under version control only differs where the configuration does.</summary>
    private static List<T> ByKey<T>(IReadOnlyList<T> items, Func<T, string> key) => [.. items.OrderBy(key, StringComparer.Ordinal)];

    private static bool Failed(List<PackageItemResult> results) => results.Exists(IsFailure);

    private static bool IsFailure(PackageItemResult result) => result.Outcome is PackageOutcome.Conflict or PackageOutcome.Invalid;

    private async Task<(MetadataImportPlan? Plan, MetadataError? Error)> PlanMetadataAsync(
        ConfigurationPackage package, PackageImportMode mode, List<PackageItemResult> results, CancellationToken cancellationToken)
    {
        var problems = new Dictionary<(string Kind, string Key), List<string>>();
        var types = package.Types is null ? null : await MapAsync(package.Types, t => mapper.FromPackageAsync(t, problems, cancellationToken));
        var planned = await metadata.PlanAsync(new MetadataPackage(package.FormatVersion, package.ValueLists, types), mode, cancellationToken);
        if (planned.Value is not { } plan)
        {
            return (null, planned.Error);
        }

        // A name that isn't found here is left as text, which Metadata has no reason to refuse.
        results.AddRange(plan.Items.Select(i => i.Outcome != PackageOutcome.Unchanged && problems.TryGetValue((i.Kind, i.Key), out var found)
            ? i with { Outcome = PackageOutcome.Invalid, Messages = found }
            : i));
        return (plan, null);
    }

    private async Task ImportSlasAsync(PackageImporter importer, ConfigurationPackage package, CancellationToken cancellationToken)
    {
        if (package.SlaCalendars is { Count: > 0 } packagedCalendars)
        {
            var section = new PackageSection<CreateSlaCalendarRequest>(
                "slaCalendar",
                async ct => (await calendars.ListAsync(ct)).ToDictionary(c => c.Key, PackageMapper.ToRequest, StringComparer.Ordinal),
                async (r, ct) => PackageFailure.From((await calendars.CreateAsync(r, ct)).Error),
                async (r, ct) => await calendars.GetAsync(r.Key, ct) is { } current
                    ? PackageFailure.From((await calendars.UpdateAsync(
                        r.Key, new UpdateSlaCalendarRequest(r.Name, r.TimeZone, r.AlwaysOpen, r.Hours, r.Holidays, r.Description), EntityTag.Format(current.Version), ct)).Error)
                    : PackageFailure.Gone,
                async (key, ct) => await calendars.GetAsync(key, ct) is { } saved ? PackageMapper.ToRequest(saved.Calendar) : null);
            await importer.ImportAsync(section, [.. packagedCalendars.Select(PackageMapper.FromPackage)], cancellationToken);
        }

        if (package.SlaPolicies is { Count: > 0 } packagedPolicies)
        {
            var section = new PackageSection<CreateSlaPolicyRequest>(
                "slaPolicy",
                async ct => (await slaPolicies.ListAsync(ct)).ToDictionary(p => p.Key, PackageMapper.ToRequest, StringComparer.Ordinal),
                async (r, ct) => PackageFailure.From((await slaPolicies.CreateAsync(r, ct)).Error),
                async (r, ct) => await slaPolicies.GetAsync(r.Key, ct) is { } current
                    ? PackageFailure.From((await slaPolicies.UpdateAsync(
                        r.Key,
                        new UpdateSlaPolicyRequest(r.Name, r.TypeKey, r.CalendarKey, r.ResponseMinutes, r.ResolutionMinutes, r.Condition, r.Description, r.IsEnabled, r.Order),
                        EntityTag.Format(current.Version),
                        ct)).Error)
                    : PackageFailure.Gone,
                async (key, ct) => await slaPolicies.GetAsync(key, ct) is { } saved ? PackageMapper.ToRequest(saved.Policy) : null);
            await importer.ImportAsync(section, await MapAsync(packagedPolicies, p => mapper.FromPackageAsync(p, cancellationToken)), cancellationToken);
        }
    }

    /// <summary>
    /// Ordered so a package can replace one policy with another: a change type has one active policy, so retired ones
    /// go first; catalog items need their new policy to exist and their old one still active, so request policies
    /// are retired after the items have moved.
    /// </summary>
    private async Task ImportApprovalsAndCatalogAsync(PackageImporter importer, ConfigurationPackage package, CancellationToken cancellationToken)
    {
        var policies = await MapAsync(package.ApprovalPolicies ?? [], p => mapper.FromPackageAsync(p, cancellationToken));
        bool ForRequests(PackageEntry<CreateApprovalPolicyRequest> p) => p.Request.CoreTypeKey == "service_request";

        await ImportApprovalPoliciesAsync(importer, [.. policies.Where(p => !ForRequests(p) || p.Request.IsActive).OrderBy(p => p.Request.IsActive)], cancellationToken);
        if (package.CatalogItems is { Count: > 0 } packagedItems)
        {
            var section = new PackageSection<CreateCatalogItemRequest>(
                "catalogItem",
                async ct => (await catalogItems.ListAsync(ct)).ToDictionary(c => c.Key, PackageMapper.ToRequest, StringComparer.Ordinal),
                async (r, ct) => PackageFailure.From((await catalogItems.CreateAsync(r, ct)).Error),
                async (r, ct) => await catalogItems.GetAsync(r.Key, ct) is { } current
                    ? PackageFailure.From((await catalogItems.UpdateAsync(r.Key, r.Item, EntityTag.Format(current.Version), ct)).Error)
                    : PackageFailure.Gone,
                async (key, ct) => await catalogItems.GetAsync(key, ct) is { } saved ? PackageMapper.ToRequest(saved.Item) : null);
            await importer.ImportAsync(section, await MapAsync(packagedItems, c => mapper.FromPackageAsync(c, cancellationToken)), cancellationToken);
        }

        await ImportApprovalPoliciesAsync(importer, [.. policies.Where(p => ForRequests(p) && !p.Request.IsActive)], cancellationToken);
    }

    private async Task ImportApprovalPoliciesAsync(PackageImporter importer, IReadOnlyList<PackageEntry<CreateApprovalPolicyRequest>> entries, CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return;
        }

        var section = new PackageSection<CreateApprovalPolicyRequest>(
            "approvalPolicy",
            async ct => (await approvalPolicies.ListAsync(ct)).ToDictionary(p => p.Key, PackageMapper.ToRequest, StringComparer.Ordinal),
            async (r, ct) => PackageFailure.From((await approvalPolicies.CreateAsync(r, ct)).Error),
            async (r, ct) => await approvalPolicies.GetAsync(r.Key, ct) switch
            {
                null => PackageFailure.Gone,
                { } current when current.Policy.CoreTypeKey != r.CoreTypeKey => new PackageFailure(IsConflict: true, [CoreTypeProblem]),
                { } current => PackageFailure.From((await approvalPolicies.UpdateAsync(
                    r.Key, new UpdateApprovalPolicyRequest(r.Name, r.Description, r.ChangeType, r.IsActive, r.Stages), EntityTag.Format(current.Version), ct)).Error),
            },
            async (key, ct) => await approvalPolicies.GetAsync(key, ct) is { } saved ? PackageMapper.ToRequest(saved.Policy) : null);
        await importer.ImportAsync(section, entries, cancellationToken);
    }

    private async Task ImportCommandsAsync(PackageImporter importer, ConfigurationPackage package, CancellationToken cancellationToken)
    {
        if (package.Commands is not { Count: > 0 } packaged)
        {
            return;
        }

        var section = new PackageSection<CreateWorkItemCommandRequest>(
            "command",
            async ct => (await commands.ListAsync(ct)).ToDictionary(c => c.Key, PackageMapper.ToRequest, StringComparer.Ordinal),
            async (r, ct) => PackageFailure.From((await commands.CreateAsync(r, ct)).Error),
            async (r, ct) => await commands.GetAsync(r.Key, ct) is { } current
                ? PackageFailure.From((await commands.UpdateAsync(
                    r.Key,
                    new UpdateWorkItemCommandRequest(r.TypeKey, r.Name, r.Patch, r.Order, r.IsActive, r.NoteTemplate, r.NoteVisibility, r.Roles),
                    EntityTag.Format(current.Version),
                    ct)).Error)
                : PackageFailure.Gone,
            async (key, ct) => await commands.GetAsync(key, ct) is { } saved ? PackageMapper.ToRequest(saved.Action) : null);
        await importer.ImportAsync(section, await MapAsync(packaged, async c =>
        {
            // A package from before commands had roles leaves them as they are.
            var roles = c.Roles ?? (c.Key is null ? null : (await commands.GetAsync(c.Key, cancellationToken))?.Action.Roles) ?? [];
            return await mapper.FromPackageAsync(c with { Roles = [.. roles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] }, cancellationToken);
        }), cancellationToken);
    }

    private async Task ImportCmdbCommandsAsync(PackageImporter importer, ConfigurationPackage package, CancellationToken cancellationToken)
    {
        if (package.CmdbCommands is not { Count: > 0 } packaged)
        {
            return;
        }

        var section = new PackageSection<CreateCiCommandRequest>(
            "cmdbCommand",
            async ct => (await cmdbCommands.ListAsync(ct)).ToDictionary(c => c.Key, PackageMapper.ToRequest, StringComparer.Ordinal),
            async (r, ct) => PackageFailure.From((await cmdbCommands.CreateAsync(r, ct)).Error),
            async (r, ct) => await cmdbCommands.GetAsync(r.Key, ct) is { } current
                ? PackageFailure.From((await cmdbCommands.UpdateAsync(
                    r.Key, new UpdateCiCommandRequest(r.TypeKey, r.Name, r.Patch, r.Order, r.IsActive, r.Roles), EntityTag.Format(current.Version), ct)).Error)
                : PackageFailure.Gone,
            async (key, ct) => await cmdbCommands.GetAsync(key, ct) is { } saved ? PackageMapper.ToRequest(saved.Command) : null);
        await importer.ImportAsync(section, await MapAsync(packaged, async c =>
        {
            // A package that leaves out the roles keeps those a command has, rather than opening it to everyone.
            var roles = c.Roles ?? (await cmdbCommands.GetAsync(c.Key, cancellationToken))?.Command.Roles ?? [];
            return await mapper.FromPackageAsync(c with { Roles = [.. roles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)] }, cancellationToken);
        }), cancellationToken);
    }

    private async Task ImportAutomationAsync(PackageImporter importer, ConfigurationPackage package, CancellationToken cancellationToken)
    {
        if (package.AutomationRules is not { Count: > 0 } packaged)
        {
            return;
        }

        var section = new PackageSection<CreateAutomationRuleRequest>(
            "automationRule",
            async ct => (await automationRules.ListAsync(ct)).ToDictionary(r => r.Key, PackageMapper.ToRequest, StringComparer.Ordinal),
            async (r, ct) => PackageFailure.From((await automationRules.CreateAsync(r, ct)).Error),
            async (r, ct) => await automationRules.GetAsync(r.Key, ct) is { } current
                ? PackageFailure.From((await automationRules.UpdateAsync(
                    r.Key,
                    new UpdateAutomationRuleRequest(r.Name, r.TypeKey, r.Triggers, r.Actions, r.Condition, r.Description, r.IsEnabled, r.Order, r.Schedule),
                    EntityTag.Format(current.Version),
                    ct)).Error)
                : PackageFailure.Gone,
            async (key, ct) => await automationRules.GetAsync(key, ct) is { } saved ? PackageMapper.ToRequest(saved.Rule) : null);
        await importer.ImportAsync(section, await MapAsync(packaged, r => mapper.FromPackageAsync(r, cancellationToken)), cancellationToken);
    }

    /// <summary>What must hold before entries can be told apart by key. The metadata sections' keys are checked by Metadata.</summary>
    private static MetadataError? CheckShape(ConfigurationPackage package)
    {
        if (package.Types?.Any(t => t is null) == true)
        {
            return MetadataError.Invalid("package", "Entries can't be null.");
        }

        return CheckKeys(PackageSections.SlaCalendars, package.SlaCalendars, c => c.Key)
            ?? CheckKeys(PackageSections.SlaPolicies, package.SlaPolicies, p => p.Key)
            ?? CheckKeys(PackageSections.ApprovalPolicies, package.ApprovalPolicies, p => p.Key)
            ?? CheckKeys(PackageSections.CatalogItems, package.CatalogItems, c => c.Key)
            ?? CheckKeys(PackageSections.Commands, package.Commands, c => c.Key)
            ?? CheckKeys(PackageSections.AutomationRules, package.AutomationRules, r => r.Key)
            ?? CheckKeys(PackageSections.CmdbCommands, package.CmdbCommands, c => c.Key);
    }

    private static MetadataError? CheckKeys<T>(string section, IReadOnlyList<T>? entries, Func<T, string?> key)
        where T : class
    {
        if (entries is null)
        {
            return null;
        }

        if (entries.Count > MaxEntries)
        {
            return MetadataError.Invalid(section, $"At most {MaxEntries} entries.");
        }

        if (entries.Any(e => e is null || string.IsNullOrWhiteSpace(key(e))))
        {
            return MetadataError.Invalid(section, "Every entry needs a key.");
        }

        return entries.GroupBy(e => key(e)!, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } repeated
            ? MetadataError.Invalid(section, $"'{repeated.Key}' appears more than once.")
            : null;
    }

    /// <summary>Converts one by one, as lookups share a database connection.</summary>
    private static async Task<IReadOnlyList<TTo>> MapAsync<TFrom, TTo>(IReadOnlyList<TFrom> items, Func<TFrom, Task<TTo>> convert)
    {
        var converted = new List<TTo>(items.Count);
        foreach (var item in items)
        {
            converted.Add(await convert(item));
        }

        return converted;
    }

    [LoggerMessage(EventId = 20, Level = LogLevel.Information, Message = "Exported a configuration package with {Sections}")]
    private static partial void LogExported(ILogger logger, IReadOnlySet<string> sections);

    [LoggerMessage(EventId = 21, Level = LogLevel.Information, Message = "Imported a configuration package ({Mode} mode): {Changes} changes")]
    private static partial void LogImported(ILogger logger, PackageImportMode mode, int changes);

    [LoggerMessage(EventId = 22, Level = LogLevel.Information, Message = "Configuration package not applied (dry run {DryRun}, {Mode} mode): {Changes} changes, {Failed} conflicting or invalid entries")]
    private static partial void LogNotApplied(ILogger logger, bool dryRun, PackageImportMode mode, int changes, int failed);
}
