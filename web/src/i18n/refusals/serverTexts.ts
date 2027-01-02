// For refusals.test.ts, which compares the translated refusals with the texts in the server's code. Nothing else uses this.

/** Files, or folders, whose explanations agents, requesters and approvers meet. */
export const covered: readonly string[] = [
  "Noetrum.Api.Conventions/Idempotency/IdempotencyMiddleware.cs",
  "Noetrum.Expressions/Queries/JsonLogicFilter.cs",
  "Noetrum.Expressions/Queries/SearchText.cs",
  "Noetrum.Host/DuplicatePropertyExceptionHandler.cs",
  "Noetrum.Host/UnusableTextExceptionHandler.cs",
  "Noetrum.Host/ConfigurationPackages/PackageReferences.cs",
  "Noetrum.Host/ReportFiles/",
  "Noetrum.Modules.Cmdb/",
  "Noetrum.Modules.Knowledge/",
  "Noetrum.Modules.Metadata/Rules/",
  "Noetrum.Modules.Metadata/Validation/",
  "Noetrum.Modules.Notifications/Api/NotificationEndpoints.cs",
  "Noetrum.Modules.People.Contracts/",
  "Noetrum.Modules.People/Application/ListColumnService.cs",
  "Noetrum.Modules.ServiceDesk/",
];

/** Left in English: what only administrators meet, until their pages are translated, and what only integrations and logs see. */
export const notCovered: readonly string[] = [
  "Noetrum.Expressions/JsonLogicEvaluator.cs",
  "Noetrum.Expressions/OperatorRegistry.cs",
  // What's wrong with a hand-written JSON Logic filter, in terms of its operators.
  "Noetrum.Expressions/Queries/JsonLogicQueryTranslator.cs",
  "Noetrum.Host/",
  "Noetrum.Api.Conventions/",
  "Noetrum.Modules.Access/",
  "Noetrum.Modules.Automation/",
  "Noetrum.Modules.EmailIntake/",
  "Noetrum.Modules.Integrations/",
  "Noetrum.Modules.Metadata/Application/",
  "Noetrum.Modules.Metadata/Domain/",
  "Noetrum.Modules.Notifications/Application/",
  "Noetrum.Modules.People/Application/",
  "Noetrum.Modules.Settings/",
  "Noetrum.Modules.Sla/",
  "Noetrum.Modules.Cmdb/Application/CmdbSettings.cs",
  "Noetrum.Modules.Cmdb/Application/CiCommandService.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Batch.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Identification.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Import.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Precedence.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Synced.cs",
  "Noetrum.Modules.Cmdb/Application/DeviceFacts.cs",
  "Noetrum.Modules.Cmdb/Application/DiscoveryService",
  "Noetrum.Modules.ServiceDesk/Api/AlertEndpoints.cs",
  "Noetrum.Modules.ServiceDesk/Application/Alerts/",
  "Noetrum.Modules.ServiceDesk/Application/ApprovalPolicyService.cs",
  "Noetrum.Modules.ServiceDesk/Application/CatalogItemService.cs",
  "Noetrum.Modules.ServiceDesk/Application/EscalationDeliveryService.cs",
  "Noetrum.Modules.ServiceDesk/Application/RecurringTicket",
  "Noetrum.Modules.ServiceDesk/Application/ServiceDeskSettings.cs",
  "Noetrum.Modules.ServiceDesk/Application/TypeApiDocument.cs",
  "Noetrum.Modules.ServiceDesk/Application/WorkItemIntake.cs",
  "Noetrum.Modules.ServiceDesk/Application/WorkItemService.Alerts.cs",
  "Noetrum.Modules.ServiceDesk/Application/WorkItemService.Batch.cs",
  "Noetrum.Modules.ServiceDesk/Application/WorkItemService.Types.cs",
];

