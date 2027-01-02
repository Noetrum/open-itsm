# Noetrum ITSM

Coherent, open-source ITSM: one codebase, one rule engine, zero Franken-ware.

Noetrum is an open-source IT service management platform: incidents, requests, problems, changes,
knowledge and a CMDB, built around types that administrators extend and derive from, one business
rule language everywhere (JSON Logic), least-privilege RBAC, and an API-first design where the web
app uses nothing that integrations can't.

**Status:** early development. Phase 0 (the foundation) is complete and Phase 1 (Incident MVP) is in
progress; see the [roadmap](docs/ROADMAP.md). Not ready for production use.

**Help wanted:** most agents and integrations have never run against the real system, and the translations need a fluent reader. See
[how to help test](docs/TESTING.md) and [how to improve a translation](CONTRIBUTING.md#improving-a-translation).

## What's here

| Path | Contents |
|------|----------|
| `src/Noetrum.Host` | The API host (ASP.NET Core, .NET 10). Modules register themselves here. |
| `src/Modules/*` | Modular monolith: Access (roles), Audit, Automation (after-save rules), Cmdb (configuration items, relationships, work item links), EmailIntake (email to ticket), Integrations (clients, API keys, webhooks, event feed, allow lists), Knowledge (articles), Metadata (types, fields, rules, value lists, lifecycles), Notifications (in-app and email), People, ServiceDesk (work items), Settings (limits administrators change at runtime), Sla (business-hours calendars, policies and timers). Each owns a database schema. |
| `src/Noetrum.Migrations.SqlServer` | The SQL Server migrations of every module. PostgreSQL's are in the modules. |
| `src/Noetrum.Expressions` | JSON Logic evaluator and SQL translator used for rules and filters. |
| `src/Noetrum.Api.Conventions`, `Authorization`, `Persistence`, `SharedKernel`, `ServiceDefaults` | Shared building blocks: API conventions and idempotency, permissions, EF Core + audit + outbox, telemetry and health. |
| `src/Noetrum.AppHost` | .NET Aspire AppHost for local development. |
| `web/` | React web app, `packages/expressions` (the TypeScript twin of the evaluator) and `packages/client` (a typed TypeScript API client). |
| `src/Noetrum.Client` | A typed C# API client, generated from `api/openapi.v1.json` when it builds. |
| `api/openapi.v1.json` | The committed public API contract. CI rejects unintended changes. |
| `spec/expressions` | Shared test vectors both evaluators must pass. |
| `deploy/` | docker-compose environment, Dockerfile and the sample Keycloak realm. |
| `docs/` | Project documentation: the [administrator guide](docs/admin/README.md) and the [roadmap](docs/ROADMAP.md). |

## Getting started

You need the .NET 10 SDK, Node.js 24 with corepack, and Docker or Podman.

1. Start PostgreSQL, Keycloak and the API, either with Aspire (which also starts the web app) or
   with docker compose. Both are described in [`deploy/README.md`](deploy/README.md), along with
   the sample users.
2. With docker compose, start the web app yourself:

   ```bash
   cd web
   corepack enable
   pnpm install
   pnpm dev
   ```

3. Open <http://localhost:5173> and sign in, for example as `agent` (the password is the username;
   the sample realm is for local use only).

The API reference is served at <http://localhost:5080/scalar> when `ApiDocs:Enabled` is true
(the default in development).

## API compatibility

