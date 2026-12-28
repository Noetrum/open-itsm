using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.Sla.Api;
using Noetrum.Modules.Sla.Application;
using Noetrum.Modules.Sla.Contracts;
using Noetrum.Modules.Sla.Data;
using Noetrum.Persistence;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Sla;

/// <summary>
/// Service level targets: business-hours calendars, policies choosing response and resolution targets for new work
/// items, timers driven by work item events, and warnings and breaches emitted through the outbox.
/// </summary>
public static class SlaModule
{
    public static IServiceCollection AddSlaModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SlaDbContext>(configuration, SlaDbContext.SchemaName, migrationOrder: 70);
        services.AddOptions<SlaOptions>()
            .BindConfiguration(SlaOptions.SectionName)
            .Validate(o => o.IsValid(), "Sla settings are invalid: PollInterval 1s-10min, BatchSize 1-1000, WarningPercent 0-99 and OrphanEventRetention at least 1 day.")
            .ValidateOnStart();

        services.TryAddSingleton(_ => JsonLogicEvaluator.CreateDefault());
        services.TryAddScoped<SlaCalendarService>();
        services.TryAddScoped<SlaPolicyService>();
        services.TryAddScoped<WorkItemSlaService>();
        services.TryAddScoped<ISlaStatistics, SlaStatistics>();
        services.TryAddScoped<SlaTimerEngine>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IOutboxHandler, SlaOutboxHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, SlaSampleData>());
        services.TryAddSingleton<SlaBreachWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<SlaBreachWorker>());
        return services;
    }

    public static IEndpointRouteBuilder MapSlaEndpoints(this IEndpointRouteBuilder api)
    {
        var sla = api.MapGroup("/sla").WithTags("SLA").RequirePermission(CorePermissions.SlaManage);

        sla.MapGet("/calendars", SlaEndpoints.ListCalendars)
            .WithName("ListSlaCalendars")
            .WithSummary("All business-hours calendars, by key.");

        sla.MapGet("/calendars/{key}", SlaEndpoints.GetCalendar)
            .WithName("GetSlaCalendar")
            .WithSummary("A business-hours calendar with its ETag.");

        sla.MapPost("/calendars", SlaEndpoints.CreateCalendar)
            .WithName("CreateSlaCalendar")
            .WithSummary("Create a business-hours calendar: working hours in an IANA time zone and holidays, or 24x7.");

        sla.MapPut("/calendars/{key}", SlaEndpoints.UpdateCalendar)
            .WithName("UpdateSlaCalendar")
            .WithSummary("Replace a calendar's definition. Requires If-Match. Running timers use it from their next check.");

        sla.MapDelete("/calendars/{key}", SlaEndpoints.DeleteCalendar)
            .WithName("DeleteSlaCalendar")
            .WithSummary("Delete a calendar no policy or timer uses. Requires If-Match.");

        sla.MapGet("/policies", SlaEndpoints.ListPolicies)
            .WithName("ListSlaPolicies")
            .WithSummary("All SLA policies, in the order they're tried.");

        sla.MapGet("/policies/{key}", SlaEndpoints.GetPolicy)
            .WithName("GetSlaPolicy")
            .WithSummary("An SLA policy with its ETag.");

        sla.MapPost("/policies", SlaEndpoints.CreatePolicy)
            .WithName("CreateSlaPolicy")
            .WithSummary("Create an SLA policy: which new work items it applies to, its targets and its calendar.");

        sla.MapPut("/policies/{key}", SlaEndpoints.UpdatePolicy)
            .WithName("UpdateSlaPolicy")
            .WithSummary("Replace a policy's definition. Requires If-Match. Items already created keep their targets.");

        sla.MapDelete("/policies/{key}", SlaEndpoints.DeletePolicy)
            .WithName("DeleteSlaPolicy")
            .WithSummary("Delete an SLA policy. Requires If-Match. Items it applies to keep their timers.");

        // Any read scope passes here; the service asks ServiceDesk whether this caller may read this item.
        api.MapGet("/work-items/{id:guid}/sla", SlaEndpoints.GetWorkItemSla)
            .WithTags("SLA")
            .WithName("GetWorkItemSla")
            .WithSummary("The work item's SLA timers: target, business time used and left, paused, met or breached.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        api.MapGet("/work-items/sla", SlaEndpoints.ListWorkItemSla)
            .WithTags("SLA")
            .WithName("ListWorkItemSla")
            .WithSummary("The SLA timers of up to 100 work items, given as repeated id parameters. Items you can't read or that have no SLA are left out.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        return api;
    }
}