/** In covered files, but only administrators meet them. */
export const administrators: readonly string[] = [
  "At most {} questions.",
  "A question is required.",
  "The question key must be 2 to 63 lowercase letters, digits and underscores, starting with a letter.",
  "Another question already has the key '{}'.",
  "The question needs a label of at most {} characters.",
  "The help text can be at most {} characters.",
  "The label and help text must each be on one line, without control characters.",
  "Type must be one of {}.",
  "Give options or a value list, not both.",
  "Give 1 to {} options, or a value list.",
  "Each option needs text of at most {} characters, on one line.",
  "Each option may appear once.",
  "Show-when must name a question above this one.",
  "Show-when can only depend on a yes/no or choice question.",
  "Show-when needs at least one answer that shows the question.",
  "Show-when names '{}', which isn't an answer to '{}'.",
  "Approval policy '{}' does not exist.",
  "The highest score must be from {} to {}.",
  "Choose off, in turn or least open.",
  "This group has more than {} members, so its tickets can't be assigned automatically.",
  "Use 2 to 63 lowercase letters, digits and underscores, starting with a letter.",
  "There can be at most {} commands. Delete one first.",
  "A command with key '{}' already exists.",
  "Choose at most {} roles, or none for everyone who can update work items.",
  "The note can be at most {} characters.",
  "A name of at most {} characters, without control characters, is required.",
  "Order must be between 0 and {}.",
  "Choose a work item type (GET /api/v1/types). Actions apply to it and the types derived from it.",
  "Set at least one field, or give the action a note.",
  "No webhook named '{}' accepts automation calls here. Create it and subscribe it to automation.webhook first.",
  "Several webhooks here are named '{}'. Rename them so the name is unique.",
  "This request already succeeded. Its response held a secret, which is shown only once and isn't stored. If you didn't receive it, revoke or rotate it and use a new Idempotency-Key.",
];

/** In covered files, but only another client than this app can cause them, or they aren't refusals. */
export const clients: readonly string[] = [
  "Direction must be one of {}.",
  "Kind must be one of {}.",
  "Status must be one of {}.",
  "Use one of {}.",
  "Choose one of {}.",
  "Send either itemIds, or the list's conditions.",
  "Send either workItemIds, or filter and q.",
  "Only integrations can link external ids.",
  "'{}' is a {}; an item's type can't change.",
  "Nothing is linked to '{}' yet, so If-Match can't match.",
  "'{}' changed while it was being synced; send it again.",
  "External ids belong to integrations: call with an integration client's token or API key.",
  "External ids are 1-{} characters, without slashes, control characters or surrounding spaces.",
  "Limit must be between 1 and {}.",
  "limit must be between 1 and {}.",
  "Send the current ETag in If-Match.",
  "Send If-Match with the ETag from your last read of this work item.",
  "A purchase is required.",
  "Must be the next value of an earlier page.",
  "Audience must be Internal or Public.",
  "Only people have notification settings, and every kind must be a known one.",
  "Only people have notification settings, and the language must be one of {}.",
  "A column is a field's path of at most {} letters, digits, dots, dashes and underscores.",
  "Verdict must be Approved or Rejected.",
  "Use the number of a message, or 0.",
  "There's no such message.",
  // A note on the ticket, kept as it was written.
  "All fulfilment tasks are done. Resolve the request when nothing else is left.",
  "Choose Default, Overview or Dashboard.",
  "Name a dashboard for Dashboard, and only for that.",
  "Say what to report.",
  "visibility: Visibility must be Public or Internal.",
  "Unknown note visibility.",
  "Kind must be CausedBy, FixedBy, DuplicateOf or RelatedTo.",
  "'before' only pages the default order. Page a sorted list with 'cursor'.",
  "Unknown state category.",
  "{} must be 1-{} visible ASCII characters.",
  "Requests with {} are limited to {} bytes.",
  "Filter must be a JSON Logic expression.",
  "Level must be Everyone, Roles or All.",
  "Sharing must be Private or AsFile.",
];

