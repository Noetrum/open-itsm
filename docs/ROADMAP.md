# Noetrum ITSM roadmap

This document describes where Noetrum is going, what has been built so far, and the design
decisions that shape the work. It is a living document: phases are updated as they land, and
the order of work inside a phase can change.

**Current status:** Phases 0 to 2 (foundation, incidents, knowledge and CMDB core) are complete, and the features of
Phases 3 (service catalog, problems and changes) and 4 (reporting and connectors) are built. Phase 3's remaining
accessibility checks come before the first release. Most of Phase 5 (discovery) and Phase 6 (SQL Server) is built; each
lists what's still to come. Phase 7 (everyday service desk features) is built, and Phase 8 (larger features) is next.

## Principles

These apply to every phase and every feature.

- **Security first.** Least privilege, deny by default, fail closed. Every endpoint declares a
  permission or an explicit anonymous exception, and a test fails the build if one doesn't. A new
  person gets only the Self-Service role; a new integration gets nothing.
- **API first.** The web app uses only the public, documented API. Anything the UI can do, an
  integration can do. The OpenAPI contract is committed and CI rejects unintended changes.
- **Integrations are first class.** Integration clients, scoped credentials, allow lists,
  webhooks and an event feed are core features, not add-ons.
- **Extensible by configuration, not code.** Administrators derive new types from core types,
  add fields, and attach rules. Derived types inherit fields, rules and lifecycle.
- **One condition language.** Rules, form logic, filters, views, SLA conditions and webhook
  subscriptions all use the same JSON Logic expressions, evaluated identically in C# and
  TypeScript (shared test vectors keep them in step) and translated to SQL where queries need it.
- **Everything is audited.** Changes to records and to configuration are written to an
  append-only audit log in the same transaction as the change.
- **Single tenant per deployment.** One organisation per installation keeps isolation simple.

## Architecture at a glance

