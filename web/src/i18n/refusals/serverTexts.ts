// For refusals.test.ts, which compares the translated refusals with the texts in the server's code. Nothing else uses this.

/** Files, or folders, whose explanations agents, requesters and approvers meet. */
export const covered: readonly string[] = [
  "Noetrum.Api.Conventions/Idempotency/IdempotencyMiddleware.cs",
  "Noetrum.Expressions/Queries/JsonLogicFilter.cs",
  "Noetrum.Expressions/Queries/SearchText.cs",
  "Noetrum.Host/DuplicatePropertyExceptionHandler.cs",
  "Noetrum.Host/UnusableTextExceptionHandler.cs",
  "Noetrum.Host/ConfigurationPackages/",
  "Noetrum.Host/ReportFiles/",
  "Noetrum.Modules.Automation/",
  "Noetrum.Modules.Cmdb/",
  "Noetrum.Modules.Knowledge/",
  "Noetrum.Modules.Metadata/",
  "Noetrum.Modules.Notifications/Api/NotificationEndpoints.cs",
  "Noetrum.Modules.Notifications/Application/AnnouncementService.cs",
  "Noetrum.Modules.People.Contracts/",
  "Noetrum.Modules.People/Application/ListColumnService.cs",
  "Noetrum.Modules.ServiceDesk/",
  "Noetrum.Modules.Sla/",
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
  "Noetrum.Modules.EmailIntake/",
  "Noetrum.Modules.Integrations/",
  "Noetrum.Modules.Notifications/Application/",
  "Noetrum.Modules.People/Application/",
  "Noetrum.Modules.Settings/",
  "Noetrum.Modules.Cmdb/Application/CmdbSettings.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Batch.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Identification.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Import.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Precedence.cs",
  "Noetrum.Modules.Cmdb/Application/CmdbService.Synced.cs",
  "Noetrum.Modules.Cmdb/Application/DeviceFacts.cs",
  "Noetrum.Modules.Cmdb/Application/DiscoveryService",
  "Noetrum.Modules.ServiceDesk/Api/AlertEndpoints.cs",
  "Noetrum.Modules.ServiceDesk/Application/Alerts/",
  "Noetrum.Modules.ServiceDesk/Application/EscalationDeliveryService.cs",
  "Noetrum.Modules.ServiceDesk/Application/ServiceDeskSettings.cs",
  "Noetrum.Modules.ServiceDesk/Application/TypeApiDocument.cs",
  "Noetrum.Modules.ServiceDesk/Application/WorkItemIntake.cs",
  "Noetrum.Modules.ServiceDesk/Application/WorkItemService.Alerts.cs",
  "Noetrum.Modules.ServiceDesk/Application/WorkItemService.Batch.cs",
  "Noetrum.Modules.ServiceDesk/Application/WorkItemService.Types.cs",
];