/** Texts with parts that are sentences or words of their own, with what the server makes of them. */
export const composed: Readonly<Record<string, readonly string[]>> = {
  "The {} is already resolved or closed.": [
    "The change is already resolved or closed.",
    "The request is already resolved or closed.",
  ],
  "The {} is already approved.": [
    "The change is already approved.",
    "The request is already approved.",
  ],
  "Approval is already being requested for this {}.": [
    "Approval is already being requested for this change.",
    "Approval is already being requested for this request.",
  ],
  "You are the {}'s requester, creator, assignee or the person it is for, so you can't approve it.": [
    "You are the change's requester, creator, assignee or the person it is for, so you can't approve it.",
    "You are the request's requester, creator, assignee or the person it is for, so you can't approve it.",
  ],
  "{} is given by the team doing the work: assign the {} to a group first.": [
    "CAB is given by the team doing the work: assign the change to a group first.",
    "CAB is given by the team doing the work: assign the request to a group first.",
  ],
  "No one can give {}: {} has no active members other than the people the {} is for or who asked for approval.": [
    "No one can give Review: the assigned group has no active members other than the people the change is for or who asked for approval.",
    "No one can give Review: the assigned group has no active members other than the people the request is for or who asked for approval.",
    "No one can give Review: the group 'CAB' has no active members other than the people the change is for or who asked for approval.",
    "No one can give Review: the group 'CAB' has no active members other than the people the request is for or who asked for approval.",
    "No one can give Review: the person the policy names has no active members other than the people the change is for or who asked for approval.",
    "No one can give Review: the person the policy names has no active members other than the people the request is for or who asked for approval.",
  ],
  "{} must be text of at most {} characters{}.": [
    "Reason must be text of at most 200 characters.",
    "Reason must be text of at most 200 characters on one line.",
  ],
  "A {} article can't be {}.": [
    "A Draft article can't be retired.",
    "A Published article can't be published.",
  ],
  "{} {}.": [
    "Impact must be one of 1, 2, 3.",
    "Subcategory must belong to the chosen category.",
  ],
  "'{}' {}.": [
    "'impact' must be a whole number.",
  ],
  "'ext' must be an object of extension fields.": [
    "'ext' must be an object of extension fields.",
  ],
  "{} can't set {}. It may set: {}.": [
    "A command can't set 'typeKey'. It may set: priority, status.",
    "A bulk update can't set 'typeKey'. It may set: priority, status.",
  ],
  "'{}' only works as '{}:me'. {}": [
    `'watcher' only works as 'watcher:me'. To search for the words themselves, put them in quotes: "watcher:…".`,
  ],
  "'{}' has no value '{}'.{} {}": [
    `'status' has no value 'x'. To search for the words themselves, put them in quotes: "status:…".`,
    `'status' has no value 'x'. It can be new, closed and others. To search for the words themselves, put them in quotes: "status:…".`,
  ],
  "'{}:{}' matches more than {} names. Write more of the name.": [
    "'assignee:a' matches more than 1,000 names. Write more of the name.",
  ],
  "'{}' is yes or no, not '{}'. {}": [
    `'major' is yes or no, not 'x'. To search for the words themselves, put them in quotes: "major:…".`,
  ],
  "'{}' is a number, not '{}'. {}": [
    `'priority' is a number, not 'x'. To search for the words themselves, put them in quotes: "priority:…".`,
  ],
  "'{}' is a date: write it as 2026-12-31, today, 7d (the last 7 days) or +7d (the next 7 days), not '{}'. {}": [
    `'due' is a date: write it as 2026-12-31, today, 7d (the last 7 days) or +7d (the next 7 days), not 'x'. To search for the words themselves, put them in quotes: "due:…".`,
  ],
  "{} (set by rule '{}')": [
    "Title is required. (set by rule 'vip')",
  ],
};

/** What ASP.NET Core calls a refusal that has no explanation. */
export const fromAspNet: readonly string[] = ["Forbidden", "Unauthorized", "Not Found", "Bad Request", "Conflict", "Too Many Requests", "An error occurred while processing your request.", "One or more validation errors occurred."];

/** Words that are filled in as a `{state}`. */
export const words: readonly string[] = ["Draft", "InReview", "Published", "Retired", "approved", "rejected", "cancelled", "superseded", "expired"];
