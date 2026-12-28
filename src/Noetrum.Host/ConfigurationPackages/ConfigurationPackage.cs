using System.Text.Json.Nodes;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Modules.Sla.Application;

namespace Noetrum.Host.ConfigurationPackages;

/// <summary>
/// An environment's configuration as one document, to keep under version control or import into another environment.
/// Groups, people and webhooks have different ids in each environment, so they are named instead: groups by key,
/// people by email address and webhooks by name. Inside JSON Logic and other free-form JSON, <c>"@group:network"</c>
/// and <c>"@person:sam@example.com"</c> stand for their ids. An id is kept where there is no such name.
/// </summary>
/// <param name="FormatVersion">Always <c>1</c> for now; imports refuse versions they don't know.</param>
/// <param name="ValueLists">Admin-defined value lists. Like every section, <c>null</c> when it isn't included.</param>
/// <param name="Types">Types, and the fields, rules and lifecycles declared on them. Importing rules needs <c>rules.manage</c>.</param>
/// <param name="SlaCalendars">Needs <c>sla.manage</c>.</param>
/// <param name="SlaPolicies">Needs <c>sla.manage</c>.</param>
/// <param name="ApprovalPolicies">Needs <c>approvals.manage</c>. Only people can add or change them, not integrations.</param>
/// <param name="CatalogItems">Needs <c>catalog.manage</c>.</param>
/// <param name="Commands">Needs <c>metadata.manage</c>.</param>
/// <param name="AutomationRules">Needs <c>automation.manage</c>.</param>
/// <param name="CmdbCommands">Commands for configuration items. Needs <c>metadata.manage</c>.</param>
public sealed record ConfigurationPackage(
    int FormatVersion,
    IReadOnlyList<CreateValueListRequest>? ValueLists = null,
    IReadOnlyList<PackageType>? Types = null,
    IReadOnlyList<CreateSlaCalendarRequest>? SlaCalendars = null,
    IReadOnlyList<CreateSlaPolicyRequest>? SlaPolicies = null,
    IReadOnlyList<PackageApprovalPolicy>? ApprovalPolicies = null,
    IReadOnlyList<PackageCatalogItem>? CatalogItems = null,
    IReadOnlyList<CreateWorkItemCommandRequest>? Commands = null,
    IReadOnlyList<PackageAutomationRule>? AutomationRules = null,
    IReadOnlyList<CreateCiCommandRequest>? CmdbCommands = null);

/// <param name="Person">For <c>Person</c> stages: the approver's email address.</param>
public sealed record PackageApprovalStage(
    string Key,
    string Name,
    ApproverSource Source,
    string? GroupKey = null,
    string? Person = null,
    string? ApproverGroupSuffix = null);

/// <param name="CoreTypeKey"><c>change</c> (the default) or <c>service_request</c>. It can't change later.</param>
public sealed record PackageApprovalPolicy(
    string Key,
    string Name,
    string? Description = null,
    string? CoreTypeKey = null,
    string? ChangeType = null,
    bool IsActive = true,
    IReadOnlyList<PackageApprovalStage>? Stages = null);

/// <param name="AssignmentGroup">The key of the team that does it; left out for the team that handles the request.</param>
public sealed record PackageCatalogTask(string Title, string? Description = null, string? AssignmentGroup = null);

/// <param name="AssignmentGroup">The key of the team that handles requests.</param>
/// <param name="ApprovalPolicyKey">An active service request policy, in this package or already in the environment.</param>
public sealed record PackageCatalogItem(
    string Key,
    string Name,
    string? Summary = null,
    string? Description = null,
    string? Category = null,
    string? Icon = null,
    string TypeKey = "service_request",
    string? AssignmentGroup = null,
    int Priority = WorkItem.DefaultPriority,
    string? ApprovalPolicyKey = null,
    bool RequiresJustification = false,
    IReadOnlyList<CatalogQuestion>? Questions = null,
    int Order = 0,
    bool IsActive = true,
    IReadOnlyList<PackageCatalogTask>? Tasks = null);

/// <summary>One step of an automation rule, as the automation API takes it but with names instead of ids.</summary>
/// <param name="AssignmentGroup">Assign and CreateWorkItem: the group's key.</param>
/// <param name="Assignee">Assign and CreateWorkItem: the email address of a member of the group.</param>
/// <param name="Webhook">CallWebhook: the name of a webhook subscribed to <c>automation.webhook</c>.</param>
public sealed record PackageAutomationAction(
    ActionKind Kind,
    JsonObject? Assignments = null,
    string? AssignmentGroup = null,
    string? Assignee = null,
    string? Status = null,
    string? TypeKey = null,
    JsonNode? Title = null,
    JsonNode? Description = null,
    int? Priority = null,
    JsonObject? Ext = null,
    JsonNode? Body = null,
    string? Visibility = null,
    IReadOnlyList<NotifyRecipient>? Recipients = null,
    JsonNode? Message = null,
    string? Webhook = null);

public sealed record PackageAutomationRule(
    string Key,
    string Name,
    string TypeKey,
    IReadOnlyList<string> Triggers,
    IReadOnlyList<PackageAutomationAction> Actions,
    JsonObject? Condition = null,
    string? Description = null,
    bool IsEnabled = true,
    int Order = 0,
    AutomationScheduleDto? Schedule = null);