/** In covered files, but only administrators meet them, on pages that are still in English. */
export const administrators: readonly string[] = [
  "This request already succeeded. Its response held a secret, which is shown only once and isn't stored. If you didn't receive it, revoke or rotate it and use a new Idempotency-Key.",
  "The highest score must be from {} to {}.",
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
  "Action kind {} is not supported.",
  "Work item {} changed while automation rule '{}' was updating it.",
  "Record is required.",
  "Event type must be one of: {}.",
  "Send the key of a saved rule, or a draft rule.",
  "List one or more of {}, each once; or schedule alone.",
  'Only scheduled rules (triggers ["schedule"]) take a schedule.',
  "A scheduled rule has the schedule trigger alone.",
  "Scheduled rules choose items with schedule.filter; leave the condition out.",
  "Scheduled rules need a schedule: everyMinutes and a filter.",
  "Unknown action kind.",
  "{} actions don't take {}.",
  "A run finishes in a final status.",
  "{} {}",
  "Approval policies are managed by people, not integrations.",
  "Approval policies cover changes ('change') or service requests ('service_request').",
  "Policies for service requests have no change type: catalog items name the policy they need.",
  "A stage is required.",
  "Source must be AssignmentGroup, TeamApprovers, Group, Person or RequesterManager.",
  "A question is required.",
  "Type must be one of {}.",
  "Give options or a value list, not both.",
  "The item is required.",
  "Use an icon name of lowercase letters, digits and hyphens.",
  "Choose service_request or a type derived from it.",
  "Say what to create.",
  "Leave out dates: they'd be the same on every ticket. Use dueAfterDays for when it's due.",
  "Say when to create it.",
  "Repeat by day, week or month.",
  "Use days of the week, such as Monday.",
  "Choose the one weekday it's created on.",
  "Weekdays are for repeating by week, or monthly with weekOfMonth.",
  "Choose the first (1) to fourth (4) or the last (-1) such weekday.",
  "Days of the month are for repeating by month.",
  "Choose off, in turn or least open.",
  "A 24x7 calendar has no working hours or holidays.",
  "Use a day of the week, such as Monday.",
  "Ask for at most {} work items at a time.",
  "The target must be positive.",
  "Choose information, maintenance or outage.",
  "Choose everyone or staff.",
  "Send the announcement's etag in If-Match.",
  "The initial status '{}' is in the {} category; new records must start open.",
  "'{}' is not a value of '{}'.",
  "'{}' moves to '{}', which is not a value of '{}'.",
  "'{}' can't move to itself.",
  "'{}' lists '{}' more than once.",
  "Only work item types have lifecycles; '{}' is a {} type.",
  "Unknown rule kind.",
  "{} rules need a condition.",
  "Only validation rules have a message.",
  "Only default and calculated rules have a value.",
  "Only set-fields rules have assignments.",
  "Only allowed-options rules have allowed options.",
  "Set-fields rules name their targets in assignments, not fieldKey.",
  "{} rules need a fieldKey.",
  "{} rules need a value.",
  "Allowed-options rules apply to choice fields only.",
  "List at least one option, each once.",
  "Only choice fields can use a value list.",
  "Use either options or listKey, not both.",
  "Choice fields need a listKey or between 1 and {} options.",
  "Only choice fields can have options.",
  "Reference fields need an existing referenceTypeKey.",
  "Only reference fields can have a referenceTypeKey.",
  "Only text fields can have a maxLength.",
  "maxLength must be between 1 and {}.",
  "Use either isRequired or requiredWhen, not both.",
  "Sections are {}.",
  "Mode must be 'add' or 'update'.",
  // What a built-in list is for; its page shows it through shipped().
  "Statuses of the default work item lifecycle.",
  // Found when the server starts, for its log.
  "Value list '{}' shadows a built-in list with the same key.",
  "Type '{}' shadows a built-in type with the same key.",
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
  "At most {} characters{}, without control characters.": [
    "At most 100 characters, without control characters.",
    "At most 100 characters, on one line, without control characters.",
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
  "'{}' {} but rule '{}' can hide it, so users may be unable to submit the form. Add a default, or make sure the field is visible whenever it is required.": [
    "'Site' is required but rule 'vip' can hide it, so users may be unable to submit the form. Add a default, or make sure the field is visible whenever it is required.",
    "'Site' can be required but rule 'vip' can hide it, so users may be unable to submit the form. Add a default, or make sure the field is visible whenever it is required.",
  ],
  "{} (set by rule '{}')": [
    "Title is required. (set by rule 'vip')",
  ],
};

/** Texts that end with an explanation of their own, so they don't read as a whole sentence in the code. */
export const introductions: readonly string[] = ["Action {} failed: {}", "The condition failed: {}", "The lifecycle of '{}' uses this list: {}"];

/** What ASP.NET Core calls a refusal that has no explanation. */
export const fromAspNet: readonly string[] = ["Forbidden", "Unauthorized", "Not Found", "Bad Request", "Conflict", "Too Many Requests", "An error occurred while processing your request.", "One or more validation errors occurred."];

/** Words that are filled in as a `{state}`, such as an article's or a kind of rule, or as one of several `{changes}`. */
export const words: readonly string[] = ["Draft", "InReview", "Published", "Retired", "approved", "rejected", "cancelled", "superseded", "expired", "Validation", "Default", "Calculated", "ReadOnly", "Visible", "AllowedOptions", "SetFields", "label of {key}", "new value {key}"];