| Concern | Choice |
| --- | --- |
| Runtime | .NET 10 modular monolith; each module owns a PostgreSQL schema |
| Database | PostgreSQL via EF Core and Npgsql; JSONB extension data. SQL Server 2022 as an alternative |
| Identity | Any OpenID Connect provider (Keycloak in the sample setup). Authorization lives in the app |
| Frontend | React, TypeScript, Vite, TanStack, with a client generated from the OpenAPI document |
| Rules | In-house JSON Logic evaluator (C# and TypeScript) plus a SQL translator |
| Background work | Transactional outbox; Quartz.NET for scheduled jobs and SLA sweeps |
| Workflows | Built-in approvals and ordered fulfilment tasks; Elsa 3 only if those prove too limited |
| Search | The database's full-text search behind one helper, so an external engine can be added |
| Dev and ops | .NET Aspire AppHost, OpenTelemetry, health checks, docker-compose reference deployment |

### Extensibility model

- **Base families** are shipped in code: `WorkItem`, `ConfigurationItem` and `Record`. Each
  family has one table with typed core columns, a type discriminator and a JSONB `ext` column.
- **Core types** (Incident, Service Request, Problem, Change, Task, Computer, Server, ...) derive
  from a family. **Admin-defined types** derive from any core or admin type, to any depth.
- **Statuses map to fixed state categories** (New, Active, Pending, Resolved, Closed), so SLA,
  reporting and core logic work with any custom lifecycle.
- An admin can mark an extension field as indexed; the app then creates a controlled expression
  index. This is the only runtime DDL.

### Rule kinds

All rules are metadata attached to a type and inherited by derived types. A derived type can
override or disable an inherited rule by its rule key.

| Kind | When it runs | What it can do | Phase |
| --- | --- | --- | --- |
| Field and form rules | Live in the form, and again on save | Default value, calculated value, required-when, read-only-when, visible-when, validation, dependent picklists | 1 |
| Before-save rules | Synchronously, inside the save transaction | Set fields, or reject the save with a message. No external side effects | 1 |
| After-save automation | Asynchronously from the outbox | Assign, set a field, add a note, notify, create a task, call a webhook | 1 |
| Scheduled rules | On a schedule; the condition is translated to SQL | The same actions as after-save automation | 2 |
| Commands | When an agent clicks a button | A predefined list of actions, optionally prompting for input | 3 |
| Start workflow | From any automation | Hands multi-step, long-running work to a workflow | 3 |

Safety rules for the engine:

- Rules run in a deterministic priority order.
- A loop guard tags rule-made changes; automation chains have a maximum depth and a rule never
  re-triggers itself.
- Every rule that changes a record leaves a trace on the record's timeline, and admins get a
  per-rule run log.
- A dry run shows what a rule would change on a record without saving.
- If a condition can't be evaluated, the rule fails closed: a validation counts as failed, a
  required-when counts as required, a read-only-when counts as read-only.

## Phases

### Phase 0: Foundation (complete)

- Solution layout, central package management, warnings as errors, analyzers, CI (build, test,
  format, migrations check, web lint, typecheck and tests, workflow linting).
- API conventions: `/api/v1`, Problem Details, cursor pagination, ETag and `If-Match` with
  PostgreSQL `xmin`, JSON Merge Patch, `Idempotency-Key`, OpenAPI document with a committed
  snapshot and Scalar reference.
- Expressions: C# JSON Logic evaluator with `changed` and `previous`, the TypeScript twin, shared
  test vectors and a SQL translator for filters.
- Persistence: module DbContexts, ordered migrations, audit interceptor with field-level JSON
  diffs, transactional outbox and dispatcher.
- Metadata module: types, inheritance, extension fields, required-when, validation rules with
  override by rule key, and record validation.
- People module: people and groups, mapped from OIDC claims on first sign-in.
- ServiceDesk module: work items with row-level security by scope, assignment rules and a
  default lifecycle.
- Access module: permission catalog, immutable built-in roles, custom roles with ETags, role
  assignments to people and groups, mandatory expiry on privileged assignments, separation of
  duties, bootstrap administrators.
- Integrations module: admin-managed CORS origin allow list and per-integration network (CIDR)
  allow lists.
- Hosting: the API serves the web app from the same origin, with a strict Content Security
  Policy and runtime configuration; forwarded headers only from configured proxies.
- Web app: OIDC sign-in, work item list and a form rendered from metadata that evaluates
  required-when and validation rules in the browser.
- Local environment: Aspire AppHost and docker-compose with PostgreSQL, Keycloak and Mailpit.

### Phase 1: Incident MVP (complete)

Built in milestones:

1. **Field, form and before-save rules** (built)
   - Rule kinds: default, calculated, read-only-when, visible-when, allowed options (dependent
     picklists) and before-save set fields. Rejecting a save is a validation rule, which runs on
     the final record, after before-save rules.
   - One server-side save pipeline: read-only check, defaults (create only), calculated values,
     before-save rules, calculated values again, then validation. A field can't be both
     calculated and set by a rule, so the second pass can't undo a rule.
   - Before-save rules may set extension fields and the work item's title, description,
     priority, assignment group and assignee (never status). Values are validated as if a caller
     sent them; rules act for the administrator, so they can route tickets the caller couldn't.
   - Rule-made changes are tagged with the rule in the audit trail (the timeline view arrives
     with milestone 5).
   - Get, update and delete rule endpoints with ETags; dry run with an unsaved draft rule.
   - The browser form runs the same engine live; shared vectors in `spec/rules` keep it in step.
2. **Per-type lifecycles and value lists** (built)
   - Value lists (`/api/v1/lists`): admin-managed values with a stable key, a label, a sort
     order, an active flag and an optional state category. Values are relabelled or deactivated,
     never removed, so stored records stay valid; a list in use can't be deleted. Built-in lists
     (such as `work_item_status`) are read-only.
   - Choice fields take their values from a list (`listKey`) or inline options. Records may keep
     an inactive value they already have but can't pick one anew; forms show labels.
   - Lifecycles (`/api/v1/types/{key}/lifecycle`): a status list, an initial status and allowed
     transitions, declared on a type and inherited by derived types. Work item types without one
     use the built-in default, which replaces the hard-coded lifecycle.
   - Every status has a state category. Categories of statuses a lifecycle uses can't change,
     so SLA and reporting stay consistent with stored records; add a status and deactivate the
     old one instead.
   - Configuration warnings for unreachable statuses and lifecycles that can never finish.
   - Business vocabularies (statuses, picklists) are value lists; code vocabularies stay enums
     that may gain values (see [API compatibility](../README.md#api-compatibility)).
3. **Automation module** (built)
   - After-save rules driven by the outbox on create, update and state change; a rule on a type
     applies to derived types. Conditions see the saved item and the event (changed fields,
     from and to status).
   - Actions: set fields (values may be expressions), assign, set status (through the
     lifecycle) and create a work item. Notes and notifications arrive with milestone 5,
     webhooks with milestone 4; webhook actions will only target webhooks an Integration Admin
     has registered.
   - Rules act as the system and are audited as `automation:<rule>`. Managing them needs the
     privileged `automation.manage` permission (built-in Automation Admin role), separate from
     the Configuration Admin's `rules.manage`.
   - Loop guard: a rule ignores its own changes, and chains stop after a configurable depth.
   - A run log per rule and work item; conflicts retry and resume after the last completed
     action. Testing runs against a sample record, never stored data.
   - Web: automation pages with a visual condition builder, an action editor and a tester.
4. **Integration clients and API** (built)
   - Integration clients (built): registered clients are the only source of service principal
     permissions; unregistered or disabled clients get none, and token claims can only narrow a
     client's grant. Granting permissions needs `roles.assign` (Security Admin); Integration Admins
     manage clients, networks, keys and rate limits. An integration can't change itself.
   - API keys (built): shown once, SHA-256 hashed, expiring within a year, revocable, optionally
     narrowed; keys carrying privileged permissions need `roles.assign_privileged` to issue.
   - Rate limiting (built): per client, per person and per address, with 429 and `Retry-After`.
   - Webhooks and event feed (built): thin CloudEvents (ids, types, statuses, changed field
     names) for clients holding `events.read`; Standard Webhooks HMAC signatures, conditions that
     fail closed, exponential retries, dead letters, a delivery log with redelivery, and an
     address check at connect time against server-side request forgery. A cursor-based pull feed
     serves the same events.
   - Typed endpoints and external ids (built): `/types/{key}/items` per type, a live OpenAPI 3.1
     document generated from current metadata, and upsert by external id namespaced per
     integration client (safe under concurrent upserts).
   - Webhook actions in automation: built in milestone 5 (see automation actions).
5. **Incident handling** (built)
   - Notes and timeline (built): append-only Public and Internal notes; a timeline merging notes with
     the audit history. Requesters see public notes and status changes; `workitems.read_internal`
     adds internal notes and every field change. Web: a work item page with the timeline and a
     note form that starts staff on Internal.
   - Notifications (built): a Notifications module turning work item events into in-app
     notifications and plain-text email over SMTP (STARTTLS), with per-kind email opt-out, retries
     and retention. Internal note text never leaves the system. Web: a notifications page with an
     unread count in the header.
   - SLA with business-hours calendars (built): calendars in IANA time zones with several working
     intervals a day, holidays and a 24x7 option; policies chosen at creation by type (including
     derived types), order and a JSON Logic condition that fails closed; response and resolution
     timers replayed from work item events (resolution pauses while Pending, reopening resumes
     it); a worker emitting `sla.warning` and `sla.breached` once per timer, re-checked against the
     current calendar; notifications to the assignee or group; the timers on the work item page
     and in the work item list, behind the item's read access; admin pages for calendars and policies.
   - Full-text search (built): `q` on the work item lists matches title, description and notes
     with web-search syntax (words, quoted phrases, `-exclude`, `or`) and finds items by number;
     internal notes match only where the caller may read them. Web: a search box on the list.
   - Automation actions (built): `AddNote`, `Notify` (requester, assignee and/or group, in the app
     and by email) and `CallWebhook` (one webhook whose owner opted in to `automation.webhook`,
     through the signed delivery pipeline). Notifications and webhook calls are queued with the
     run's progress, so each is sent exactly once. Web: editors for the new actions.
6. **Email to ticket** (built): Microsoft 365 mailboxes read through Graph, others over IMAP.
   New mail from a verified sender (DMARC by the receiving system, or Exchange-internal) who
   matches one active person raises an item for them. A reply with `[NUMBER]` in the subject adds
   the new text as a public note, if the sender is the item's requester. Includes a loop guard,
   an hourly limit per sender, an idempotent processing log with retention, and an advisory lock
   per mailbox. Administrators can view the log.
7. **Self-service portal** (built): `/portal` in the web app. A catalog of the concrete types under
   Incident ("Report an issue") and Service Request ("Request something"), including derived
   types; the type's form with its rules; "My requests" with status; a request page with the
   public timeline and replies. People with only the Self-Service role land there; staff keep the
   console and get a Portal link.

### Phase 2: Knowledge and CMDB core (complete)

- Knowledge articles (built): drafts by writers (`kb.draft`), published to staff (Internal) or
  everyone (Public) and retired by Knowledge Managers (`kb.publish`), with ranked full-text search.
  Web: a Knowledge page and help search in the portal. Markdown bodies (sanitized), drafts owned by
  their author, a review step, and revisions for published articles with history. Articles link
  to the work items they help with, and requesters see linked public articles in the portal.
  Categories come from an admin-edited value list.
- CMDB core (built): configuration items typed by Metadata (computers, servers, mobile devices, applications,
  cloud resources, certificates and more, and derived types, with validated extension fields and rules, owners,
  lifecycle dates and recovery targets); directed relationships; links from work items, respecting work item access; `cmdb.read`/`cmdb.manage` and a CMDB Manager role.
  Web: a CMDB page, item pages with relationships, and configuration items on work items; item forms
  edit the type's extension fields with its rules applied live. Integrations sync items by their own
  ids, and `ci.*` events reach clients that also hold `cmdb.read`, and CMDB Managers import CSV
  files, checked row by row and saved all or nothing (built).
- Saved views and scheduled rules (built), on the SQL translator: personal named filters of the work item list,
  with a filter bar on the Work items page, and automation rules that run every few minutes to hours on the items
  a filter matches, once per change. Filters can use relative dates (`ago`, `fromNow`).
- Working with lists (built): search by field (`type:incident`, `manufacturer:apple`), one-off bulk updates of work items and
  configuration items, each person's own columns with defaults set by administrators, and the change history on item pages.
- Inbound alert ingestion (built): Alertmanager, Azure Monitor, Datadog and generic JSON open incidents, one per
  firing episode, and resolve them when the alert clears. Integrations also upsert work items and configuration items
  in batches of 100.

- ITIL fields per type (built): incidents and service requests have category and subcategory
  (editable, dependent lists), channel, resolution code and notes; incidents add severity, impact,
  urgency and a major incident flag; requests add requested-for and a due date. The web app creates,
  shows and edits them, along with status and priority. Problems add root cause, workaround and a known
  error flag; changes add change type, risk, a planned window and implementation, backout and test plans.
- Change approval (built): admin-defined policies per change type with ordered stages (the team's approvers group,
  named group or person); ITIL defaults (standard pre-authorized; normal: team then CAB; emergency: ECAB); any
  one approver completes a stage, a rejection rejects; separation of duties; changes can't start work unapproved,
  and edits to what was approved need approval again. Web: an approvals panel on changes, an Approvals page for
  approvers, and a policy editor. Approvers and requesters are notified, and `workitem.approval_*` events
  reach integrations. Approvers of a stage left waiting are reminded daily, up to three times, and
  requests can expire after a configurable wait, leaving the change unapproved (built).
- Related work items (built): incident caused by problem, fixed by change, duplicate of, related to, with
  row-level security on both ends and a panel on the ticket page.

### Phase 3: Service catalog, problems and changes

- Catalog items with dynamic forms (built): items with their own questions, some shown only for certain answers, in a
  searchable portal catalog. Requests keep the questions and answers they were submitted with.
- Request approval (built): a policy per catalog item, asked for on submission, with the requester's manager as an
  approver source. People have a manager, set by administrators or read from Microsoft Entra ID by the
  Entra connector (Phase 4).
- Fulfilment tasks (built): an ordered list of tasks on a catalog item, opened one at a time once its request is
  approved, each for its own team. Workflow orchestration (Elsa) and a "start workflow" rule action only if tasks
  turn out not to be enough.
- Commands (built): admin-defined one-click edits per type, applied as the person clicking, optionally limited to
  roles, on one ticket or on many from the list. Configuration items have them too.
- Configuration packages (built): export and import configuration as one document, to promote it between
  environments or keep it as code: lists, types, fields, rules, lifecycles, SLAs, approval policies, the catalog,
  commands and automation. Groups, people and webhooks are named rather than identified by id. Imports add by
  default, or also update what differs (`mode=update`); either way they never delete and refuse the whole package
  on any conflict. A dry run reports drift.
- C# and TypeScript SDKs (built): `src/Noetrum.Client` and `web/packages/client`, generated from the OpenAPI document,
  with a release workflow that publishes both. The first release is still to come.
- Problem records linked to incidents (built in Phase 2, as related work items).
- Change requests with CAB approvals (built in Phase 2), a change calendar (built: by day, flagging
  overlapping windows) and risk assessment (built: questions as fields, scored by a
  set-fields rule).
- Accessibility (first pass built): the web app aims for WCAG 2.1 AA, the standard the ADA's
  web rule for state and local government names. Built: contrast checked by tests, page titles, a skip link, focus after
  navigation and on form mistakes, and layouts that work at 320 pixels wide. Still to come, before the first
  release: a manual pass with screen readers (NVDA, VoiceOver), automated browser checks in CI, and a published
  conformance report (VPAT).
- Light and dark themes (built): follows the operating system, or a choice kept in the browser. Keeping the choice
  with the person, so it follows them between devices, comes with other personal preferences if there's demand.

### Phase 4: Reporting and connectors (built)

- Read-only OData feed (Power BI, Excel) and dashboards (built): an OData feed of work items; a work item
  summary API and Dashboard page (open work by age, SLA attainment and overdue items, MTTR), scoped by
  `reports.read`.
- Teams, Slack, Jira, Intune and Entra connectors, built on the public API and event feed only. Intune and
  Entra also keep the CMDB current, through batch upserts and identification rules, without waiting for
  discovery in Phase 5. The Entra connector (built) reads people, managers, leavers and group memberships. It runs as its own process
  on a directory sync API that other directories can use too. The Intune connector (built) syncs computers, phones and
  tablets with their users, and notices devices that are gone. The Teams and Slack connector (built) posts ticket news to
  channels. The Jira connector (built) sends tickets to other teams' projects and shows the issue's status on the ticket.
- IMAP mailboxes for email to ticket (built, with MailKit).
- A system settings page (built), where administrators change limits such as links per ticket and the CSV export cap, with
  their own permission and an audit trail.
- Reminders before certificates, warranties and support contracts recorded in the CMDB expire (built), to the
  technical owner or support group.
- Configuration pages in the web app for types, fields, value lists, lifecycles and rules, with a dry run for rules (built).
- Grouping work item list results by status, state, priority, type, assignee or team (built).

### Phase 5: Asset discovery

Discovery keeps the CMDB current without manual entry. Customer environments differ (on-prem
networks, cloud-only fleets, segmented or air-gapped sites), so collection can be deployed in
several ways and mixed per environment:

- **On-prem collectors:** a service that runs inside the customer's network and scans it agentlessly
  (SNMP, WinRM/WMI, SSH, hypervisor and storage APIs). It only makes outbound connections to Noetrum,
  so no inbound firewall rules are needed, and can relay for networks that can't reach the server.
  Built so far: network devices over SNMP, Linux over SSH (with installed packages) and Windows over WinRM. Hypervisor and storage APIs and
  relaying are still to come.
- **Device agents:** lightweight agents for Windows, macOS and Linux that report hardware, software
  and configuration from the device itself, directly or through a collector. They suit laptops that
  are rarely on the corporate network. Built so far: enrolment, which gives every device a key that reports only itself,
  and an agent for hardware and installed software that the system's scheduler runs, with packages for Linux and an installer for Windows. Configuration,
  reporting through a collector, a macOS package, signing and updates are still to come.
- **Technology (decided):** the collector and agents are .NET single-file, cross-platform builds that
  share one discovery protocol over the public API. The protocol is built for hardware: devices are reported as
  facts, with a permission that allows nothing else, and so is the software installed on them.
- **API connectors:** no agent at all, for fleets already managed elsewhere (Jamf, Configuration
  Manager, AWS, Azure, GCP, VMware). Built so far: AWS, Azure and Google Cloud virtual machines, Jamf Pro and VMware vCenter. Intune and Entra come earlier, in Phase 4.
- **Security:** every collector and every fleet of agents is a registered integration client with a network
  allow list and a narrow discovery permission, and every device has a credential of its own. Scan credentials stay on
  premises and are never sent to the server. Agent builds and updates are signed, and the
  administrator controls when updates roll out.
- **Reconciliation:** identification rules (serial number, MAC address, cloud resource id) match
  findings to existing CIs through external ids and upsert. Source precedence decides which source
  owns which attribute, and CIs that stop being seen are flagged as stale rather than deleted.
  Built so far: batch upserts by external id, a last-seen time per synced item with a stale filter
  (`seenBefore`) in the API and the CMDB page, and identification rules per type that link unlinked
  items by their field values (refusing ambiguous matches), and an order of precedence per type that lets
  several integrations share an item and decides whose value wins, field by field.
- Everything is built on the public API and event feed, so customers and partners can write their
  own collectors.

### Phase 6: SQL Server support

SQL Server 2022 or later as an alternative to PostgreSQL, chosen with `Database__Provider`.

- Modules describe their tables once; `Noetrum.Persistence` adapts them (JSON as text, ids that sort by age, row
  versions) and holds both variants of every lock, queue, JSON filter and full-text search.
- SQL Server's migrations are in a project of their own, and the integration tests run on either database.
- Still to come: telemetry for its queries, and a measured look at its performance with many records (JSON filters
  have no index there).

### Phase 7: Everyday service desk features

What people expect of a service desk from the first day, in the order planned.

- **Attachments** on tickets (built), from the web app, the portal, the API and email. Kept in the database, behind an
  interface for other storage later. Malware scanning isn't included.
- **Watchers** (built): people who follow a ticket and hear about it without being its requester or assignee. Only people
  who can open the ticket, unless an administrator allows others. New files notify people too.
- **Satisfaction surveys** (built) when a ticket is resolved, with the results on the dashboard.
- **Service announcements** (built) in the portal and console, such as outages and planned maintenance.
- **Automatic assignment** (built) within a team, in turn or by open work.
- **Recurring tickets** (built) on a schedule, such as monthly checks.
- **Time tracking** (built) on tickets, with totals for reporting.
- **All fields on a configuration item's page** (built): it shows every field its edit page has, also those without a value.
- **Undo for bulk updates** (built) of tickets and configuration items. Each run is kept as one transaction, with the values it
  replaced. People with the bulk update permission can undo their own, and administrators anyone's. Values that
  have changed again since are left as they are and listed as skipped. Saved commands run on many items can be undone too.

### Phase 8: Larger features

Each needs a design of its own before work starts, and the order isn't settled.

- **Report and dashboard builder** (built): reports people put together, save and share, beyond the fixed dashboard. Anyone who
  sees a dashboard can make it their home page. They can be exported and imported, by how widely they're shared.
- **Choosing what's in a configuration package** (built), on export and on import.
- **Visual workflow designer** for approvals, tasks and automation that don't fit a simple list of steps.
- **CMDB impact map** (built): relationships drawn as a map, showing what an outage or a change affects.
- **Release management** (built): releases that group changes, with their plan and state.
- **Software licences** (built): entitlements compared with the software that discovery finds installed.
- **Contracts and purchasing** (built): suppliers, contracts and orders, linked to configuration items.
- **Translations** into Spanish, German and French. The portal and everything requesters and approvers see in the web app are built, and so are
  notifications and email, ticket lists, tickets, the CMDB, knowledge, releases, the change calendar, the dashboard, reports and the
  administration of processes (automation, SLAs, approval policies, the catalog and so on) and of data (types, value lists, list columns and
  configuration packages) and of the system (roles, people, groups, integrations, settings and the logs), with the server's explanations
  when it refuses something there. Administrators can translate their own fields and the values of value lists. The administration of the CMDB comes next, with the refusals only it shows.
- **Access log**: when each person signed in and from which IP address, for administrators and auditors. People sign in at the identity
  provider, so Noetrum records the first request of each sign-in, and attempts that fail there stay in the provider's own log. It needs
  a permission of its own, a limit on how long entries are kept, and the real address behind a reverse proxy.
- **Mobile app** for agents, approvers and requesters.
- **Live chat** (built) between requesters and agents, kept on the ticket.

### Phase 9: Importers from other ITSM tools

Importers move an organisation's records from its current tool into Noetrum. They come last, so they
can target a settled data model instead of being reworked as each phase adds to it. Which tools come first, and
how much history to bring across, is decided when the phase starts.

## Open items

Decisions that are deferred, to be revisited:

- **Permission cache.** Permissions are resolved per request today. A cache with invalidation
  will be considered when load requires it.
- **Removing inherited fields.** Proposal: derived types can't remove inherited fields, only
  hide them on forms.
- **Code-level extensions.** Proposal: rules and automation only for now; a plugin model later.
- **Agent updates.** The agent's packages are settled (deb, rpm and MSI, with a macOS pkg to come). How updates
  reach devices is still open.
- **Dry runs for the other connectors.** The Entra and Intune connectors could log what they would change in Noetrum and send nothing, as the
  inventory connectors do. Jira, Teams and Slack would also hold back the issues and messages they create. Not urgent: until then, they're
  tested with a Noetrum installation made for it.

## Contributing

If you want to help with an item on this roadmap, open an issue first so the design can be
agreed before work starts. See [CONTRIBUTING.md](../CONTRIBUTING.md).
