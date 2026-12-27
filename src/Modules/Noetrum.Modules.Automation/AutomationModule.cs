using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.Automation.Api;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Data;
using Noetrum.Persistence;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Automation;

/// <summary>
/// After-save automation: rules that react to work item events from the outbox and act as the rule
/// (set fields, assign, change status, create work items), with a loop guard and a run log.
/// </summary>
public static class AutomationModule
{
    public static IServiceCollection AddAutomationModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<AutomationDbContext>(configuration, AutomationDbContext.SchemaName, migrationOrder: 50);
        services.AddOptions<AutomationOptions>()
            .BindConfiguration(AutomationOptions.SectionName)
            .Validate(o => o.IsValid(), "Automation:MaxChainDepth must be 1 to 10, SchedulerPollInterval 5 seconds to 1 hour, MaxScheduledItemsPerRun 1 to 1000, and MaxScheduledCandidates at least MaxScheduledItemsPerRun and at most 10000.")
            .ValidateOnStart();

        services.TryAddSingleton(_ => JsonLogicEvaluator.CreateDefault());
        services.TryAddSingleton<AutomationEngine>();
        services.TryAddScoped<AutomationRuleService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IOutboxHandler, AutomationOutboxHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, AutomationSampleData>());
        services.TryAddScoped<ScheduledRuleRunner>();
        services.AddHostedService<AutomationScheduler>();
        return services;
    }

    public static IEndpointRouteBuilder MapAutomationEndpoints(this IEndpointRouteBuilder api)
    {
        // Rules change work items as the system, beyond their author's own access, so automation.manage is privileged.
        var automation = api.MapGroup("/automation").WithTags("Automation").RequirePermission(CorePermissions.AutomationManage);

        automation.MapGet("/rules", AutomationEndpoints.ListRules)
            .WithName("ListAutomationRules")
            .WithSummary("All automation rules, in the order they run.");

        automation.MapGet("/rules/{key}", AutomationEndpoints.GetRule)
            .WithName("GetAutomationRule")
            .WithSummary("An automation rule with its ETag.");

        automation.MapPost("/rules", AutomationEndpoints.CreateRule)
            .WithName("CreateAutomationRule")
            .WithSummary("Create an automation rule that runs after work items are saved.");

        automation.MapPut("/rules/{key}", AutomationEndpoints.UpdateRule)
            .WithName("UpdateAutomationRule")
            .WithSummary("Replace an automation rule's definition. Requires If-Match.");

        automation.MapDelete("/rules/{key}", AutomationEndpoints.DeleteRule)
            .WithName("DeleteAutomationRule")
            .WithSummary("Delete an automation rule. Requires If-Match. Its run log is kept.");

        automation.MapPost("/rules/test", AutomationEndpoints.TestRule)
            .WithName("TestAutomationRule")
            .WithSummary("Evaluate a saved or draft rule against a sample record. Nothing is changed.");

        automation.MapGet("/runs", AutomationEndpoints.ListRuns)
            .WithName("ListAutomationRuns")
            .WithSummary("The automation run log, newest first, optionally for one rule or work item.");

        automation.MapGet("/webhook-targets", AutomationEndpoints.ListWebhookTargets)
            .WithName("ListAutomationWebhookTargets")
            .WithSummary("Webhooks that CallWebhook actions may use: those subscribed to automation.webhook by their owners. No URLs or secrets.");

        return api;
    }
}
