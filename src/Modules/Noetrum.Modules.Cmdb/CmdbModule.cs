using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Cmdb.Api;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Persistence;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.Cmdb;

/// <summary>Configuration management: typed configuration items, their relationships, and the work items about them.</summary>
public static class CmdbModule
{
    public static IServiceCollection AddCmdbModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CmdbDbContext>(configuration, CmdbDbContext.SchemaName, migrationOrder: 100);
        services.AddOptions<CmdbOptions>()
            .BindConfiguration(CmdbOptions.SectionName)
            .Validate(o => o.IsValid(), "Cmdb settings are invalid: MaxRelationshipsPerItem 1-10000 and MaxLinksPerWorkItem 1-1000.")
            .ValidateOnStart();
        services.AddSingleton(CmdbSettings.ExpiryReminders);
        services.TryAddScoped<ExpiryReminderRunner>();
        services.AddHostedService<ExpiryReminderScheduler>();
        services.AddSingleton(sp => CmdbSettings.RelationshipsPerItem(sp.GetRequiredService<IOptionsMonitor<CmdbOptions>>()));
        services.AddSingleton(sp => CmdbSettings.LinksPerWorkItem(sp.GetRequiredService<IOptionsMonitor<CmdbOptions>>()));
        services.AddSingleton(CmdbSettings.CommandItems);
        services.TryAddScoped<CmdbService>();
        services.TryAddScoped<CiCommandService>();
        services.TryAddScoped<DiscoveryService>();
        services.TryAddScoped<SoftwareService>();
        services.TryAddScoped<LicenceService>();
        services.TryAddScoped<SupplierService>();
        services.TryAddScoped<AgreementService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, CmdbSampleData>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, CmdbSampleLinks>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, CmdbSampleCommands>());
        services.TryAddScoped<WorkItemLinkService>();
        services.TryAddScoped<CiImpactService>();
        return services;
    }

    public static IEndpointRouteBuilder MapCmdbEndpoints(this IEndpointRouteBuilder api)
    {
        var cmdb = api.MapGroup("/cmdb").WithTags("CMDB");

        cmdb.MapGet("/items", CmdbEndpoints.List)
            .WithName("ListConfigurationItems")
            .WithSummary("Configuration items, newest first; with q, the best matches by name and description (not paged). "
                + "filter is a JSON Logic expression over their fields, with extension fields as ext.<key>. "
                + "Days in q are in the time zone the X-Time-Zone header names (such as Europe/London), else UTC.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/items/{id:guid}", CmdbEndpoints.Get)
            .WithName("GetConfigurationItem")
            .WithSummary("A configuration item with its extension fields and ETag.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/items/{id:guid}/history", CmdbEndpoints.History)
            .WithName("GetConfigurationItemHistory")
            .WithSummary("Who changed which fields of a configuration item and when, newest first. Page with 'before'.")
            .RequirePermission(CorePermissions.CmdbRead)
            .RequirePermission(CorePermissions.CmdbReadHistory);

        cmdb.MapPost("/items", CmdbEndpoints.Create)
            .WithName("CreateConfigurationItem")
            .WithSummary("Create a configuration item of a concrete configuration item type. The type's rules run and its fields are validated.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapPost("/items/import", CmdbEndpoints.Import)
            .WithName("ImportConfigurationItems")
            .WithSummary("Create up to 500 items at once, all or nothing: any invalid row refuses the import, with errors by row (rows[3].name). "
                + "Rows naming an existing item of the same type and name are left alone. Set dryRun to check without saving.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapPut("/items/{id:guid}", CmdbEndpoints.Update)
            .WithName("UpdateConfigurationItem")
            .WithSummary("Replace a configuration item's fields (not its type). Requires If-Match. Retire items by setting status Retired.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/items/external/{externalId}", CmdbEndpoints.GetExternal)
            .WithName("GetConfigurationItemByExternalId")
            .WithSummary("Integrations only: the item linked to this id in the calling integration's own system.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapPut("/items/external/{externalId}", CmdbEndpoints.UpsertExternal)
            .WithName("UpsertConfigurationItemByExternalId")
            .WithSummary("Integrations only: create (201) or replace (200) the item linked to this id in the calling integration's system. "
                + "If-Match is optional; the type can't change (409). When nothing is linked yet, the type's identification rules may find an unlinked item to link "
                + "and replace (200); a rule matching several items, or one linked to integrations the type's order of precedence doesn't name together with this one, is a 409. On a shared item, fields a higher source set are kept. Each sync records lastSeenAt (at most hourly when nothing changed), which changes the ETag.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapPost("/items/external", CmdbEndpoints.UpsertBatch)
            .WithName("UpsertConfigurationItemsByExternalId")
            .WithSummary("Integrations only: upsert up to 100 items by external id, each as the single PUT without If-Match would. "
                + "Mode Merge changes only the fields sent. Entries are independent; each result is created, updated, matched (an existing item found by identification rules) or failed (with errors).")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/items/external", CmdbEndpoints.ListSynced)
            .WithName("ListSyncedConfigurationItems")
            .WithSummary("Integrations only: the items the calling integration syncs, up to 1000 a page, to compare with what its system has now.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapPost("/items/external/missing", CmdbEndpoints.ReportMissing)
            .WithName("ReportMissingConfigurationItems")
            .WithSummary("Integrations only: record that the calling integration's system no longer has up to 100 items, and optionally make them Inactive or Retired. "
                + "Syncing one again clears this and gives back its earlier status, unless a person changed it.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/items/{id:guid}/relationships", CmdbEndpoints.ListRelationships)
            .WithName("ListConfigurationItemRelationships")
            .WithSummary("The item's relationships in both directions, with the item at the other end.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/items/{id:guid}/impact", CmdbEndpoints.GetItemImpact)
            .WithName("GetConfigurationItemImpact")
            .WithSummary("What an outage or change of the item affects, or what it needs (direction), followed through its relationships: up to 200 items and 10 steps. "
                + "Retired items and ConnectedTo relationships aren't followed.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapPost("/items/{id:guid}/relationships", CmdbEndpoints.AddRelationship)
            .WithName("AddConfigurationItemRelationship")
            .WithSummary("Relate the item (the source) to a target: \"source kind target\", e.g. an application RunsOn a server.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapDelete("/relationships/{relationshipId:guid}", CmdbEndpoints.RemoveRelationship)
            .WithName("RemoveConfigurationItemRelationship")
            .WithSummary("Remove a relationship.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/items/{id:guid}/work-items", CmdbEndpoints.ListWorkItems)
            .WithName("ListConfigurationItemWorkItems")
            .WithSummary("Work items linked to the item, among those the caller may read.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapDelete("/items/{id:guid}/external", CmdbEndpoints.UnlinkExternal)
            .WithName("UnlinkConfigurationItemExternalId")
            .WithSummary("People only: detach an item from an integration that syncs it (for example one an identification rule linked by mistake). "
                + "When several do, name one in source. Requires If-Match; the item stays, and that external id's next sync creates or links an item anew.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/identification-rules", CmdbEndpoints.ListIdentificationRules)
            .WithName("ListIdentificationRules")
            .WithSummary("Types that declare their own identification rules, which let syncs recognize items they haven't linked yet.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/identification-rules/{typeKey}", CmdbEndpoints.GetIdentificationRules)
            .WithName("GetIdentificationRules")
            .WithSummary("A type's effective identification rules: its own (with an ETag) or its nearest ancestor's.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapPut("/identification-rules/{typeKey}", CmdbEndpoints.SetIdentificationRules)
            .WithName("SetIdentificationRules")
            .WithSummary("Declare a type's identification rules, or replace them (then If-Match is required). Up to 5 rules of 1-3 fields "
                + "(name or extension field keys), tried in order when an upsert by external id finds nothing linked. Derived types inherit them.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapDelete("/identification-rules/{typeKey}", CmdbEndpoints.DeleteIdentificationRules)
            .WithName("DeleteIdentificationRules")
            .WithSummary("Remove a type's own identification rules so it inherits its ancestors' again. Requires If-Match.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/source-precedence", CmdbEndpoints.ListSourcePrecedence)
            .WithName("ListSourcePrecedence")
            .WithSummary("Types that declare their own order of precedence, which lets several integrations share an item and decides whose values win.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/source-precedence/{typeKey}", CmdbEndpoints.GetSourcePrecedence)
            .WithName("GetSourcePrecedence")
            .WithSummary("A type's effective order of precedence: its own (with an ETag) or its nearest ancestor's.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapPut("/source-precedence/{typeKey}", CmdbEndpoints.SetSourcePrecedence)
            .WithName("SetSourcePrecedence")
            .WithSummary("People only: declare a type's order of precedence, or replace it (then If-Match is required). Up to 10 sources, highest first: "
                + "client:<client id> for an integration, or people. Integrations may share an item only when the order names all of them. Derived types inherit it.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapDelete("/source-precedence/{typeKey}", CmdbEndpoints.DeleteSourcePrecedence)
            .WithName("DeleteSourcePrecedence")
            .WithSummary("People only: remove a type's own order of precedence so it inherits its ancestors' again. Requires If-Match.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapGet("/sources", CmdbEndpoints.ListSources)
            .WithName("ListConfigurationItemSources")
            .WithSummary("The client ids of the integrations that sync at least one item.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/items/{id:guid}/software", SoftwareEndpoints.ForItem)
            .WithName("ListConfigurationItemSoftware")
            .WithSummary("The software installed on the item, by name, as last reported. reportedAt is null when it never was.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/licences", LicenceEndpoints.List)
            .WithName("ListLicences")
            .WithSummary("Software licences by name: how many devices they're good for today, and how many have the software.")
            .RequirePermission(CorePermissions.LicencesRead);

        cmdb.MapPost("/licences", LicenceEndpoints.Create)
            .WithName("CreateLicence")
            .WithSummary("Record a licence: the software it covers and its purchases. A program can be covered by one licence.")
            .RequirePermission(CorePermissions.LicencesManage);

        cmdb.MapGet("/licences/{id:guid}", LicenceEndpoints.Get)
            .WithName("GetLicence")
            .WithSummary("A licence with its purchases, and its software with how many devices have each.")
            .RequirePermission(CorePermissions.LicencesRead);

        cmdb.MapPut("/licences/{id:guid}", LicenceEndpoints.Update)
            .WithName("UpdateLicence")
            .WithSummary("Replace a licence with its software and purchases. Requires If-Match.")
            .RequirePermission(CorePermissions.LicencesManage);

        cmdb.MapDelete("/licences/{id:guid}", LicenceEndpoints.Delete)
            .WithName("DeleteLicence")
            .WithSummary("Delete a licence and its purchases. Requires If-Match.")
            .RequirePermission(CorePermissions.LicencesManage);

        cmdb.MapGet("/suppliers", AgreementEndpoints.ListSuppliers)
            .WithName("ListSuppliers")
            .WithSummary("Suppliers by name, with how many contracts and orders there are with each.")
            .RequirePermission(CorePermissions.ContractsRead);

        cmdb.MapPost("/suppliers", AgreementEndpoints.CreateSupplier)
            .WithName("CreateSupplier")
            .WithSummary("Add a supplier.")
            .RequirePermission(CorePermissions.ContractsManage);

        cmdb.MapPut("/suppliers/{id:guid}", AgreementEndpoints.UpdateSupplier)
            .WithName("UpdateSupplier")
            .WithSummary("Replace a supplier. Requires If-Match.")
            .RequirePermission(CorePermissions.ContractsManage);

        cmdb.MapDelete("/suppliers/{id:guid}", AgreementEndpoints.DeleteSupplier)
            .WithName("DeleteSupplier")
            .WithSummary("Delete a supplier without contracts or orders. Requires If-Match.")
            .RequirePermission(CorePermissions.ContractsManage);

        cmdb.MapGet("/agreements", AgreementEndpoints.List)
            .WithName("ListAgreements")
            .WithSummary("Contracts and orders: open ones first, by when they end, at most 200. q searches names, references and suppliers.")
            .RequirePermission(CorePermissions.ContractsRead);

        cmdb.MapPost("/agreements", AgreementEndpoints.Create)
            .WithName("CreateAgreement")
            .WithSummary("Record a contract or an order with the configuration items it's for.")
            .RequirePermission(CorePermissions.ContractsManage);

        cmdb.MapGet("/agreements/{id:guid}", AgreementEndpoints.Get)
            .WithName("GetAgreement")
            .WithSummary("A contract or order with the configuration items it's for.")
            .RequirePermission(CorePermissions.ContractsRead);

        cmdb.MapPut("/agreements/{id:guid}", AgreementEndpoints.Update)
            .WithName("UpdateAgreement")
            .WithSummary("Replace a contract or order with its items; its kind stays. Requires If-Match.")
            .RequirePermission(CorePermissions.ContractsManage);

        cmdb.MapDelete("/agreements/{id:guid}", AgreementEndpoints.Delete)
            .WithName("DeleteAgreement")
            .WithSummary("Delete a contract or order. Requires If-Match.")
            .RequirePermission(CorePermissions.ContractsManage);

        cmdb.MapGet("/items/{id:guid}/agreements", AgreementEndpoints.OfItem)
            .WithName("ListConfigurationItemAgreements")
            .WithSummary("The contracts and orders for a configuration item, open ones first.")
            .RequirePermission(CorePermissions.ContractsRead);

        cmdb.MapGet("/software", SoftwareEndpoints.List)
            .WithName("ListSoftware")
            .WithSummary("Software installed on at least one configuration item that isn't retired, by name, with how many have it. q searches names and publishers.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/software/{id:guid}", SoftwareEndpoints.Get)
            .WithName("GetSoftware")
            .WithSummary("A program with its installed versions and how many configuration items have each.")
            .RequirePermission(CorePermissions.CmdbRead);

        cmdb.MapGet("/software/{id:guid}/items", SoftwareEndpoints.ListDevices)
            .WithName("ListSoftwareConfigurationItems")
            .WithSummary("The configuration items that have a program, each once. version limits them to one version; empty means those whose version is unknown.")
            .RequirePermission(CorePermissions.CmdbRead);

        var devices = api.MapGroup("/discovery/devices").WithTags("Discovery").RequirePermission(CorePermissions.CmdbDiscover);

        devices.MapPost("/", DiscoveryEndpoints.Report)
            .WithName("ReportDiscoveredDevices")
            .WithSummary("Integrations only: report up to 100 devices as they are now. Each is created, updated, matched (an existing item found by identification rules) or failed "
                + "(with errors), independently. What a report leaves out is kept, and facts the item's type has no field for are ignored. "
                + "An agent's key can report its own device only.")
            .AllowAgents();

        devices.MapPost("/software", SoftwareEndpoints.Report)
            .WithName("ReportDeviceSoftware")
            .WithSummary("Integrations only: replace the list of software installed on one device the calling integration reported before, up to 10,000 entries. "
                + "An agent's key can report its own device only.")
            .AllowAgents();

        devices.MapGet("/", DiscoveryEndpoints.List)
            .WithName("ListDiscoveredDevices")
            .WithSummary("Integrations only: the devices the calling integration reported, up to 1000 a page, to compare with what it finds now. "
                + "A page can hold fewer while there are more: continue until next is null.");

        devices.MapPost("/missing", DiscoveryEndpoints.ReportMissing)
            .WithName("ReportMissingDevices")
            .WithSummary("Integrations only: record that up to 100 devices the calling integration reported are gone, and optionally make them Inactive. "
                + "Reporting one again clears this and gives back its earlier status, unless a person changed it.");

        var commands = cmdb.MapGroup("/commands");

        commands.MapGet("/", CiCommandEndpoints.List)
            .WithName("ListConfigurationItemCommands")
            .WithSummary("Every command for configuration items, active or not, for configuring them.")
            .RequirePermission(CorePermissions.MetadataManage);

        commands.MapGet("/{key}", CiCommandEndpoints.Get)
            .WithName("GetConfigurationItemCommand")
            .WithSummary("A command. The ETag header is the version to send as If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        commands.MapPost("/", CiCommandEndpoints.Create)
            .WithName("CreateConfigurationItemCommand")
            .WithSummary("Add a one-click edit for a configuration item type and its derived types: a merge patch of status, ownerGroupId and ext. "
                + "It's applied as the person clicking, and extension fields are checked then, like any edit.")
            .RequirePermission(CorePermissions.MetadataManage);

        commands.MapPut("/{key}", CiCommandEndpoints.Update)
            .WithName("UpdateConfigurationItemCommand")
            .WithSummary("Replace a command's type, name, patch, order and active flag, and its roles if given. Requires If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        commands.MapDelete("/{key}", CiCommandEndpoints.Delete)
            .WithName("DeleteConfigurationItemCommand")
            .WithSummary("Delete a command. Requires If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        commands.MapPost("/{key}/preview", CiCommandEndpoints.Preview)
            .WithName("PreviewConfigurationItemCommand")
            .WithSummary("Which of the chosen items, or of those the list's conditions match, a command can be run on. Changes nothing.")
            .RequirePermission(CorePermissions.CmdbManage);

        commands.MapPost("/{key}/run", CiCommandEndpoints.RunOnMany)
            .WithName("RunConfigurationItemCommandOnMany")
            .WithSummary("Run a command on many configuration items (up to 200 unless the system settings say otherwise), each as an edit by you. "
                + "Items that refuse it are skipped and say why; the others still change.")
            .RequirePermission(CorePermissions.CmdbManage);

        cmdb.MapPost("/items/bulk-update/preview", CiCommandEndpoints.PreviewBulkUpdate)
            .WithName("PreviewConfigurationItemBulkUpdate")
            .WithSummary("Which of the chosen items, or of those the list's conditions match, a bulk update of this type can change. Changes nothing.")
            .RequirePermission(CorePermissions.CmdbManage)
            .RequirePermission(CorePermissions.CmdbBulkUpdate);

        cmdb.MapPost("/items/bulk-update", CiCommandEndpoints.BulkUpdate)
            .WithName("BulkUpdateConfigurationItems")
            .WithSummary("Set the same fields on many configuration items (up to 200 unless the system settings say otherwise), each as an edit by you. "
                + "Items that refuse it are skipped and say why; the others still change.")
            .RequirePermission(CorePermissions.CmdbManage)
            .RequirePermission(CorePermissions.CmdbBulkUpdate);

        cmdb.MapGet("/items/bulk-runs", CiCommandEndpoints.ListRuns)
            .WithName("ListConfigurationItemBulkRuns")
            .WithSummary("Your bulk updates and commands run on many configuration items in the last 30 days, newest first, at most 50. Holders of cmdb.undo_any see everyone's.")
            .RequirePermission(CorePermissions.CmdbManage)
            .RequirePermission(CorePermissions.CmdbBulkUpdate);

        cmdb.MapPost("/items/bulk-runs/{runId:guid}/undo", CiCommandEndpoints.UndoRun)
            .WithName("UndoConfigurationItemBulkRun")
            .WithSummary("Give the configuration items back the values a bulk update or command replaced, each as an edit by you. Values changed again since are left as they are. "
                + "Items that refuse it are skipped and say why; repeat it to try those again.")
            .RequirePermission(CorePermissions.CmdbManage)
            .RequirePermission(CorePermissions.CmdbBulkUpdate);

        cmdb.MapPost("/items/{id:guid}/commands/{key}", CiCommandEndpoints.Run)
            .WithName("RunConfigurationItemCommand")
            .WithSummary("Run a command on a configuration item, as an edit by you. Requires If-Match.")
            .RequirePermission(CorePermissions.CmdbManage);

        api.MapGet("/me/cmdb-commands", CiCommandEndpoints.ListMine)
            .WithTags("CMDB")
            .WithName("ListMyConfigurationItemCommands")
            .WithSummary("The active commands for configuration items your roles include; with type, those offered on its items, in order.")
            .RequirePermission(CorePermissions.CmdbManage);

        // ServiceDesk decides about the work item itself: reading needs read access, linking needs workitems.update.
        var workItem = api.MapGroup("/work-items/{id:guid}/configuration-items").WithTags("CMDB").RequirePermission(CorePermissions.CmdbRead);

        workItem.MapGet("/", CmdbEndpoints.ListForWorkItem)
            .WithName("ListWorkItemConfigurationItems")
            .WithSummary("Configuration items the work item is about.");

        workItem.MapGet("/impact", CmdbEndpoints.GetWorkItemImpact)
            .WithName("GetWorkItemImpact")
            .WithSummary("What an outage or change of the work item's configuration items affects, or what they need (direction). Retired items and ConnectedTo relationships aren't followed.");

        workItem.MapPut("/{itemId:guid}", CmdbEndpoints.Link)
            .WithName("LinkWorkItemConfigurationItem")
            .WithSummary("Link a configuration item to the work item. Needs workitems.update on the work item. Linking twice is fine.");

        workItem.MapDelete("/{itemId:guid}", CmdbEndpoints.Unlink)
            .WithName("UnlinkWorkItemConfigurationItem")
            .WithSummary("Remove a configuration item from the work item. Needs workitems.update on the work item.");

        return api;
    }
}