The v1 API only changes in ways existing clients can absorb. CI compares every pull request's
`api/openapi.v1.json` with the base branch using [oasdiff](https://github.com/oasdiff/oasdiff); a
breaking change needs a new API version (or, while v1 is pre-release, the `api-breaking-approved`
label).

**Enums are extensible.** Enum values in responses (for example `RuleKind`, `FieldType`,
`AuditActorKind`) can gain new members in any release, so clients must accept values they don't
recognise, for example by treating them as "other" rather than failing. Adding an enum value is
reported as a warning, not an error (`api/oasdiff-severity-levels.txt`). Removing or renaming one is
still breaking. Vocabularies that administrators manage, such as statuses and choice options, aren't
enums at all: they are strings validated against metadata.

## Integrations and network security

Integrations are first-class: anything the web app does goes through the same public API. Every
integration is a registered **integration client** (`/api/v1/integrations/clients`), and every change
is audited.

- **Clients and permissions.** A service principal gets Noetrum permissions only from its registered,
  enabled client; an unregistered or disabled client gets none, whatever its token says. Clients start
  with no permissions. Integration Admins (`integrations.manage`) register, disable and delete clients and
  set their rate limits, but granting permissions is a role assignment: `PUT
  /api/v1/integrations/clients/{clientId}/permissions` needs `roles.assign`, plus
  `roles.assign_privileged` to add or remove a privileged permission (a Security Admin holds both). If a
  token names Noetrum permissions in its `scope` or `roles` claims, only the overlap with the client's
  grant applies, so tokens can be down-scoped but never widened.
- **OAuth client credentials.** Register the client by the id its tokens carry (`azp`, `appid` or
  `client_id`). Changes it makes are audited under its token subject.
- **API keys** for tools that can't do OAuth: `POST /api/v1/integrations/clients/{clientId}/api-keys`
  returns the key once (`nk_<prefix>_<secret>`); only a hash is stored. Send it as `Authorization: Bearer
  nk_...`. Keys must expire within 365 days, can be revoked at once, and can be limited to some of the
  client's permissions. A key acts as its client (same permissions, networks and rate limit) and is audited
  as `client:<clientId>`. Issuing a key for a client with privileged permissions needs
  `roles.assign_privileged`, because whoever holds the key can use them.
- **No self-service.** An integration can't change its own client, network list or keys, so a leaked
  credential can't widen or renew itself. (It may revoke its own keys.)
- **Rate limits.** Requests to `/api` are limited per minute: per client (`Integrations:RateLimits:ClientPerMinute`,
  default 600, or the client's own limit), per person (`UserPerMinute`, 1200) and per address
  (per /64 network for IPv6) for unauthenticated calls, including failed API keys (`AnonymousPerMinute`, 120). Over the limit, the API
  answers 429 with `Retry-After`.
- **In the web app.** Integration Admins manage all of this on the **Integrations** page. That covers
  clients, allowed networks, allowed websites and API keys. It also covers permissions, for people who
  also hold `roles.assign`, and webhooks, with their delivery log and redelivery. New API keys and webhook
  secrets are shown once, then never again. Repeating one of those requests with the same `Idempotency-Key`
  returns 409, because the response isn't stored.

### Typed endpoints, external ids and the live OpenAPI document

- **Per-type endpoints.** `/api/v1/types/{typeKey}/items` lists, creates, reads and merge-patches work
  items of exactly that type, with the same permission and row-level checks as `/api/v1/work-items`.
- **Live OpenAPI.** `GET /api/v1/openapi/types.json` (signed-in users) is an OpenAPI 3.1 document
  generated from this installation's types: each type's extension fields with their JSON types,
  choices as enums, and lifecycle statuses. Point a client generator at it to get typed models; it
  changes when administrators add types or fields.
- **External ids and upsert.** `PUT /api/v1/types/{typeKey}/items/external/{externalId}` creates the
  item linked to an id from another system (201) or merge-patches it (200), so a sync job can send
  the whole record every time. Ids are namespaced by the calling integration client, so one
  integration can't claim or overwrite another's links, and only integrations can use them.
  `If-None-Match: *` only creates; `If-Match` only updates that version. Concurrent upserts of one id
  create one item. `GET .../external/{externalId}` finds it again, and
  `GET /api/v1/work-items/{id}/external-refs` lists an item's links.
- **Batch upsert.** `POST /api/v1/types/{typeKey}/items/external` with `{"items": [{"externalId", "item"}]}`
  upserts up to 100 items at once, each as the `PUT` above without preconditions. Entries succeed or fail on their
  own and the 200 response gives each one's outcome (`Created`, `Updated`, or `Failed` with errors by field), so a
  sync job retries only the failures. An external id may appear once per batch.

### Webhooks and the event feed

Work item events (`workitem.created`, `workitem.updated`, `workitem.state_changed`,
`workitem.note_added`, `workitem.attachment_added`, and `workitem.approval_requested`, `workitem.approval_decided` and
`workitem.approval_completed` with the approval id, status and stage but not who approves) and automation calls (`automation.webhook`, sent only to the webhook a rule
names and left out of the event feed) are published as [CloudEvents 1.0](https://cloudevents.io/) JSON. They're thin: ids, types, statuses and the
names of changed fields, never field values, so receivers fetch what they need through the API
with their own permissions. Only clients holding `events.read` get events, by either route.
Configuration item events (`ci.created`, `ci.updated`, subject `configuration-items/{id}`) also need
`cmdb.read`; the feed leaves them out for callers without it and answers 403 if asked for them.
Syncs that change nothing raise no event. Event types may grow, so ignore types you don't know.

- **Event feed.** `GET /api/v1/events?after=<cursor>&limit=&types=` returns events in order with a
  `cursor` for the next call (start from 0). Events appear a couple of seconds after they happen
  (`Integrations:Events:SettleDelay`) so a cursor never skips one that committed late, and are kept
  for 30 days (`Integrations:Events:Retention`).
- **Webhooks.** Integration Admins subscribe a client to event types at
  `/api/v1/integrations/webhooks`, optionally with a JSON Logic condition over the event (`type`,
  `subject`, `data`). A condition that can't be evaluated sends nothing. Each request is signed in the
  [Standard Webhooks](https://www.standardwebhooks.com/) format: `webhook-id` (the same on every
  retry, for de-duplication), `webhook-timestamp` and `webhook-signature` (`v1,` + base64
  HMAC-SHA256 of `id.timestamp.body`, keyed with the `whsec_` secret shown once at creation or
  rotation). Check the signature in constant time and reject old timestamps. Secrets are encrypted in the
  database with `Integrations:Webhooks:SecretKey`, which the app needs to start.
- **Delivery.** Any 2xx is success. Failures are retried with exponential backoff (30 seconds
  doubling to 6 hours, `Integrations:Webhooks:*`) and dead-lettered after 8 attempts, or at once on
  410 Gone. `GET .../webhooks/{id}/deliveries` shows each attempt's status and error, and
  `POST .../deliveries/{deliveryId}/redeliver` sends one again. Pending deliveries stop if the webhook
  is disabled or the client loses `events.read` (or `cmdb.read`, for configuration item events).
- **Server-side request forgery protection.** Webhook URLs must be `https://`, without credentials.
  Private, loopback, link-local (including cloud metadata), carrier-grade NAT and reserved addresses
  are refused, checked on the address actually connected to, so DNS can't be used to get around it.
  Redirects aren't followed and no proxy is used. Operators can allow internal receivers with
  `Integrations:Webhooks:AllowedPrivateNetworks` (CIDR ranges).

Integration Admins also control two allow lists at runtime, through `/api/v1/integrations/*`:

- **Allowed networks, per integration client.** Client-credentials tokens are rejected unless the
  caller's address is in a range allowed for that client id (`azp`/`appid`/`client_id`). With no ranges,
  the client can't call at all; `0.0.0.0/0` and `::/0` must be added explicitly to allow any address. An
  integration can't change its own list. People signing in through the web app aren't affected.
- **Allowed browser origins (CORS).** Empty by default. Only exact `https://` origins, no wildcards,
  and callers still need a token and permissions. The web app is served from the API's own origin and
  never needs an entry.

Behind a reverse proxy, list it in `ForwardedHeaders:TrustedProxies` so the API sees real client
addresses. `X-Forwarded-For` from anyone else is ignored.

## Roles and access

Access is deny-by-default. People get permissions only from roles. Built-in roles cover least-privilege
duties, such as Agent, Team Lead, Service Desk Manager, Configuration Admin, Approval Policy Admin,
Integration Admin, Security Admin, Settings Admin and Auditor. A role can come from a sign-in group (`Security:GroupRoleMappings`) or from a role
assignment to a person or group. Scoped permissions say which records they cover: `Own`, `Assigned`,
`Group` or `All`.

- **Custom roles** (`/api/v1/roles`, `roles.manage`) are built from explicit grants or copied from
  another role. Built-in roles can't change.
- **Assignments** (`/api/v1/role-assignments`, `roles.assign`) can expire. Privileged roles need an
  expiry, and assigning them also needs `roles.assign_privileged`.
- **In the web app**, people with `roles.read` see the **Roles** page: every role and its grants, and
  who holds which role. Security Admins edit custom roles there, assign and revoke roles, and manage
  groups and their manual members (`groups.manage`). Changing the members of a group that holds a
  privileged role also needs `roles.assign_privileged`.

## Business rules

Administrators with `rules.manage` attach rules to a type through `/api/v1/types/{key}/rules`;
derived types inherit them and can override or disable one by its rule key. Conditions and values
are JSON Logic.

| Kind | Effect |
| --- | --- |
| `Validation` | The save is rejected with `message` unless the condition holds. |
| `Default` | On create, fills an empty field with `value`. |
| `Calculated` | The field is always `value`; callers can't set it. |
| `ReadOnly` | While the condition holds, callers can't change the field. |
| `Visible` | Form hint: show the field while the condition holds. Not a security control. |
| `AllowedOptions` | While the condition holds, a choice field accepts only `allowedOptions`. |
| `SetFields` | Before save, sets each path in `assignments` (e.g. `priority`, `ext.severity`). Not `requestedForId`: it lets that person read the ticket. |

Every save runs them in a fixed order (read-only check, defaults, calculated, set fields,
calculated, validation), each rule at most once, so rules can't loop. A rule that fails to
evaluate blocks the save rather than being skipped. Changes a rule makes are tagged with its key in
the audit trail. `POST /api/v1/types/{key}/rules/dry-run` tries a draft rule on a sample record
without saving anything.

`GET /api/v1/types/{key}` also lists configuration `warnings`, such as a required field that a
visibility rule can hide and that has no default. Warnings never block saving. Forms don't submit
values of hidden fields; edits leave them out of the patch, so stored values are kept.

## Value lists and lifecycles

Statuses, picklists and similar business vocabularies are value lists, managed by administrators
with `metadata.manage` through `/api/v1/lists`. Each value has a stable `key` (stored on records), a
`label` (shown to people), a sort order and an `isActive` flag. Values can be relabelled, reordered
or deactivated but never removed, and a list that a field or lifecycle uses can't be deleted. Built-in
lists such as `work_item_status` are read-only: to change one, create your own list and point fields
or lifecycles at it.

A choice field takes its values from a list (`listKey`) or from inline `options`. A record can keep a
deactivated value it already has, but can't choose one.

Fields and values can have `translations`, by language (`en`, `es`, `de`, `fr`): `{"de": {"label": "Standort", "description": "...",
"options": {"hq": "Zentrale"}}}` on a field, `{"de": "Zentrale"}` on a value. The web app shows them; the API's own texts stay as
written. In an update, leaving `translations` out keeps the saved ones and `{}` removes them.

`POST /api/v1/lists/{key}/rename` with `{"key": "new_key"}` (and the list's ETag in `If-Match`) changes
an admin-defined list's key. Fields and lifecycles that use the list move with it; records store value
keys, not list keys, so they don't change. Lists behind built-in fields keep their keys.

### Upgrades and built-in list keys

Releases can add built-in lists and values (seeded by database migrations). If one of your lists already
has a key a new release needs, the upgrade stops at startup before changing anything. The log names
each clash (event 2003), for example `metadata.value_lists: key = 'change_risk' … is already used by the
existing row …`. The database is untouched, so the previous version still runs. Start it, rename your list,
then upgrade again. Every module is checked before any of them migrates, so the database is never left
half upgraded. To avoid clashes, give your own lists keys that a built-in list is unlikely to use, such as a
prefix for your organization (`acme_risk`).

Some built-in rows can't come from migrations: new values in lists an earlier release created (such as
`alert_cleared`) and new defaults for seeded policies nobody edited. They're added at startup after
migrations, keeping anything an administrator already has. With `Database:ApplyMigrationsOnStartup`, that
happens on its own. If a deploy step applies migrations instead, set `Database:RunStartupSeeds=true`: the
seeds then run on any start where no migration is pending (otherwise event 2005 or 2006 warns they were
skipped).

A lifecycle is declared on a type with `PUT /api/v1/types/{key}/lifecycle`:

```json
{
  "statusListKey": "security_statuses",
  "initialStatus": "triage",
  "transitions": { "triage": ["investigating"], "investigating": ["contained", "closed"] }
}
```

Derived types inherit it; `DELETE` reverts to the inherited one. Work item types without a lifecycle
use the built-in default (new, in progress, on hold, resolved, closed). Every status in a lifecycle's
list needs a state category (`New`, `Active`, `Pending`, `Resolved`, `Closed`), which SLA, reporting
and resolution timestamps rely on. Those categories are fixed once a lifecycle uses the list: to
recategorise a status, add a new one and deactivate the old. A work item left in a status its new
lifecycle doesn't have can move to any active status, so it can always be repaired.

## Audit log

Every change to an audited record is logged, with what changed, who made it, and how. "How" covers the
API, a business rule, an automation rule or an email. People with `audit.read` (the Auditor role) can
search the log with `GET /api/v1/audit`, newest first. Filter by `entityType` and `entityId`, `actorId`,
and a time range: `from` (inclusive) and `to` (exclusive), in any offset. The web app's **Audit** page does
the same and links to work items, configuration items and articles.

## Configuration packages

Configuration can be copied between environments, such as from test to production, or kept under version
control. `GET /api/v1/metadata/package` exports it as one JSON document, and
`POST /api/v1/metadata/package/import` imports one; add `?dryRun=true` to only see what would happen. The web
app's **Packages** page does both, and lets people choose the entries to include. Both need `metadata.manage`, and each section the permission its own
endpoints need:

| Section | Holds | Also needs |
| --- | --- | --- |
| `valueLists` | Admin-defined value lists | |
| `types` | Types, and the fields, rules and lifecycles declared on them, built-in types included | `rules.manage` to import rules |
| `slaCalendars`, `slaPolicies` | Service levels | `sla.manage` |
| `approvalPolicies` | Approval policies | `approvals.manage` |
| `catalogItems` | Service catalog items | `catalog.manage` |
| `commands`, `cmdbCommands` | Commands for work items and for configuration items | |
| `automationRules` | Automation rules | `automation.manage` |

An export holds every section the caller may manage, and the others are `null`. Ask for certain ones with
`?sections=slaPolicies&sections=catalogItems`; asking for or importing one without its permission is a 403,
dry runs included. Entries are in key order, so exports compare well.

### Names instead of ids

Groups, people and webhooks have different ids in each environment, so a package names them:

- Groups by key, people by email address and webhooks by name, in fields such as `assignmentGroup`.
- `"@group:network"` and `"@person:sam@example.com"` inside conditions, filters, rule values and command
  patches.

Whatever a package names must already exist where it's imported. A person must be active, with an email
address the identity provider verified and nobody else shares. Exports only show email addresses to callers with
`people.manage`, as the people API does. Without it, or for people who couldn't be found by their address, the
export keeps the id, which only works in the same environment. Ids of anything else in a condition, such as a
configuration item, are kept as they are too.

### What an import changes

Imports only add things:

- Entries the target doesn't have are created.
- Lists the target already has gain new values and take the package's labels. Nothing else about an
  existing list or value changes: values are never removed, deactivated, moved or recategorized.
- An entry that exists with a different definition is a conflict and is never overwritten.

Add `?mode=update` (the **Update existing definitions** option in the web app) to also change what the
API can change. A dry run in this mode lists each change:

- An existing list takes the package's name, description and, for each value the package lists, its
  label, order, active flag, state category and parent. Values the package leaves out stay as they are.
  The checks the list update endpoint makes still apply, such as a lifecycle still needing its statuses.
- An existing rule takes the package's definition. Its kind can't change; that is still a conflict.
- An existing lifecycle takes the package's status list, initial status and transitions.
- Existing SLAs, approval policies, catalog items, commands and automation rules take the package's
  definition, including whether they're active. The core type an approval policy covers can't change.
- What a type is derived from, and what a field holds (its type, value list or referenced type), can't change once created,
  so differences there are still conflicts. Options can't be removed from a field, nor its longest text shortened.
- Nothing is ever deleted. `mode` is `add` (the default) or `update`; anything else is a 400.

Each entry is checked as the API call that creates it would be, against the configuration as it will be after
the entries before it, wherever they appear in the package: an SLA policy can use a calendar from the same
package. The report lists every entry as created, updated, unchanged, conflicting or invalid. If any entry
conflicts or is invalid, nothing is imported and the response is 422 with the same report. Otherwise
everything is saved in one transaction. A package holds at most 200 lists, 500 types, 2,000 fields, 2,000 rules
and 500 entries in each other section.

### From a pipeline

An integration client with the permissions above can import a package from version control, and find out
whether an environment has drifted from it: any entry a dry run doesn't call `Unchanged` differs.

```bash
curl --fail-with-body -X POST "$NOETRUM_URL/api/v1/metadata/package/import?mode=update&dryRun=true" \
  -H "Authorization: Bearer $NOETRUM_API_KEY" -H "Content-Type: application/json" \
  --data @configuration.json | jq '.items[] | select(.outcome != "Unchanged")'
```

Integrations can check approval policies this way but never add or change them. A person has to import those,
so export them to a file of their own.

## ITIL fields

Incidents, service requests, problems and changes have built-in fields beyond title, description and
priority. They differ by type, and derived types inherit them from their core type:

| Field | Incident | Service request | Problem | Change |
|-------|----------|-----------------|---------|--------|
| `category` | ✓ | ✓ | ✓ (incident categories) | ✓ |
| `subcategory` | ✓ | ✓ | ✓ | |
| `channel` (phone, email, portal, chat, walk-in, monitoring, integration) | ✓ | ✓ | | |
| `severity` (1 Critical to 4 Low), `majorIncident` | ✓ | | | |
| `impact` (1 High to 3 Low) | ✓ | | ✓ | ✓ |
| `urgency` (1 High to 3 Low) | ✓ | | ✓ | |
| `requestedForId`: who the request is for; they can see it like its requester | | ✓ | | |
| `dueAt` | | ✓ | | |
| `rootCause`, `workaround`, `knownError` | | | ✓ | |
| `changeType` (standard, normal, emergency), `risk` (1 High to 3 Low) | | | | ✓ |
| `plannedStartAt`, `plannedEndAt` (the end can't be before the start) | | | | ✓ |
| `implementationPlan`, `backoutPlan`, `testPlan` | | | | ✓ |
| `resolutionCode` and `resolutionNotes` (fulfilment code on requests, closure code on changes) | ✓ | ✓ | ✓ | ✓ |

- Values for fields a type doesn't have (severity on a request) are refused. `GET /api/v1/types/{key}`
  lists a type's `coreFields` with their choices; work items return them under `itil`.
- Categories, subcategories, channels, change types and resolution codes are value lists seeded with starter values.
  Administrators edit them like any list (`/api/v1/lists/incident_category` and so on). Subcategory
  values name their category in `parentKey` and must match the chosen category. These lists can't be
  deleted while the built-in fields use them.
- A resolution code is required when an item moves to a Resolved or Closed status, and
  can't be cleared while it stays there.
- Email intake records the channel as email, and integrations as integration. Priority stays manual.
- Rules can set the fields, and filters can query them.
- In the web app, the new-item form asks for them (the portal asks only for category and subcategory, and
  records the channel as portal). A work item's page shows them, and people with `workitems.update` can
  edit status, priority and the fields there. Picking requested-for needs `people.read`; changing the
  assignment group and assignee also needs `workitems.assign`.

## Related work items

Work items link to each other with `POST /api/v1/work-items/{id}/relations` (`kind` and `targetId`):

- `CausedBy`: an incident caused by a problem.
- `FixedBy`: an incident or problem fixed by a change.
- `DuplicateOf`: the same issue reported twice (same kind of item).
- `RelatedTo`: any other connection; it reads the same from both items.

Adding needs `workitems.update` on the item and read access to the other one. Each item lists its
relations from both ends (`GET .../relations`), showing only those whose other item the caller can read.
Either item can remove a relation. An item can have at most 200.

A related problem's `workaround` and `knownError` flag come with the relation. An incident caused by a
known error then shows the workaround on its page, where the person working it sees it.

## Escalations

A work item can be sent to another team's tracker, such as a Jira project
([Jira connector](docs/admin/jira-connector.md)). `POST /api/v1/work-items/{id}/escalations` takes a `destinationId`
(from `GET /api/v1/escalation-destinations`), a `title` and a `description`; that text is all the other team gets, with
the item's number and a link. It needs `workitems.escalate` on the item. `GET` on the same path lists the item's
escalations with the issue's key, link and status, for callers with `workitems.read_internal` on it.

- An item can be sent at most 20 times, and can't be waiting twice for the same destination.
- A waiting escalation can be withdrawn (`POST .../escalations/{escalationId}/cancel`).
- When the issue is finished, or the other system refuses it, the item gets an internal note. Its status doesn't change.

Integrations with `escalations.deliver` do the sending, through `/api/v1/escalations`: they offer destinations, collect
what's pending, and report the issue and its status. Each reaches only what was sent to its own destinations, and the
permission gives no access to work items.

## Change approval

Changes that need approval can't start work (move to an Active or Resolved status) until they're
approved. This is enforced on every save, including rules and automation. Closing (cancelling) a change
never needs approval.

**Policies** (`/api/v1/approval-policies`, `approvals.manage`: the privileged Approval Policy Admin role,
assigned with an expiry like other privileged roles) say which change types need approval and the stages
it goes through. Only people change them (integrations get 403), so
an integration that can update changes can't remove the approval they need. The defaults follow ITIL change enablement:

| Change type | Approval |
|-------------|----------|
| `standard` | None: standard changes are pre-authorized |
| `normal` | The team doing the work (members of the assignment group's approvers group, keyed `{team}-approvers`), then the change advisory board (group `cab`) |
| `emergency` | The emergency change advisory board (group `ecab`) |

Create the `cab` and `ecab` groups, and an approvers group for each team that makes normal changes
(`network-approvers` for the `network` team), or edit the policies, before requesting approval. A stage's
approvers are the members of a named group, one named person, or the team doing the work: `TeamApprovers`
with an `approverGroupSuffix` (a hyphen or underscore first, such as `-approvers`) takes the members of the
group whose key is the assignment group's key plus the suffix, so only the people each team chooses decide;
`AssignmentGroup` takes any member of the assignment group. A team with no approvers group can't be asked
(the request is refused and names the group to create). The seeded normal change policy moves to
`TeamApprovers` with `-approvers` when startup seeds run (see [Upgrades and built-in list keys](#upgrades-and-built-in-list-keys)), unless an administrator already edited it. A policy can have up to 5 stages, and only one active policy may cover each change type,
which must be an active value of the `change_type` list. Anyone who can update a change can route it to
another group before asking for approval, so an assignment-group stage lets the requester choose its
approvers: give high-risk change types a named group or person stage too (the defaults end with the
CAB).
A change with no change type can't start work while any policy is active, so unclassified changes
can't skip approval.

**Requests.** `POST /api/v1/work-items/{id}/approvals` (needs `workitems.update` on the change) asks
for approval under the matching policy. Every stage's approvers are fixed at that point, so later
edits to group memberships don't change it. The change's requester, its creator, the person it's for,
its assignee and whoever asks for approval are never its approvers. Each person decides at most one
stage of a request, so someone in both the team and the CAB can't give both approvals. Service accounts
are never approvers. If a stage would have no approvers, the request is refused. Whoever becomes
involved in the change later can't decide it either. There can be one pending request per change, and the requester can
withdraw it (`POST .../approvals/{approvalId}/cancel`).

**What an approval covers.** An approval is for the change as it was and the policy as it was.
Editing the title, description, plans, planned window, risk, impact, change type or assignment group
supersedes pending and approved requests (status `Superseded`), so approval is needed again. Once
work has started, those fields are fixed. Move the change back to a status before work starts to edit
them. Editing a policy, or deleting and recreating it, means approvals given under the old version no
longer count.

**Decisions.** Stages run in order. One approval completes a stage. One rejection rejects the whole
request and needs a comment. Deciding needs `workitems.approve` (Team Leads, Service Desk Managers and
the Change Approver role for CAB members) and being one of the current stage's approvers:
`POST .../approvals/{approvalId}/decisions` with `{"verdict": "Approved" | "Rejected", "comment": "…"}`.
Group membership alone doesn't let someone decide: give the members of approving groups a role with
`workitems.approve`, or a stage can stall until the request is withdrawn. Roles can come from sign-in
groups, so Noetrum can't check this when approval is requested.
Approvers of a stage that has waited a day are reminded (in the app and by email, as
`ApprovalReminder` notifications), again each further day, at most three times per stage
(`Approvals:ReminderAfter`, `Approvals:MaxReminders`; 0 turns them off). Reminders change nothing about
the approval and aren't sent to integrations. `Approvals:RunReminders` turns them off in a process.
Set `Approvals:ExpireAfter` (1 hour to 90 days; off by default) to end requests whose stage waits
that long without a decision: the approval becomes `Expired` (`workitem.approval_completed`), the
change stays unapproved, and the requester and assignee are told to request it again. A stage due to
expire isn't reminded first. Expiry runs on the reminder poll, so `Approvals:RunReminders=false` turns
it off in that process too. When you first turn it on, every request already waiting longer expires
on the next polls (100 at a time); requests made before stage clocks were recorded count from when
they were requested.
`GET /api/v1/approvals/mine` lists approvals waiting for the caller, with the change's plans, window
and risk. Approvers who can't otherwise read the change (CAB members) see only that and the approvals
they're named on. Events: `workitem.approval_requested`, `workitem.approval_decided` and
`workitem.approval_completed`.

In the web app, changes show their approvals and a request button, approvers decide from
**Approvals**, and policy managers edit policies and their stages under **Approval policies**. Picking
groups and people by name there needs `people.read`; without it, the form takes group keys and
person ids.

**Catalog requests.** A policy with `coreTypeKey` `service_request` covers requests for the
[catalog items](#service-catalog) that name it. Approval is requested as the request is submitted, and work can't start until
it's given. Its stages can use every approver source, including `RequesterManager`: the manager recorded for the person
the item is for (`PUT /api/v1/people/{id}/manager`, `people.manage`), or the next manager up when that one is involved.
A manager needs no role to decide. An approval already given stays valid when the policy is edited; editing the
description, justification or requested-for person supersedes it.

**Changes** in the web app is a change calendar: changes with a planned start and end, a week or four
weeks at a time, day by day, with windows that overlap each other flagged as possible conflicts. It
reads the work item list with a filter (`coreTypeKey` is `change`, the window overlaps the range), so
staff see only the changes their access allows.

### Risk assessment

A change's risk can come from answers instead of a guess. Add the questions as choice fields on a change
type, then add a set-fields rule that assigns `risk` from them. The rule runs on every save, so the risk
follows the answers and overrides any value the requester picks. For example:

```json
{"risk": {"if": [
  {"and": [{"==": [{"var": "ext.outage"}, "yes"]}, {"==": [{"var": "ext.tested"}, "no"]}]}, 1,
  {"or": [{"==": [{"var": "ext.outage"}, "yes"]}, {"==": [{"var": "ext.tested"}, "no"]}]}, 2,
  3]}}
```

## Automation

Automation rules run after a work item is saved, from the outbox, so a slow or failing rule never
blocks the save. They are managed through `/api/v1/automation/rules` and need `automation.manage`.
That permission is privileged and held only by the built-in Automation Admin role, which has no
access to ticket data. It's privileged because a rule acts as the system: its changes are
validated and follow the type's lifecycle, but they aren't limited to what its author can see.
Like other privileged roles, it's granted as a role assignment with an expiry, not from an IdP group.

```json
{
  "key": "escalate_p1",
  "name": "Escalate P1 incidents",
  "typeKey": "incident",
  "triggers": ["workitem.created", "workitem.updated"],
  "condition": { "and": [{ "==": [{ "var": "priority" }, 1] }, { "!": { "var": "assignmentGroupId" } }] },
  "actions": [
    { "kind": "Assign", "assignmentGroupId": "0197f3f0-…" },
    { "kind": "CreateWorkItem", "typeKey": "task", "title": { "cat": ["Post-incident review: ", { "var": "number" }] } }
  ]
}
```

- **Triggers:** `workitem.created`, `workitem.updated`, `workitem.state_changed`. A rule on a type
  also applies to its derived types.
- **Conditions** are JSON Logic over the saved item plus `event` (`type`, `changedFields`,
  `fromStatus`, `toStatus`). The web app has a visual builder for simple conditions and a JSON view
  for the rest.
- **Actions** run in order: `SetFields` (title, description, priority, `ext.*`; values may be
  expressions), `Assign`, `SetStatus` (the lifecycle must allow it), `CreateWorkItem` (same
  requester), and:
  - `AddNote` with a `body` (text or expression) and `visibility` (`Public` or `Internal`). The note
    is written by the rule and shows as automation on the timeline.
  - `Notify` with `recipients` (`Requester`, `Assignee`, `AssignmentGroup`) and a `message` (text or
    expression), delivered in the app and by email as the `Automation` notification kind, which
    people can mute for email. Group members are told only when the group isn't too large
    (`Notifications:MaxGroupRecipients`); integrations are never notified.
  - `CallWebhook` with a `webhookId`: sends a signed, thin `automation.webhook` CloudEvent (the
    item's id and type, and the rule as `automationRule`) to that webhook only, through the normal
    delivery pipeline with its retries, signatures and address checks. The webhook's owner must
    subscribe it to `automation.webhook`, so automation can't send traffic to webhooks meant for
    something else; queued calls are dropped if the owner unsubscribes or disables it. `GET /api/v1/automation/webhook-targets` lists them by name, without URLs.
- **Run log:** `GET /api/v1/automation/runs` records each run that matched: succeeded, failed (with
  the action and reason) or skipped. The audit trail shows changes as made by `automation:<rule key>`.
- **Loops:** a rule never reacts to its own change, and a chain of rules triggering each other is
  stopped after `Automation:MaxChainDepth` steps (default 3) with a skipped run.
- **Delivery** is at least once. A conflicting edit makes the run retry and resume after the last
  completed action. If the server stops between an action and recording it, that action can run
  again on retry, so a `CreateWorkItem` can very rarely create a duplicate. `AddNote` reuses the
  same note id on retry and never posts twice; `Notify` and `CallWebhook` are queued together with
  the record of the action, so they're sent exactly once.
- **Scheduled rules** have `"triggers": ["schedule"]` and a `schedule` with `everyMinutes` (15 to 10080) and a
  `filter` (see [Filters](#filters)), such as unresolved items untouched for three days. Instead of a condition,
  the filter chooses the items, in the database. Schedule filters may only use operational fields (type, status,
  state, priority, assignment, dates and ITIL codes), not titles or the people a ticket is for: Automation Admins
  can't read tickets, and every match shows in the run log. The rule acts on each matching item once, and again only after the
  item changes (its own changes don't count), unless the schedule sets `repeatEveryMinutes` (from `everyMinutes` up
  to 43200, 30 days): then it also acts again on an unchanged item once that long has passed since it last did, such
  as a daily reminder on items still waiting. It acts on at most `Automation:MaxScheduledItemsPerRun` (100) items per run,
  least recently changed first. Each turn looks at up to `Automation:MaxScheduledCandidates` (1000) matches and the
  next continues where it stopped, so items the rule already handled can't keep others waiting. Each item is checked again just before the rule acts, and runs appear in the log
  as `automation.scheduled`. With several servers, each turn of a rule runs on one of them, and an advisory lock
  per rule and item stops two servers acting on the same item at once (say, when a backed-up outbox delivers it twice). `Automation:RunScheduler`
  turns the scheduler off in a process.
- **Testing:** `POST /api/v1/automation/rules/test` runs a saved or draft rule against a sample
  record you supply, never a stored item, and shows what it would do without changing anything.

## Notes and the timeline

Each work item has a journal of notes and a timeline that merges notes with the item's change
history from the audit log, newest first.

- `POST /api/v1/work-items/{id}/notes` with `{ "body": "…", "visibility": "Public" | "Internal" }`.
  Visibility is required. Notes are plain text (at most 32,000 characters), never rendered as HTML,
  and append-only: they can't be edited or deleted. Adding a note doesn't change the item's ETag,
  so it never invalidates someone's pending edit.
- Adding any note needs `workitems.comment` on the item; an internal note also needs
  `workitems.read_internal` on it. Requesters (Self-Service) can reply publicly to their own items.
- `GET /api/v1/work-items/{id}/timeline` and `GET /api/v1/work-items/{id}/notes` page with `before`. `show=Notes` or
  `show=Changes` narrows the timeline; staff switch between **All**, **Notes** and **History** on the page.
  Without `workitems.read_internal` on the item you see its creation, its status changes and public
  notes only. With it (agents on their items, desk managers and auditors on all) you see internal
  notes and every field change, with people, groups and statuses resolved to names.
- Each note emits `workitem.note_added` with the item, note id and visibility, never the text.

### Files

Work items hold files, on the ticket page and in the portal. Each is `Public` or `Internal`, by the same rules as notes.

- `POST /api/v1/work-items/{id}/attachments?fileName=log.txt&visibility=Public` with the file as the request body and
  `Content-Type: application/octet-stream`. With an `Idempotency-Key` the body is limited to
  1 MB. Names lose any folders, and characters that would hide what the file is.
- Adding needs `workitems.attach` on the item, which every built-in role that can add notes has; internal files also
  need `workitems.read_internal`. People can remove files they added. Removing others' needs
  `workitems.remove_attachments` (Team Leads for their groups, Service Desk Managers for all). A removed file is gone for
  good; the audit log keeps its name, size and SHA-256 hash (`servicedesk.attachment`).
- Files are at most 10 MB, and 20 per item, both [system settings](docs/admin/installation.md#settings-changed-in-the-app).
  Those that run something when opened, such as `.exe`, are refused; `Attachments:BlockedExtensions` replaces the list.
- `GET /api/v1/work-items/{id}/attachments/{attachmentId}` always answers with a download of no particular type, so an
  HTML page or SVG someone attached never runs as part of the app. **Files aren't scanned for malware**; rely on the
  antivirus of the computers that open them.
- They're kept in the database, so its backup covers them. `IAttachmentStore` is the one place that reads and writes
  their contents, for keeping them elsewhere later.
- Each file emits `workitem.attachment_added` with the item, attachment id and visibility, never the name.

### Watchers

People can follow a work item and hear about it (see [Notifications](#notifications)) without being its requester or assignee.

- `PUT` and `DELETE /api/v1/work-items/{id}/watching` start and stop following an item you can read.
- `GET …/{id}/watchers` says whether you follow it and, with `workitems.read_internal` on the item, who else does.
- `PUT` and `DELETE …/{id}/watchers/{personId}` add and remove others. They need `workitems.manage_watchers`: Agents for
  their own and their groups' items, Service Desk Managers for all. At most 50 people can follow an item.
- **Following gives no access.** Only people who can open the item can be added, and each is checked again whenever
  there's something to tell: someone who has lost access hears nothing until they have it back.
- With the `watchers.allow_without_access` [setting](#system-settings) on, those who may add others can add people who can't open
  the item. They're told about status changes and public notes and files, and can stop with `DELETE …/watching`. People who
  chose to follow an item themselves still hear nothing once they lose access to it.
- Search for `watcher:me` to list the items you follow. It works for yourself only.

People aren't signed in when they're notified, so each sign-in records which of their identity provider groups give them roles
(`Security:GroupRoleMappings`). Until someone next signs in, those are taken to be unchanged, as their group memberships are.
Someone who gets all their access from such a group and hasn't signed in since upgrading can't be added until they do.

### Satisfaction surveys

Requesters can rate how their incident or request was handled, from 1 (very dissatisfied) to 5 (very satisfied), with a comment.

- `GET /api/v1/work-items/{id}/survey` says whether you can answer, until when, and what was answered. `PUT` answers, or
  changes the answer. An item has one answer.
- Only the requester can answer, and not when they're also the assignee. They can for 14 days after the item was resolved (the
  `surveys.days_to_answer` [setting](#system-settings); 0 turns ratings off). Reopening the item closes the survey until it's resolved again.
- They're asked in the `Resolved` [notification](#notifications), so there's no extra email, and only until they've answered.
- The answer is shown to the requester and to people with `workitems.read_internal` on the item. Others who can open it, such as
  the person a request is for, don't see it.
- Tasks, problems and changes have no survey. Types derived from incidents and requests do.
- `GET /api/v1/reports/satisfaction?days=30&coreType=incident&maxScore=2` (`reports.read`) lists the newest 50 answers, and the
  [report](#reports) has their average and how many there are of each score.

### Automatic assignment

A group can give its new work items to its members instead of leaving them in its queue: `InTurn` (whoever was assigned one of the
group's items longest ago) or `LeastOpen` (the fewest open items, in any group).

- It runs in the same save that creates an item for the group, or routes one to it, without an assignee, so events and
  notifications name the assignee. The audit log and timeline attribute the change to `automatic-assignment`.
- Members need `workitems.update` beyond their own items, and never get an item they requested. Without a suitable member, the item
  waits in the queue. Groups of more than 200 active members aren't assigned automatically.
- `queues.manage` sets it with `PUT /api/v1/automatic-assignment/{groupId}`, and `GET …/{groupId}/members` shows who takes part.
- `PUT` and `DELETE /api/v1/me/assignment-pause` pause and resume it for yourself, with `until` for an end;
  `…/automatic-assignment/pauses/{personId}` does so for others.

### Time tracking

`POST /api/v1/work-items/{id}/time` logs minutes you spent on an item, for today or a day in the last year, with an optional comment.

- It needs `workitems.log_time` on the item (Agents on their own and their teams' items). Seeing the entries and their total needs
  `workitems.read_internal`, so requesters never do. People can remove only their own entries; the audit log keeps them.
- `GET /api/v1/reports/work-items` totals the time of the period by team (the item's team when the time was logged) and by type,
  within the caller's `reports.read` scope. Reports never total it by person.

### Recurring tickets

Work items created on a schedule, under `/api/v1/recurring-tickets` (`workitems.schedule`, which the Service Desk Manager role has).

- `ticket` is the body for creating a work item, without dates. Saving runs the same checks as creating it, as the caller, so a
  schedule can't hold anything its author couldn't create. `dueAfterDays` sets the due date of types that have one.
- `recurrence` repeats every `every` `Day`s, `Week`s (on `weekdays`) or `Month`s (on `dayOfMonth`, or the `weekOfMonth`th weekday, -1 for
  the last), at `time` in `timeZone`, from `startsOn` to `endsOn`. A time that clocks skip is the first one after it.
- The item and the next turn are saved together, so several servers create it once. Missed turns are made up for by one item.
  A turn that fails is reported in `lastProblem`, and the schedule goes on.
- The audit log names `automation:recurring-tickets` as the actor and the requester is the creator, as for items automation creates.

## Self-service portal

The web app has a portal at `/portal` for people raising requests. People whose only role is
Self-Service land there; staff land on the work item console and can open the portal from the
header.

- **Service catalog:** cards for the [catalog](#service-catalog) items, searchable and grouped by category, each
  opening its form.
- **Report or request:** every concrete work item type under Incident ("Report an issue") or Service Request
  ("Request something"), including types admins derive from them, each with its form and rules.
- **My requests:** the items you're the requester of, with their status, newest first. It's the
  normal work item list filtered on `requesterId`, so row-level security applies as everywhere.
- **Request page:** status, type and dates, the catalog answers and approval, the public timeline and a reply box. SLA timers and
  routing details stay in the console.
- **Help articles:** a search over public articles, which can be narrowed to a knowledge category.

## Service catalog

Catalog items (`/api/v1/catalog-items`, `catalog.manage`: Catalog Manager and Configuration Admin) are what people
request from the portal. Each has its own questions (some shown only for certain answers), assignment group, priority and,
optionally, an approval policy. See the [administrator guide](docs/admin/service-catalog.md).

- `GET /api/v1/catalog` lists the active items and `POST /api/v1/catalog/{key}/requests` requests one, both with
  `workitems.create`. The service request, its answers and its approval are saved together, and nothing is created if no
  one can approve it.
- A request keeps a copy of the questions and answers (`catalogRequest` when reading one work item) and the policy it
  was submitted under, whatever happens to the item later.
- Changing or removing an existing item's policy, or deleting an item that has one, also needs `approvals.manage`.
- An item can list tasks, done one at a time once the request is approved, each a `task` work item for its own team.
  `GET /api/v1/work-items/{id}/fulfilment` lists them, from the request or any of its tasks.
- Service requests raised without the catalog don't need approval.

## Knowledge

Knowledge articles live under `/api/v1/knowledge/articles`; the web app has a Knowledge page for
staff and a help search on the portal.

| Status | Who sees it |
|--------|-------------|
| `Draft` | Writers (`kb.draft`: Agents, Service Desk Managers, Knowledge Managers) |
| `InReview` | Writers |
| `Published`, audience `Internal` | Writers |
| `Published`, audience `Public` | Everyone with `kb.read` (every person), including the portal |
| `Retired` | Writers; readers no longer see it |

- Writers create drafts. Every writer can read every draft, but only its author or a Knowledge
  Manager can change or delete it. New articles default to `Internal`, so nothing reaches the portal
  by accident.
- The author (or a Knowledge Manager) submits a draft for review (`POST .../{id}/submit`). An
  article in review is locked to Knowledge Managers, who publish it or return it to draft
  (`POST .../{id}/return`). Knowledge Managers can also publish a draft directly.
- Only Knowledge Managers (`kb.publish`) publish, retire, restore, or edit a retired article.
- A published article isn't edited in place (`PUT` returns 409). A writer proposes changes as a
  revision (`POST .../{id}/revisions`), which goes through the same draft, review and publish
  steps under `.../{id}/revisions/{revisionId}`. Readers keep seeing the live text until a
  Knowledge Manager publishes the revision. An article has at most one open revision; its id is
  in `openRevisionId` for writers. Every publish is kept as a numbered revision, so writers can
  see the article's history. Open revisions can be discarded by their author or a Knowledge
  Manager.
- Drafts that were never published can be deleted. Published knowledge is retired instead, so its
  history (in the audit log) stays.
- Changes need the article's (or the revision's) ETag in `If-Match`.
- `q` searches titles, summaries and bodies with web-search syntax, best match first. Title
  matches rank highest. Searches return the top results; they aren't paged.
- Bodies are Markdown (headings, lists, emphasis, code, tables, links). The web app renders them with
  `marked` and sanitizes the result with DOMPurify: HTML typed into an article shows as text, images
  aren't shown, and links only go to http(s) and mailto addresses. The API stores and returns the Markdown
  source.
- **Print** on an article's page, or the browser's own print command, prints only the article, in light colors, with the
  addresses of its links and of the page itself. One that isn't published says so on paper.
- Statuses and audiences are code vocabularies that may grow. Treat an unknown status as not
  published and an unknown audience as restricted.
- Articles have an optional category from the `knowledge_category` value list (`category` on create, update
  and revisions; omit it to keep the current one, `""` to clear it), and `GET .../articles?category=` filters by
  it. Administrators edit the list's values under value lists, but can't rename or delete the list.
- Articles link to the work items they help with: `PUT` or `DELETE
  /api/v1/work-items/{id}/articles/{articleId}` (needs `workitems.update` on the work item and `kb.read`;
  linking twice is fine, retired articles can't be linked, and a work item has at most 20). `GET` on
  `/api/v1/work-items/{id}/articles` and `/api/v1/knowledge/articles/{id}/work-items` lists each side,
  showing only the articles and work items the caller may read. Requesters see the published public
  articles linked to their own requests in the portal. Deleting a draft removes its links.

## Configuration items (CMDB)

Configuration items live under `/api/v1/cmdb`. The web app has a CMDB page, and work items show
the items they're about.

- **Types.** Items are typed like work items: Computer, Server (a Computer) and Application, plus
  admin-defined types derived from them. Each type's extension fields are validated and its rules
  run on every save. Filtering by a type includes the types derived from it.
- **Search.** `GET /api/v1/cmdb/items` takes `type`, `status`, words (`q`) and a JSON Logic `filter` over `name`,
  `description`, `status`, `ownerGroupId`, `createdAt`, `updatedAt`, `lastSeenAt`, `missingSince`, `externalSource`, `externalId`,
  `typeKey`, `coreTypeKey` and extension fields as `ext.<key>`. Conditions combine, so each one narrows the list. The CMDB page's
  **Advanced search** builds the filter by field name, with nested and/or groups, or as JSON, and keeps it in the page's address.
- **Commands.** One-click edits like [those on work items](#commands), under `/api/v1/cmdb/commands`. Their patch sets `status`,
  `ownerGroupId` and `ext`, merged into the item, where null clears a field; there is no note. Configuration Admins
  (`metadata.manage`) define them, and running them needs `cmdb.manage` and one of the command's `roles`, if it names any.
  `GET /api/v1/me/cmdb-commands` lists the ones the caller can run. `POST /api/v1/cmdb/items/{id}/commands/{key}` with
  `If-Match` runs one on an item. `POST /api/v1/cmdb/commands/{key}/preview` takes `itemIds`, or the list's own conditions, and
  says what would change; `.../run` changes up to 200 `itemIds` (a [system setting](#system-settings)), one by one, and reports those skipped.
- **Status.** `Active`, `Inactive` or `Retired`. Items are retired, never deleted, so their
  relationships and links stay as history.
- **Changes.** Updates replace the item's fields (not its type) and need `If-Match`.
- **History.** `GET /api/v1/cmdb/items/{id}/history` lists who changed which fields and when, newest first, paged with `before`,
  for holders of `cmdb.read` and `cmdb.read_history` (Agents, Team Leads, Service Desk Managers, CMDB Managers and Auditors). The item's page shows it to them. Relationships and links to tickets aren't part of it.
- **Import.** `POST /api/v1/cmdb/items/import` with `{"rows": [...], "dryRun": true}` creates up to 500
  items, each as for a single create. Any invalid row refuses the whole import, with errors by row
  (`rows[3].name`). Rows naming an existing item of the same type and name (ignoring case) are left
  alone, so a file can be imported again. `dryRun` checks without saving. In the web app, CMDB
  Managers import a CSV file of one type: a header row with `name`, `description`, `status` and the
  type's fields by key or label, checked before anything is saved.
- **Relationships.** Directed, and read "source kind target": `DependsOn`, `RunsOn`, `HostedOn`,
  `ConnectedTo`, `Contains`, `Uses`. Each item lists them in both directions. Duplicates, self
  links and new links to retired items are refused.
- **Impact.** `GET /api/v1/cmdb/items/{id}/impact?direction=Affects` follows them from an item to everything an outage or change of it affects,
  and `direction=Needs` to everything it needs; `/api/v1/work-items/{id}/configuration-items/impact` starts from a ticket's items. Up to 200 items and 10
  steps (`isTruncated`). Retired items and `ConnectedTo` aren't followed ([guide](docs/admin/cmdb.md#impact-map)).
- **Work items.**
  - `PUT /api/v1/work-items/{id}/configuration-items/{itemId}` links an item;
    `DELETE` on the same path removes the link.
  - Reading the links needs read access to the work item.
  - Changing them needs `workitems.update` on it. Work items you can't reach look not found.
  - From the item's side, only work items you may read are listed.
- **Access.**
  - `cmdb.read`: Agents, Team Leads, Service Desk Managers and Auditors.
  - `cmdb.manage`: the CMDB Manager role, which has no access to ticket data.
  - `cmdb.bulk_update`: a [bulk update](#bulk-update), together with `cmdb.manage`. CMDB Managers have it.
  - `cmdb.read_history`: the history of items, together with `cmdb.read`. The built-in roles that read the CMDB have it.
  - Self-service users can't see the CMDB.
  - Grant `cmdb.manage` to an integration client to load items from another system.
- **Sync by external id.** Integrations (not people) address items by their own ids:
  - `PUT /api/v1/cmdb/items/external/{externalId}` with the item's fields creates it (201) or
    replaces it (200); `GET` on the same path reads it.
  - Ids are namespaced by the integration's client id, so one integration can't see or overwrite
    another's items. An id is 1-200 characters, without slashes, control characters or
    surrounding spaces.
  - `If-Match` is optional: without it the sync overwrites, and concurrent syncs of one id are
    applied one after another. With it, a stale ETag gets 412. The type can't change (409).
  - The web app says which integration syncs an item, since its next sync replaces manual edits.
    Other integrations can't change it through `PUT /api/v1/cmdb/items/{id}` (403); people with
    `cmdb.manage` can.
  - `POST /api/v1/cmdb/items/external` with `{"items": [{"externalId", "item"}]}` syncs up to 100
    items at once, each as the `PUT` above without `If-Match`. Entries succeed or fail on their own;
    the 200 response gives each one's outcome (`Created`, `Updated`, `Matched`, or `Failed` with errors by field).
  - A batch with `"mode": "Merge"` changes only the fields it sends: what it leaves out is kept on an existing or
    matched item, and an extension field sent as `null` is cleared. The default, `Replace`, is for systems that know
    the whole item.
  - An entry's `people` names person fields by sign-in subject (`{"used_by": "<subject>"}`), with the batch's `issuer`
    and `subjectClaim` (which must be the claim sign-ins use). `null` or someone unknown clears the field.
  - `GET /api/v1/cmdb/items/external` lists the caller's own synced items (up to 1000 a page). For those its system no
    longer has, `POST /api/v1/cmdb/items/external/missing` with up to 100 `externalIds` records `missingSince` and
    optionally sets `status` to `Inactive` or `Retired`. The next sync of an item clears this and gives back its earlier
    status, unless a person changed it.
  - Each sync records when it last sent the item (`lastSeenAt`; unchanged resends update it at most
    hourly, with no event or audit entry, but a new ETag: an edit started before a sync passed may get 412 and need a reload). `GET /api/v1/cmdb/items?seenBefore=<time>` lists synced
    items not seen since then, so ones a discovery source stopped reporting can be reviewed and
    retired rather than deleted. Items synced before this was added have no `lastSeenAt` until their
    next sync; items made by people never do.
- **Live chat.** A requester can chat with the team about their ticket ([guide](docs/admin/live-chat.md)). `/api/v1/work-items/{id}/chat` has the latest chat and
  its messages after number `after`: poll it while a chat is open. Messages are public notes with a `chatId`, and `PUT .../chat/seen` says what someone has seen
  and that they're still there. Answering needs `workitems.chat`; starting one, `workitems.comment` and being the requester.
- **Releases.** `/api/v1/releases` groups changes, with a plan, a window and a state ([guide](docs/admin/change-approval.md#releases)). Changes are added and
  removed one at a time (`PUT` and `DELETE /api/v1/releases/{id}/changes/{changeId}`), and `hiddenChanges` counts those the caller can't read.
  `/api/v1/work-items/{id}/release` has the release a change is in. Reading needs `releases.read`, changes `releases.manage`.
- **Discovery.** Collectors and device agents need only `cmdb.discover`, and only integrations can use it:
  - `POST /api/v1/discovery/devices` with `{"devices": [{"externalId", "typeKey", "name", "serialNumber", ...}]}` reports up
    to 100 devices as they are now. `typeKey` is a concrete type derived from `hardware`. The other facts are `manufacturer`,
    `model`, `hostName`, `ipAddress`, `macAddress`, `operatingSystem`, `osVersion`, `diskGb`, `cpuCores`, `memoryGb`,
    `isVirtual`, `hypervisor`, `networkRole` and `firmwareVersion`. Results are as for a batch upsert.
  - It works as a `Merge`: what a report leaves out is kept, so a fact can't be cleared this way. Facts the item's type has no
    field for, and values that identify nothing (placeholder serial numbers, loopback addresses), are ignored. A malformed
    address fails that device only.
  - Send the current state, not a backlog: reports are applied as they arrive.
  - `GET /api/v1/discovery/devices` lists the caller's own devices, and `POST /api/v1/discovery/devices/missing` with
    `externalIds` records those that are gone. `"makeInactive": true` also makes them Inactive until they're reported again.
  - `POST /api/v1/discovery/devices/software` with `{"externalId", "software": [{"name", "version", "publisher"}]}` replaces the list of
    what's installed on one device the caller reported before, up to 10,000 entries. Send all of it each time. People read it at
    `/api/v1/cmdb/items/{id}/software`, and by program at `/api/v1/cmdb/software`, with `cmdb.read`.
  - `/api/v1/cmdb/licences` records [licences](docs/admin/cmdb.md#software-licences): the software each covers and its purchases. It answers with how many
    devices they're good for today (`owned`, `null` for any number), how many have the software (`used`) and the `shortfall`. Reading needs
    `licences.read`, changes `licences.manage` and `If-Match`. A program can be covered by one licence.
  - `/api/v1/cmdb/suppliers` and `/api/v1/cmdb/agreements` record suppliers, and [contracts and orders](docs/admin/cmdb.md#contracts-and-orders) with the
    configuration items they're for; `/api/v1/cmdb/items/{id}/agreements` lists an item's. Reading needs `contracts.read`, changes
    `contracts.manage` and, for updates and deletes, `If-Match`.
- **Device agents.** Agents share their fleet's integration client, which holds `agents.enrol` and `cmdb.discover`:
  - `POST /api/v1/discovery/agents` with `{"externalId", "name"}` enrols a device. The caller's key must hold `agents.enrol` and
    nothing else. The answer has the device's own key once (`na_<prefix>_<secret>`) and its expiry.
  - That key can report the device with that external id, renew itself, and nothing else. Any other endpoint answers 403,
    also those open to every signed-in caller. Endpoints let agents in one by one (`AllowAgents()`).
  - `POST /api/v1/discovery/agents/renew`, called with the device's key, returns the next one. The old key works until the new one is
    first used, so an agent should store the new key before using it, and ask again if the answer got lost.
  - Enrolling again replaces a key that was never used. After that it's refused (409) until the key expires or an
    administrator releases the device, so an enrolment key can't take over a working device.
  - Integration Admins list, block and release devices at `/api/v1/integrations/clients/{clientId}/agents`, or on the client's page.
  - Each device has its own rate limit (`Integrations:RateLimits:AgentPerMinute`, 60) and is audited as `agent:<id>`.
- **Identification rules (reconciliation).** Items made by people or imported before a discovery
  source arrives are recognized instead of duplicated:
  - CMDB Managers declare up to 5 rules per type at `PUT /api/v1/cmdb/identification-rules/{typeKey}`
    (`{"rules": [["serial_number"], ["mac_address", "name"]]}`), or on the CMDB page's
    "Identification rules". A rule is 1-3 fields: `name`, or the keys of text, number, choice or
    reference fields (values that single out one item). Derived types use their nearest ancestor's
    rules until they declare their own; an empty list turns matching off. Replacing or removing
    (`DELETE`) them needs `If-Match`. Integrations can't set them (403), though syncs hold
    `cmdb.manage`: the rules decide which items a sync may take over.
  - When a sync's upsert finds nothing linked to its external id, the rules are tried in order. A rule
    applies only if the sync sends a value (text, number or true/false) for each of its fields, and
    matches items of the same type with those values, after the type's rules (defaults, derived
    fields) have run on what was sent. Text fields and the name match ignoring case and surrounding
    spaces; other values must be equal. Format still matters (normalize MAC address separators in the
    sync). Rules made only of text fields or the name scan the type's items rather than use an index.
  - One unlinked match is linked to the external id and replaced by the sent fields (200, batch outcome
    `Matched`); the audit trail records the link. Several matches, or an item already linked (to this
    or another integration, unless source precedence lets them share it), are refused with 409 rather than merged; the message doesn't reveal
    another integration's id. No match creates a new item as before. A sync can tell from the outcome
    that some item of the type has the values it sent (an existence check). This is accepted: the rules
    are chosen by people, and the outcome never reveals which item or another integration's id. A claim raises `ci.updated` with
    `externalSource` and `externalId` as the changed fields.
  - A wrong link is undone by people with `cmdb.manage` (never integrations):
    `DELETE /api/v1/cmdb/items/{id}/external` with `If-Match` (and `?source=<client id>` when several
    integrations sync the item), or "Unlink" on the item's page. The item stays; that external id's next
    sync creates or links an item anew.
- **Source precedence.** Several integrations can sync one item, with an order that says whose values win:
  - CMDB Managers declare it per type at `PUT /api/v1/cmdb/source-precedence/{typeKey}`
    (`{"sources": ["client:intune", "people", "client:scanner"]}`, highest first, at most 10) or on the CMDB page's
    "Source precedence". Inheritance, `If-Match` and removal work as for identification rules, and integrations can't
    set it. `GET /api/v1/cmdb/sources` lists the client ids that sync something.
  - An integration joins an item others sync when an identification rule matches it and the order names it and
    all of them (outcome `Matched`; `ci.updated` with `sources` as the changed field).
  - Each field belongs to whoever set it last (`fieldSources` on the item). Only the same or a higher source replaces
    it, or any source once its owner is unlinked or reported the item missing, and only its owner clears it. A sync's fields that lose are left
    out silently; the response has the item as it is. `PUT /api/v1/cmdb/items/{id}` or a command by an integration is refused with 403 instead.
  - `people` hold their edits only when the order lists them. Values the type's rules fill in belong to nobody.
  - `sources` on the item has each integration's external id, `lastSeenAt` and `missingSince`. `externalSource` and
    `externalId` (also in filters) are the first one linked, `lastSeenAt` the latest of all, and `missingSince` is set (and the status
    the highest of them reported applied) once all of them report it missing.
  - **Upgrading:** stop the old version before migrating. Items it links during the migration would be unknown to the new one.
    Who set the fields of existing synced items wasn't recorded, so they all count as the integration's: putting `people`
    first protects only edits made from then on.
- **Limits.** An item has at most 500 relationships (both directions, `Cmdb:MaxRelationshipsPerItem`)
  and a work item links at most 100 items (`Cmdb:MaxLinksPerWorkItem`), both also
  [system settings](#system-settings); past that, adding is refused with 409.
- **Vocabularies.** Statuses and relationship kinds may grow; show values you don't know as they
  are.

## Work item capabilities

`GET /api/v1/work-items/{id}/capabilities` says what the caller may do with one item they can read:
`canUpdate`, `canAssign`, `canComment`, `canWriteInternal` and `canEscalate`, each within that permission's scope. An
agent with `workitems.update` for their groups gets `canUpdate: false` on another group's item. The web
app uses it to show only controls that would work; every action is still checked when it's made.

## Search

`GET /api/v1/work-items?q=…` and `GET /api/v1/types/{key}/items?q=…` search the title,
description and notes of the items you can read, combined with any other filters and paged the same
way (newest first).

- Web-search syntax: words must all match, `"a phrase"` matches in order, `-word` excludes and `or`
  gives alternatives. An excluded word counts anywhere in the item's text and the notes you can read,
  and an excluded item number leaves that item out. A search that excludes words can have at most 5 alternatives. Matching ignores case. It doesn't stem words, so `printer` doesn't find
  `printers`; it behaves the same in every language.
- `field:value` searches one field, as in `type:incident priority<=2 -status:closed printer`; see [below](#searching-by-field).
- An item number (`INC000123`, `INC-123`, `#123` or `123`) also finds that item.
- Public notes count for anyone who can read the item. Internal notes count only where you have
  `workitems.read_internal`, so a search never reveals what an internal note says.
- At most 200 characters. Search runs on PostgreSQL full-text indexes (`tsvector` columns kept
  up to date by the database), or on SQL Server's, which [differ a little](docs/admin/installation.md#sql-server).

### Searching by field

The search text of work items and configuration items (`GET /api/v1/cmdb/items?q=…`) can hold conditions, mixed with ordinary
words. They work wherever the list's search does: exports, groups, saved views (which are checked when they're saved), commands and bulk updates.

| Example | Finds |
| --- | --- |
| `type:incident` | The type, by key or name, and types derived from it |
| `manufacturer:Apple` | Text anywhere in a text field, in any case |
| `manufacturer="Apple Inc."` | The whole value, exactly |
| `type:incident,problem` | Any of several values |
| `-status:closed`, `status!=closed` | Anything else, including items without a value |
| `priority<=2`, `priority:1..3` | Numbers compared, or in a range |
| `state:open` | New, active and pending work items |
| `assignee:me`, `assignee:ada`, `group:network` | People and groups by part of their name |
| `watcher:me` | Work items you [watch](#watchers) |
| `assignee:none`, `assignee:*` | Without a value, or with any |
| `updated:7d`, `updated>7d` | In the last 7 days, or longer ago (`h`, `d`, `w`) |
| `warranty_expires_on:+30d` | In the next 30 days |
| `created:2026-12-01`, `created>=yesterday`, `created:2026-12-01..2026-12-07` | Whole days, in [your time zone](#time-zones) |

- Every field works, by its key or label, built in or added by an administrator. Case, spaces, hyphens and underscores don't
  matter (`operatingsystem:linux`). When an added field has a built-in one's name, write `ext.<key>:value`.
- A choice's symbols count when it has a match with them, so `language:C#` doesn't find C++. Case, spaces, hyphens and underscores never do.
- `none` finds items for which every field of that name is empty.
- A search can name up to 10 people and groups, and a name that more than 1,000 match is refused. Without `people.read`, person
  and group fields an administrator added can be searched by id only, or `me` for a person.
- `me` is a person, so `group:me` is refused.
- There are no spaces around the operator. Quote values with spaces.
- A value that doesn't fit its field is refused with the reason (400). Text before a colon that names no field, such as `ORA:1234` or a
  web address, is searched for as words, and quotes make anything plain text: `"type:incident"`.
- `or` works between words only; use commas for values.
- Conditions, except `watcher:me`, become a [filter](#filters), so they can't find anything a filter couldn't.

## Time zones

Moments are stored, and returned by the API, in UTC. The web app shows them in the time zone of the person's browser, and the
days people name are days there too: `created:today` and other dates in a search, "Expiring soon", the days on the dashboard and
the times in a CSV export (`2026-12-26T12:30:00-05:00`).

The web app tells the API with an `X-Time-Zone` header holding an IANA name, such as `Europe/London`. Scripts can send it as well.
Without it, or with a name the server doesn't know, days are in UTC. Rules, schedules and reminders run without anybody's browser,
so theirs are in UTC, except for [business hours](#service-levels-sla), which have a time zone of their own.

## Sorting and paging

`GET /api/v1/work-items` and `GET /api/v1/types/{key}/items` are newest first. `sort` changes that: `createdAt`,
`number`, `priority`, `title`, `typeKey` or `updatedAt`, with `-` in front for descending. Items with the same value are
newest first. To read on, pass a page's `nextCursor` as `cursor` with the same `sort`; a page starts where the last one
ended even if that item has changed since. `before` with `nextBefore` still pages the default order only.

## Grouping work items

`GET /api/v1/work-items/groups?by=status` counts the items the caller can read that match the list's filters (`filter`,
`q`, `typeKey`, `coreType`, `status`) under each value of a field: `assigneeId`, `assignmentGroupId`, `priority`,
`stateCategory`, `status` or `typeKey`. Each group has a label, a count and a `filter`; put that together with your own in
an `and` to list its items. Items without a value come first, as "Unassigned" or "No group". Only the 100 largest groups
are returned, and `groupCount` says how many there are. **Group by** on the Work items page uses this.

## System settings

`GET /api/v1/settings` (`system.manage`) lists the limits and switches (`isSwitch`, 1 is on) that can change while the app runs, with their values,
defaults and allowed ranges. `PUT /api/v1/settings/{key}` with `{ "value": 200 }` saves a value and `DELETE` resets it to
the default; both need the setting's ETag in `If-Match`. A saved value wins over server configuration. It's read from
the database whenever it's needed, so a change applies at once on every instance. Changes are audited as `settings.setting`.

A module adds a setting by registering a `SystemSettingDefinition` and reading it through `ISystemSettings`, both in
`Noetrum.Modules.Settings.Contracts`; it then appears in the API and on the Settings page.

## Exporting work items

`GET /api/v1/work-items/export` returns the items the caller can read that match the list's filters
(`filter`, `q`, `typeKey`, `coreType`, `status`) in the same `sort` order, as a CSV file. The **Export CSV** button on the Work items
page sends the current view. An export holds at most 5,000 items (a [system setting](#system-settings)); if more match, it's refused and the
filter needs narrowing, rather than being cut short silently. Text that a spreadsheet would run as a
formula (starting with `=`, `+`, `-`, `@`, tab or carriage return) gets a leading apostrophe. Each export is
logged with its size.

## OData feed

`/api/v1/odata` is a read-only OData v4 feed of work items for Excel and Power BI (`workitems.read`, with the same row-level
access as the list). It supports `$filter` (comparisons, `in`, `contains`, `and`, `or`, `not`), `$orderby` one column, `$select`,
`$top`, `$skip`, `$count` and paging by `@odata.nextLink`; anything else answers 501. It isn't in the OpenAPI document,
since `/api/v1/odata/$metadata` describes it. An API key may be sent as the password of Basic authentication there, and nowhere
else. See the [guide](docs/admin/reporting.md).

## Filters

`GET /api/v1/work-items?filter=…` takes JSON Logic over the list's fields (`typeKey`, `status`,
`stateCategory`, `priority`, `number`, `description`, `assigneeId`, `assignmentGroupId`, `createdAt`, `updatedAt`,
`dueAt`, the ITIL fields and custom fields as `ext.<key>`), translated to SQL inside your row-level access, so a
filter only ever narrows what you could read anyway. Operators: `and`, `or`, `!`, `==`, `!=`, `<`, `<=`, `>`, `>=`
(with the three-argument between form), `in` (a field in a list, or exact text in a field) and `contains`
(`{"contains": [{"var": "title"}, "vpn"]}`, in any case; queries only). Dates can be relative to now: `{"<": [{"var": "updatedAt"}, {"ago": [3, "days"]}]}`, or
`{"fromNow": [2, "hours"]}`, in minutes, hours, days or weeks. Relative times work in queries only, not in
business rule or automation conditions.

On `ext.*` fields a value of another type doesn't match, rather than being an error; "is not" also matches items without
the field; and `{"in": ["emea", {"var": "ext.regions"}]}` tests a multiple-choice field. Automation schedules can't filter
on `ext.*` or text fields.

## Monitoring alerts

Monitoring tools open incidents through `POST /api/v1/alerts/{format}` and resolve them when the alert clears.
Only integration clients can call it, with `workitems.create`, `workitems.read` and `workitems.update`; add
`?type=<key>` to open a type derived from Incident instead of Incident itself.

| Format | Sender | One incident per |
| --- | --- | --- |
| `alertmanager` | Prometheus Alertmanager webhook receiver (version 4) | alert fingerprint and `startsAt` |
| `azure-monitor` | Azure Monitor action group with the common alert schema | `alertId` |
| `datadog` | Datadog webhook with the payload below | `$ALERT_ID` and `$ALERT_CYCLE_KEY` |
| `generic` | Anything: `{"dedupKey", "action": "trigger" \| "resolve", "title", "description", "severity", "alertKey"}` | `dedupKey` |

- A firing alert opens an incident on the `monitoring` channel, with priority from its severity (critical 1,
  error 2, warning 3, info 4, otherwise 3). Repeats of the same episode change nothing, and the next episode after a
  resolve opens a new incident. Generic senders must use a new `dedupKey` for each episode; a key reused after a
  resolve finds the old incident. Routing is left to business rules and automation (for example on `channel`).
- A resolved alert moves its incident to the first resolved status its lifecycle allows. Incidents need a resolution
  code to resolve: by default they get `alert_cleared` ("Alert cleared"), or name another in the URL
  (`?resolutionCode=solved_workaround`); a code someone already chose is kept. If an administrator deactivates
  `alert_cleared` and the sender names none, the incident stays open for a person and the result says why. Incidents
  already resolved or closed are left alone.
- `alert_cleared` is added to the incident resolution codes by the startup seeds when that list has no value with that key, so
  upgrades keep a value an administrator already made with the same key (built-in values for lists from earlier
  releases are added this way rather than by migrations).
- Each integration's alerts are its own external ids (prefixed `alert:`, which sync upserts can't use), so one
  monitoring tool can't resolve another's incidents. Every alert in a request is applied on its own.
- **Flapping.** One alert opens at most `Alerts:MaxIncidentsPerHour` (3; 0 turns this off; also a
  [system setting](#system-settings)) incidents an hour.
  Past that, a new episode adds an internal note to the alert's latest incident instead of opening another
  (outcome `Flapping`); its repeats change nothing and its resolve is `Ignored`. An alert is the same across
  episodes by its Alertmanager fingerprint, Datadog id, or Azure Monitor rule and targets; generic senders name it
  with an optional `alertKey` (without one, each episode stands alone).
- The response lists what happened to each alert (`Created`, `Existing`, `Resolved`, `AlreadyResolved`, `Ignored`,
  `Flapping`, `Failed` with a reason). It's 200 even when one alert fails, so the sender doesn't retry alerts that were applied.
- Bodies are at most 1 MB and 100 alerts; alert text is stored as plain text.
- Credentials travel in headers only, never in the URL, where proxies and logs would keep them. Alertmanager
  (`http_config.authorization`) and Datadog (custom headers) can send an API key. Azure Monitor webhooks can't add
  headers, so relay them through a Logic App or Function that adds the key. Secure webhooks (Entra ID tokens) aren't
  supported yet.

Datadog webhook payload:

```json
{"id": "$ALERT_ID", "cycle": "$ALERT_CYCLE_KEY", "transition": "$ALERT_TRANSITION", "title": "$EVENT_TITLE",
 "body": "$EVENT_MSG", "priority": "$PRIORITY", "alertType": "$ALERT_TYPE", "link": "$LINK"}
```

## List columns

**Columns** on the Work items and CMDB pages chooses which fields the list shows and in which order, including built-in ITIL
fields and custom fields. The choice is the person's own and follows their account.

- `GET /api/v1/me/list-columns` returns the caller's columns per list, null for the default ones, and the `defaults` themselves.
  `PUT /api/v1/me/list-columns/{WorkItems|ConfigurationItems}` with `{ "columns": ["number", "title", "ext.site"] }` sets them, at
  most 30; null or empty goes back to the default ones. Paths of fields that don't exist are kept and shown empty.
- A [saved view](#saved-views) can have columns of its own. Changing columns while a view is selected changes that view once it's
  updated, and leaves the person's own alone.
- Everyone who hasn't chosen their own sees the default columns. These are the standard ones (number, title, type, status, priority, SLA,
  group, assignee and updated; for configuration items name, type, status, updated and last synced) until a Configuration Admin
  chooses others under **List columns**, or with `PUT /api/v1/list-columns/{WorkItems|ConfigurationItems}` (`metadata.manage`).
- Columns only shape the page. They give no access, and the CSV export has the same columns for everyone.

## Saved views

`GET`/`POST /api/v1/me/work-item-views` and `PUT`/`DELETE …/{id}` keep named work item list filters
for the signed-in person. Each view holds a JSON Logic `filter` (checked like the list's own `filter`
parameter) and an optional search text, sort order, grouping (`groupBy`) and `columns` of its own; run one by passing them to
`GET /api/v1/work-items` as `filter`, `q` and `sort`, or to `/groups` with `by`.

- Views are personal: nobody else, administrators included, can see or change them, and another
  person's view id answers 404. They grant nothing, since the list applies row-level security as
  always. Saves are last-write-wins, like other personal settings.
- Names are unique per person (409); at most 50 views each.
- The web Work items page narrows by state, type, priority, assignee (me or nobody) and when items last changed, and saves,
  updates and deletes views. **Advanced search** there searches any field of a chosen type, including custom fields
  and retired choices, with nested and/or groups, or as JSON; views made through the API open in it.
- The page's address holds the filter, search, view, sort order, grouping and the view's columns, so going back, reloading or sharing the link brings
  the same list back. Whoever opens a shared link sees only the matching items they can read.

## Commands

Commands are one-click edits on work items, such as "Escalate to the network team" or "Pending vendor".
Configuration Admins (`metadata.manage`) manage them under `/api/v1/commands` (key, name, work item
type, a JSON Merge Patch, order and an active flag; `PUT` and `DELETE` need `If-Match`).

- A command applies to its type and the types derived from it. Staff with `workitems.update` list the active
  ones with `GET /api/v1/types/{typeKey}/commands`, or those of every type with `GET /api/v1/me/commands`.
- `roles` limits a command to people holding one of the named built-in or custom roles
  (`GET /api/v1/command-roles` lists them). An empty list leaves it open to everyone with `workitems.update`.
  Others don't see the command, and running it answers 404. Integration clients hold permissions, not roles, so
  they can't run a limited command. Roles limit the command, not the edit: someone who can change an item can
  still make the same change with `PATCH`. A `PUT` without `roles` keeps them; send `[]` to clear them.
- `POST /api/v1/work-items/{id}/commands/{key}` with the item's ETag in `If-Match` runs one as the person
  clicking. Their permissions, row-level access, rules and lifecycle apply as for any edit, so a command
  grants nothing.
- A patch may set any patchable field except `title` and `description`. Values are checked when applied,
  since whether a status or assignee is allowed depends on the item. There are at most 200 commands.
- A command may carry a `noteTemplate` (up to 4000 characters) with a `noteVisibility` (`Internal`, the
  default, or `Public`). The web app offers the note for editing before applying; the person clicking can
  change or clear it, and sends it as `note` when running the command. It's saved together with the edit as their
  own note, so neither happens without the other, and it needs their `workitems.comment` (and `workitems.read_internal` for internal notes). A
  command with a note may have an empty patch, such as "Chased the vendor".
- `POST /api/v1/commands/{key}/preview` says which work items a command would be run on, given `workItemIds` or
  the list's `filter` and `q`, and how many are left out because of their type or the caller's access. It refuses
  more than 200 (a [system setting](#system-settings)). `POST /api/v1/commands/{key}/run` then runs it on up to as many `workItemIds`. Each item is checked
  and saved by itself, so one that's refused is skipped with its reason and the others still change. There's no
  `If-Match`: items are changed as they are at that moment.
- In the web app, commands appear as buttons on the work item page and under **Run a command** on the list, and Configuration Admins edit them
  under **Commands**.

## Bulk update

**Bulk update** on the Work items and Configuration items pages sets any fields to the same values on the ticked items, or
on everything the search matches, without defining a command first.

- `POST /api/v1/work-items/bulk-update/preview` takes a `typeKey` and either `workItemIds` or the list's `filter` and `q`, and
  says which items would change. `POST /api/v1/work-items/bulk-update` takes the `typeKey`, `workItemIds`, a JSON Merge
  Patch and an optional `note` with its `noteVisibility`. It needs `workitems.update` and
  `workitems.bulk_update`, which Team Leads and Service Desk Managers have.
- `POST /api/v1/cmdb/items/bulk-update/preview` and `POST /api/v1/cmdb/items/bulk-update` do the same for configuration items, with
  `cmdb.manage` and `cmdb.bulk_update` (CMDB Managers). The preview's `target` holds `itemIds` or the list's own conditions.
- It works like a command run on many items: each item is changed by itself, as an edit by you with your access, its rules
  and its lifecycle, and is audited as one. Items that refuse are skipped with the reason. The same limits apply (200 items,
  [system settings](#system-settings)).
- Unlike a command, it can also set the title or name and the description. A work item patch can be up to 64,000 characters of JSON.

Bulk updates, and commands run on many items, can be undone for 30 days:

- The result has a `runId` when it changed something. `GET /api/v1/work-items/bulk-runs` lists your runs, newest first, and
  `POST /api/v1/work-items/bulk-runs/{runId}/undo` undoes one. Configuration items have the same under `/api/v1/cmdb/items/bulk-runs`.
- Each item gets back the values the run replaced, including those its rules changed along with it. Fields that were changed again since
  stay as they are and are named in the result. A ticket's group and assignee are put back together or not at all. Notes stay.
- Undoing is an edit by you, item by item, with your access, the rules and the lifecycle. Items that refuse, such as a ticket whose
  status can't go back, are skipped with the reason, and undoing the run again tries only those.
- It needs the same permissions as a bulk update, and reaches only your own runs. `workitems.undo_any` and `cmdb.undo_any`, which
  only System Administrators have, reach everyone's.

## Reports

`GET /api/v1/reports/work-items?days=30&coreType=incident` (`reports.read`) returns dashboard counts:
open items by state, priority, core type and age (under 1 day, 1-3, 3-7, 7-30 and over 30 days) with their
mean age, items created and resolved on each day of the window in [the caller's time zone](#time-zones) (1-90 days), the mean time to resolve
the items resolved in it, and SLA results.

- `sla` counts, per timer (response, resolution), the items created in the window that were met in time,
  missed, or are still within their target, with the attainment percentage (met in time out of those
  decided). `openSla` does the same for open items; its `overdue` count is the items past a target and not
  yet met. A timer past its target counts as missed straight away, before the breach check records it.
- SLA figures are left out (`null`) when more than 50,000 items are in scope; choose a type or a shorter
  window.

- `satisfaction` has the number of [ratings](#satisfaction-surveys) given in the window, their average and a count per score.
- Only counts are returned, never items, and only over the items within the caller's `reports.read`
  scope: their groups' items for Team Leads, everything for Service Desk Managers.
- The web **Dashboard** shows them as headline numbers (open, overdue, mean age, resolved, mean time to
  resolve), SLA attainment, a created-and-resolved chart (with a table view) and breakdowns.
- Open counts link to the items behind them for people whose `reports.read` and `workitems.read` both cover everything; for
  others the list could show a different set, so the counts are plain text.

### Saved reports and dashboards

People with `reports.read` can put reports together and save them ([guide](docs/admin/reporting.md)).

- `/api/v1/saved-reports` lists, creates, updates and deletes them; updates and deletes need `If-Match`. A definition has a `measure`
  (`Tickets`, `HoursToResolve`, `TimeSpent`, `Rating`), a `filter` ([JSON Logic](#filters)), the last `days` (or `null`), `groupBy` or `interval`
  (`Day`, `Week`, `Month`), `splitBy` and a `form`: `Bars`, `Columns` (by field), `Pie` (by field, for `Tickets` and `TimeSpent` without
  `splitBy`), `Lines` (over time), `Table` or `Number`.
- `GET /api/v1/saved-reports/{id}/figures` works out its figures, and `POST /api/v1/saved-reports/preview` those of an unsaved definition.
- Figures cover only the tickets within both the caller's `reports.read` and `workitems.read` scopes, whoever owns the report.
- `/api/v1/dashboards` has ordered sets of up to 12 reports. A report the caller can't see is a tile without a `report`.
- `GET /api/v1/saved-reports/export?level=Everyone|Roles|All` exports both, at least that widely shared, as one document without ids, owners or
  figures. `POST /api/v1/saved-reports/import` (at most 1 MB) adds one as the caller's own: everything or, with a 422, nothing. `dryRun=true` only
  reports. They're private unless `sharing=AsFile`, which needs `reports.share`.
- Both are private unless shared with everyone or with roles, which needs `reports.share`. Others' private ones are "not found".
- `GET` and `PUT /api/v1/me/home-page` hold the caller's home page: `Overview` (the built-in dashboard), `Dashboard` with a `dashboardId`, or
  `Default`. One the caller can't see any more reads as `Default`.

## Service announcements

News for everyone, such as an outage, shown at the top of every page of the console and the portal.

- `GET /api/v1/announcements/current` lists those meant for the caller now: outages first, then maintenance, then information,
  at most 20. Ones for `Staff` are left out unless the caller's `workitems.read` reaches beyond their own tickets.
- `announcements.manage` (Service Desk Managers) lists, creates, changes and deletes them at `/api/v1/announcements`.
- `showFrom` defaults to now. Without `showUntil` an announcement stays until it's changed. Text is plain text.
- The web app checks for new ones every two minutes, and remembers in the browser which ones someone hid, until they change.

## Notifications

Work item events become notifications through the outbox, so a slow mail server never delays a
save. Everyone gets them in the app (`GET /api/v1/me/notifications`, with the unread count, and
`POST …/{id}/read` or `…/read-all`); when email is configured they're emailed too.

| Kind | Who | When |
|------|-----|------|
| `Received` | Requester | Their item is created |
| `AssignedToYou` | New assignee | An item is assigned to them |
| `AssignedToGroup` | Group members | An unassigned item is routed to their group |
| `Replied` | Requester | Someone else adds a public note |
| `NoteAdded` | Assignee (or the group, for a requester's note on an unassigned item) | Someone else adds a note |
| `FileAdded` | Requester (public files), and the assignee or the group as for `NoteAdded` | Someone else adds files. Several within 10 minutes are announced once, until it's read; files sent by email aren't, as the email itself is |
| `Watching` | The item's watchers | Its status changes, or someone else adds a note or file they may see; or someone makes them a watcher |
| `Resolved` | Requester | Their item reaches a Resolved status |
| `SlaWarning` | Assignee (or the group, when unassigned) | An SLA timer has used its warning share of the target |
| `SlaBreached` | Assignee (or the group, when unassigned) | An SLA timer passed its target |
| `ApprovalRequested` | The current stage's approvers | An approval is requested or moves to its next stage |
| `ApprovalCompleted` | Whoever requested the approval, and the assignee | The approval is granted, rejected, or superseded by an edit |
| `ItemsExpiring` | A configuration item's technical owner, or else its support group | A certificate, warranty or support contract ends soon, or just did |

- `ItemsExpiring` isn't about a work item: `workItemId` is all zeros, `workItemNumber` is empty, and `configurationItemId`
  names the item when there's only one. [Expiry reminders](docs/admin/cmdb.md#expiry-reminders) covers when they're sent.
- Nobody is notified of their own action, people get one notification per event, and repeated
  delivery of an event never notifies twice. Integrations and inactive people get none.
- Notifications carry the item's number and title. Public notes include an excerpt (emails the
  whole note); internal notes never include their text, in the app or by email.
- Groups with more than `Notifications:MaxGroupRecipients` active members (default 50) aren't
  notified member by member.
- `PUT /api/v1/me/notification-preferences` with `{ "emailMuted": ["Received"] }` stops emails of
  those kinds; they still appear in the app.
- Notification kinds are a code vocabulary that will grow: show unknown kinds
  by their summary.

Email is off by default. To turn it on, set `Notifications:Email:Enabled`, `AppBaseUrl` (https,
used for links), `From` and `Smtp:Host` (and `Port`, `Username` and `Password` as needed). Mail is
sent with STARTTLS; `Smtp:Security: None` is only accepted without a password, for a local relay or
a mail catcher such as the Mailpit container in `deploy/`. Messages are plain text and marked
`Auto-Submitted: auto-generated` so other systems don't auto-reply. Failed sends are retried with
backoff; permanent refusals aren't. Sent emails are deleted after `Email:Retention` (14 days) and
notifications after `Retention` (90 days).

## Service levels (SLA)

SLA timers measure how long work items take to get a first response and to be resolved, in business
time. Calendars and policies are managed through `/api/v1/sla/calendars` and `/api/v1/sla/policies`
with `sla.manage` (Configuration Admin and Service Desk Manager); updates and deletes need `If-Match`.

```json
{ "key": "uk_office", "name": "UK office", "timeZone": "Europe/London",
  "hours": [{ "day": "Monday", "start": "09:00", "end": "17:30" }],
  "holidays": [{ "date": "2027-12-27", "name": "Christmas (substitute day)" }] }
```

```json
{ "key": "p1_incidents", "name": "P1 incidents", "typeKey": "incident", "calendarKey": "uk_office",
  "condition": { "==": [{ "var": "priority" }, 1] }, "responseMinutes": 30, "resolutionMinutes": 240, "order": 1 }
```

- **Calendars:** weekly working hours as local times in an IANA time zone (several intervals a day;
  `24:00` ends a day; overnight hours are two intervals), and holidays as whole local days. Or
  `alwaysOpen: true` for 24x7. Hours follow daylight saving time: a bound in the skipped hour moves to
  the moment clocks change, a bound in the repeated hour means its first occurrence. A calendar used
  by a policy or a timer can't be deleted.
- **Policies:** when a work item is created, the first enabled policy (by `order`, then key) whose
  type is the item's type or an ancestor, and whose JSON Logic condition holds for the new item,
  starts its timers. A condition that fails to evaluate doesn't match. Priority targets are several
  policies with conditions. The policy is chosen once: later changes to the item, or to the policy,
  don't change targets already running.
- **Response** is met by the first public note from someone other than the requester (automation's
  and internal notes don't count), or the first move out of the New state category. **Resolution**
  runs in New and Active, pauses in Pending and is met in Resolved or Closed. Reopening resumes it
  with the time already used, and the next resolution becomes its met time. Meeting a target exactly
  on time is in time.
- **Warnings and breaches:** a worker checks every `Sla:PollInterval` (30 seconds) and emits
  `sla.warning` once a running timer has used `Sla:WarningPercent` of its target (75; 0 turns
  warnings off) and `sla.breached` once it passes it. Each timer warns and breaches at most once; a
  timer met late is recorded as breached without an alert. Before deciding, the worker recomputes the
  timer against the calendar as it is now, so an added holiday never causes a false breach (a removed
  one takes effect at the item's next event or check). Notifications tell the assignee, or the group
  when the item is unassigned.
- `GET /api/v1/work-items/{id}/sla` shows the policy and each timer: target, business minutes used
  and left (negative when overdue), status (`Running`, `Paused`, `Met`), whether it's breached, and
  when it's due or was met. It follows the item's read access: an item you can't read is 404. Timer
  kinds and statuses are code vocabularies that may grow.
- `GET /api/v1/work-items/sla?id=…&id=…` gives the same for up to 100 items at once, leaving out items
  you can't read and items without an SLA. The **SLA** column of the Work items list uses it.
- Timers are replayed from the item's events, so repeated or out-of-order delivery gives the same
  result, and work on one item is serialized with an advisory lock.

## Email to ticket

Noetrum can read Microsoft 365 mailboxes through Microsoft Graph, and other mailboxes over IMAP. A
new email raises a work item for its sender. A reply whose subject carries the item's number, such as
`RE: [INC000123] VPN drops`, becomes a public note on that item. Notification emails already use
that subject format, so people can simply reply to them.

Each message goes through these checks in order:

1. **Loop guard.** These are ignored:
   - auto-replies, bounces, mailing lists and bulk mail (`Auto-Submitted`, `Precedence`, `List-Id`,
     an empty `Return-Path`, mailer-daemon and similar headers);
   - mail from the intake mailboxes themselves;
   - addresses in `IgnoreSenders`, such as the notification `From` address.
2. **Sender verification.** A From address is easy to forge, so mail only counts when the
   receiving mail system vouches for it (see below). With no verification setting turned on,
   nothing is processed.
3. **Allowed domain.** The sender's domain must be in `AllowedSenderDomains` (required). Senders
   are matched to people by the email address the identity provider gives them, so list only
   domains your identity provider is the authority for.
4. **One active person, verified address.** Exactly one active person must have the sender's
   address. Unknown and shared addresses are refused. The address must also be verified: the
   person's last sign-in carried `email_verified: true`. Keycloak and most OIDC providers send this
   claim. Microsoft Entra ID doesn't, so with Entra set `People:TrustUnverifiedEmail` to `true`. That's
   safe for work accounts, whose addresses the tenant controls. People who signed in before this
   check was added need to sign in again before their mail is accepted.
5. **Hourly limit.** Each person can send at most `MaxMessagesPerSenderPerHour` new items and
   replies an hour (default 20).
6. **Reply or new item.** If the subject names an item the sender requested and it isn't closed,
   the new text becomes a public note on it; the quoted thread is dropped. Otherwise a new item of
   the mailbox's `DefaultTypeKey` is raised for the sender, with the subject as its title and the
   body as its description, and the type's defaults. Priority, routing and extension fields can't
   be set by email.

**Audit.** Changes made from email are recorded under the sender, with `via` set to
`email:<mailbox key>` and `viaReference` set to the processing log's message key. That way an
auditor can tell them apart from changes made in the web app and find the message that caused them.

**Refused mail.** Senders are never told why mail was refused, so the mailbox can't be used to
bounce mail at third parties or to probe which addresses are known.

**Processing log.** Every message is marked read and recorded once with its outcome (`Created`,
`Replied`, `Ignored`, `Rejected` or `Failed`). Reading a message again changes nothing. The log
holds sender addresses and subjects, and is deleted after `Retention` (30 days). Those with
`audit.read` (Auditors and Security Admins) read it at `GET /api/v1/email-intake/messages`
(`mailbox`, `outcome`, paged with `before`) or on the web app's "Email intake log", linked from the
audit log, to see why a message did or didn't become a ticket.

**Failures.**

- Text is cleaned before it's stored: no control characters, and cut between whole characters.
- Messages with over 4 MiB of text aren't read; they're refused. Attachments don't count.
- Files sent along become public [files](#files) of the item, within the same limits as in the app, and at most 20 per message.
  They're downloaded only once the sender is accepted. The log's reason names any that weren't kept. Left out without
  a word: files the item already has, and pictures of up to 16 KB shown in the text, which are mostly logos.
- A message that fails in three polls running is recorded as `Failed` and marked read, so it can't
  block the mailbox. If the database is unavailable, the poll stops instead.
- One mailbox failing doesn't stop the others.
- `Enabled` is checked on every poll, so intake can be switched off without a restart.

**Several instances.** A session lock in the database lets only one instance read a given mailbox
at a time. On PostgreSQL this needs a direct connection or a session-mode pooler, not PgBouncer in transaction
mode or Npgsql multiplexing.

Configuration (all off by default):

```json
"EmailIntake": {
  "Enabled": true,
  "AllowedSenderDomains": [ "example.com" ],
  "IgnoreSenders": [ "noreply@example.com" ],
  "SenderVerification": { "UseTopmostHeader": true, "TrustExchangeInternal": true },
  "Mailboxes": [
    {
      "Key": "servicedesk",
      "Address": "servicedesk@example.com",
      "DefaultTypeKey": "incident",
      "Graph": { "TenantId": "…", "ClientId": "…", "ClientSecret": "…" }
    }
  ]
}
```

Keep `ClientSecret` in a secret store or an environment variable, for example
`EmailIntake__Mailboxes__0__Graph__ClientSecret`.

**Graph permissions.** Give the app registration the `Mail.ReadWrite` application permission
(needed to mark messages read). Then limit it to the intake mailboxes with Exchange Online RBAC for
Applications, or an application access policy. Without that limit, the app can read every mailbox
in the tenant.

**Sender verification options** (`EmailIntake:SenderVerification`):

| Setting | Accepts |
|---------|---------|
| *(none set)* | Nothing: no mail is processed |
| `UseTopmostHeader` | For Exchange Online: `dmarc=pass` for the sender's domain in the topmost `Authentication-Results` header, which Exchange adds above any the sender wrote |
| `AuthServId` | The same check in the first header with this authserv-id, for mail servers that add one. The server should strip incoming headers claiming its id |
| `AcceptCompositeAuthPass` | Also Microsoft 365 `compauth=pass` when DMARC didn't pass (for domains without a DMARC record) |
| `TrustExchangeInternal` | Mail Exchange marks as sent inside your organization (`X-MS-Exchange-Organization-AuthAs: Internal`) |
| `AllowUnverifiedSenders` | Any From address. Development only: anyone could raise items as anyone. It logs a warning |

**IMAP mailboxes.** Give the mailbox an `Imap` section instead of `Graph`, and its own
`SenderVerification`:

```json
{
  "Key": "plant",
  "Address": "plant@example.com",
  "Imap": { "Host": "imap.example.com", "Username": "plant@example.com", "Password": "…" },
  "SenderVerification": { "AuthServId": "mx.example.com" }
}
```

| Setting (`Imap`) | Default | Meaning |
|---------|---------|---------|
| `Host`, `Port` | port `993` | The IMAP server |
| `Security` | `Tls` | `Tls`, or `StartTls` (usually port 143). There is no unencrypted option |
| `CheckCertificateRevocation` | `true` | Turn off only for a private certificate authority that publishes no revocation list |
| `Username`, `Password` | | The account. Keep the password in a secret store or environment variable |
| `Folder` | `INBOX` | The folder to read. The account must be able to mark its messages read |

- `SenderVerification` on a mailbox replaces the general one as a whole. IMAP mailboxes must have their
  own: a header that proves the sender in Exchange Online can be written by anyone in mail another
  server received. Most mail servers need `AuthServId`. Any mailbox can have its own section.
- Only password sign-in is supported, not OAuth. Use Graph for Exchange Online, which doesn't accept
  passwords over IMAP.
- Mail with several From addresses is refused. HTML-only mail is turned into plain text.

## Development

```bash
dotnet build
dotnet test                         # integration tests use Docker, or set NOETRUM_TEST_POSTGRES
dotnet format --verify-no-changes
eng/check-migrations.sh             # EF Core models match their migrations (after dotnet build)
cd web && pnpm lint && pnpm typecheck && pnpm test
```

- Integration tests need PostgreSQL. They start a Testcontainers container, or use
  `NOETRUM_TEST_POSTGRES` (a connection string whose user may create databases). Without either
  they're skipped locally; CI always runs them. With `NOETRUM_TEST_SQLSERVER` set to a connection string, they run on
  that SQL Server instead; `eng/sqlserver/Dockerfile` is an image with the full-text search they need. CI does that
  every night, not on pull requests; run the "SQL Server" workflow by hand to try a branch.
- Changing the API changes `api/openapi.v1.json`. Regenerate it with
  `UPDATE_SNAPSHOTS=1 dotnet test --project tests/Noetrum.Host.Tests`, then `pnpm generate:api` in
  `web/` (it regenerates the web app's and the client package's types), and review the diff.
- Migrations are generated with `dotnet tool run dotnet-ef`, never edited by hand. A model change needs one for each
  database: in the module, and in `src/Noetrum.Migrations.SqlServer`.
- Console logs are JSON outside Development (one object per line, with control characters escaped), so a
  line break in a mail subject or alert field can't forge log entries. Development keeps the plain
  formatter (`Logging:Console:FormatterName`).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Contributions are licensed under GPLv3, like the rest of the project.

## License

Noetrum is licensed under the GNU General Public License v3.0. See [LICENSE](LICENSE).

[^1]: *Noetrum* (from Greek **nous**, mind + Latin **-trum**, instrument).
