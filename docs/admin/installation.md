# Installation and settings

Noetrum is one ASP.NET Core application (the API, which also serves the web app) backed by PostgreSQL or SQL Server, plus an
OpenID Connect identity provider you already run or choose. Optional: an SMTP relay for outgoing email and a
Microsoft 365 or IMAP mailbox for email intake.

## Try it locally

[`deploy/README.md`](../../deploy/README.md) runs the whole stack (PostgreSQL, Keycloak with a sample realm,
Mailpit) with .NET Aspire or `docker compose`. Neither is a production deployment: Keycloak runs in dev mode with
well-known test passwords. To fill a test environment with demo data, see [Sample data](#sample-data).

## Production checklist

1. **PostgreSQL 17** (16 works) with a dedicated database and login. Each module keeps its tables in its own schema.
   SQL Server 2022 or later works too; see [SQL Server](#sql-server).
2. **Identity provider**: register the API and the web app as described in [Identity and sign-in](identity.md).
3. **Container image**: build `deploy/Dockerfile` (it builds the web app into the API image) and run it behind
   HTTPS. Set `ASPNETCORE_ENVIRONMENT=Production`.
4. **Settings**: at least the connection string, `Oidc__Authority`, `Oidc__Audience`, `Integrations__Webhooks__SecretKey`
   ([Webhook secrets](operations.md#webhook-secrets)) and one entry in `Security__BootstrapAdmins` for the first
   sign-in. Supply secrets (database password, SMTP password, Graph client secret, webhook secret key) through
   environment variables or a secret store, never a committed settings file.
5. **Migrations**: apply them as a deploy step, or set `Database__ApplyMigrationsOnStartup=true` on a single
   instance (see [Database](#database)).
6. **Reverse proxy**: list it in `ForwardedHeaders__TrustedProxies` (see [Reverse proxies](#reverse-proxies)).
7. **First administrator**: sign in as the bootstrap admin, assign real roles ([Roles and access](access.md)),
   then remove the bootstrap entry.

## Database

- The connection string is `ConnectionStrings__noetrum` (the name .NET Aspire injects).
- `Database__ApplyMigrationsOnStartup` applies pending migrations when the app starts. Convenient for one instance;
  with several, apply migrations once from a deploy step so instances don't race.
- Some built-in rows (for example values added to built-in value lists in later releases) can't come from
  migrations without overwriting your edits, so they are added at startup by *startup seeds*. They run when
  `Database__RunStartupSeeds` is `true`, or, if it is unset, whenever migrations are applied on startup. If a deploy
  step applies migrations, set `Database__RunStartupSeeds=true` on the app.
- Never edit tables directly: the audit log, row versions and the outbox all assume changes go through the app.

### SQL Server

Set `Database__Provider=SqlServer` and give `ConnectionStrings__noetrum` a SQL Server connection string. You need:

- **SQL Server 2022 or later with the Full-Text Search feature.** Setup leaves it out unless you pick it, and Microsoft's
  container image doesn't have it. Without it, migrations stop with a message saying so.
- **A dedicated database with `READ_COMMITTED_SNAPSHOT` on**, so that readers don't wait for writers:
  `ALTER DATABASE noetrum SET READ_COMMITTED_SNAPSHOT ON`. The database's collation doesn't matter; Noetrum sets its own.

What differs from PostgreSQL:

- New and changed text can be searched a few seconds after it's saved, because SQL Server indexes it in the background.
  On a server with many full-text indexes, SQL Server can [pause that for up to 30 minutes](https://learn.microsoft.com/troubleshoot/sql/database-engine/search/full-text-indexes-populate-slowly).
  To resume it, run `ALTER FULLTEXT CATALOG servicedesk_search REORGANIZE`, and the same for `knowledge_search` and `cmdb_search`.
- Knowledge and CMDB searches list matches in the title or name first, rather than weighing every match.
- Ids are stored as `binary(16)`, so that newer ones sort last. In your own queries they read as `0x01A2...`.

There's no tool to move an installation from one database to the other.

## Reverse proxies

By default no `X-Forwarded-For` or `X-Forwarded-Proto` header is believed, so callers can't spoof their address.
Behind a proxy, list it, or every request appears to come from the proxy and per-integration
[allowed networks](integrations.md#allowed-networks) can't tell callers apart:

```bash
ForwardedHeaders__TrustedProxies__0=10.0.0.5        # or a range that holds nothing but proxies: 10.0.0.0/24
ForwardedHeaders__ForwardLimit=1                     # proxies (hops) to unwind
```

## Web app

The API serves the web app from the same origin, with a strict Content Security Policy. Sign-in settings reach the
browser at runtime through `/app-config.json`, so one image works with any identity provider:

| Setting | Default | Purpose |
| --- | --- | --- |
| `WebApp__Enabled` | `true` | `false` serves the API only |
| `WebApp__OidcAuthority` | `Oidc__Authority` | The issuer as browsers reach it, when the API reaches the provider at another address |
| `WebApp__OidcClientId` | `noetrum-web` | The public (PKCE) client the web app signs in with |
| `WebApp__DocsBaseUrl` | this guide on GitHub | Where the in-app **Help** links point; set it to your own copy of `docs/admin` |

## Sample data

For a demo or test environment, load a sample organisation:

```bash
NOETRUM_SAMPLE_DATA=true docker compose -f deploy/docker-compose.yml up --build      # compose
dotnet user-secrets set SampleData:Load true --project src/Noetrum.AppHost           # Aspire
```

or set `SampleData__Load=true` yourself. It loads, once:

- **People and teams**: the sample Keycloak realm's users (sign in as `agent`, `lead`, `manager`, `user`, ... to
  see their own queues and tickets) plus more staff and requesters with their managers, and the groups Service Desk,
  Network, Server Team and Applications, each with its approvers group (such as `network-approvers`), `cab` and `ecab`.
- **Service levels**: two calendars, and response and resolution targets for incidents (by priority) and requests.
- **Automation rules**: routing, alerts, follow-up work and scheduled reminders. They're turned on, except one
  example, so they also act on the sample tickets.
- **CMDB**: about 160 items: 16 business services with the applications, databases, servers, network devices, cloud
  resources and certificates behind them, related to each other, in a data centre, two offices and a recovery site;
  and everyone's laptops and phones. Some are ordered, in stock or retired. The built-in attributes are filled in.
- **Tickets**: about 300 incidents, service requests, problems and changes from the past three months, plus the tasks of
  catalog requests. Most are resolved or closed, the rest are in every other state, with notes, linked CIs and
  incident → problem → change relations.
- **Changes**: normal changes approved by the team and then the CAB, emergency changes approved by the ECAB, and
  pre-authorised standard ones; done, under way and planned. Some wait for approval (sign in as `lead` for a team's
  approval, `cab` or `manager` for the boards'), and some were rejected, reworked, withdrawn or backed out.
- **Commands and saved views**: one-click edits for each kind of ticket, and views for `agent`, `lead` and `manager`.
- **Service catalog**: ten items, most with tasks, and 60 requests at every stage: waiting for approval (sign in as
  `user` to follow it and as `manager` to decide it), rejected, with tasks under way, and done.
- **Knowledge**: self-service and internal articles in every status, some linked to tickets.

Tickets are created through the normal rules, approvals and lifecycles, on a clock set to when each thing happened, so
reports and SLA figures have a history. The audit trail still shows when they were loaded. The first start takes up to
a minute longer, and service levels and notifications fill in over the next few minutes.

It only loads into a database with no work items, configuration items or knowledge articles, and refuses to start
when `ASPNETCORE_ENVIRONMENT` is `Production` unless `SampleData__AllowInProduction=true` is also set (the compose
file sets both from `NOETRUM_SAMPLE_DATA`). Sample people belong to the token issuer `SampleData__Issuer`, which
defaults to `WebApp__OidcAuthority`, then `Oidc__Authority`. Don't enable it on a real installation.

## Settings reference

Settings use the standard .NET configuration sources: `appsettings.json`, then environment variables (`__` separates
levels, `Section__Name=value`), then command-line arguments. Durations are `hh:mm:ss` or `d.hh:mm:ss`. Defaults
shown are what applies when the setting is absent. Invalid settings stop the app at startup with a message naming
the setting.

### Settings changed in the app

People with `system.manage` can change some limits and choices under **Admin → Settings**, or through the API
(`/api/v1/settings`), without a restart:

| Setting | Key | Default | Range |
| --- | --- | --- | --- |
| Configuration items per ticket | `cmdb.max_links_per_work_item` | `Cmdb__MaxLinksPerWorkItem`, or 100 | 1 to 1,000 |
| Relationships per configuration item | `cmdb.max_relationships_per_item` | `Cmdb__MaxRelationshipsPerItem`, or 500 | 1 to 10,000 |
| Configuration items per bulk command | `cmdb.max_command_items` | 200 | 1 to 500 |
| Days before expiry to send a reminder | `cmdb.expiry_reminder_days` | 30 | 0 (off) to 365 |
| Work items per CSV export | `workitems.max_export_rows` | 5,000 | 1 to 25,000 |
| Work items per bulk command | `workitems.max_command_items` | 200 | 1 to 500 |
| Megabytes per attachment | `attachments.max_megabytes` | 10 | 1 to 25 |
| Attachments per work item | `attachments.max_per_item` | 20 | 0 (off) to 200 |
| [Watchers who can't open the ticket](email-and-alerts.md#outgoing-email) | `watchers.allow_without_access` | Off (0) | Off (0) or on (1) |
| [Live chat](live-chat.md) | `chat.enabled` | Off (0) | Off (0) or on (1) |
| [Minutes to answer a chat](live-chat.md#limits) | `chat.minutes_to_answer` | 5 | 1 to 60 |
| [Chats per person](live-chat.md#limits) | `chat.max_per_agent` | 3 | 1 to 10 |
| [Days to rate a resolved ticket](email-and-alerts.md#satisfaction-ratings) | `surveys.days_to_answer` | 14 | 0 (off) to 90 |
| Incidents per alert per hour | `alerts.max_incidents_per_hour` | `Alerts__MaxIncidentsPerHour`, or 3 | 0 (off) to 1,000 |

A value saved in the app wins over server configuration, and applies at once on every instance. **Reset to default**
removes it, so server configuration applies again. Changes are in the audit log as `settings.setting`. Lowering a
limit never removes anything: a ticket over the new limit keeps its links and files, but can't gain more.

Attachments are kept in the database. Plan its disk space and backups for them, and check that a reverse proxy in front
lets requests of the largest file size through.

This needs `system.manage`, which is privileged; the built-in **Settings Admin** role holds just that.

### Core

| Setting | Default | Purpose |
| --- | --- | --- |
| `ConnectionStrings__noetrum` | (required) | Connection string of the database |
| `Database__Provider` | `PostgreSql` | `PostgreSql` or `SqlServer`; see [SQL Server](#sql-server) |
| `Database__ApplyMigrationsOnStartup` | `false` | Apply pending migrations at startup |
| `Database__RunStartupSeeds` | follows the above | Add built-in rows at startup; see [Database](#database) |
| `Oidc__Authority` | (required) | Issuer URL of your identity provider |
| `Oidc__Audience` | (required) | Expected `aud` claim of API access tokens |
| `Oidc__RequireHttpsMetadata` | `true` | Only turn off for local development |
| `ApiDocs__Enabled` | `false` | Serve the OpenAPI document and the Scalar reference at `/scalar` anonymously |
| `SampleData__Load` | `false` | Load the [sample organisation](#sample-data) into an empty database |
| `SampleData__AllowInProduction` | `false` | Allow that in the Production environment (demo installations) |
| `ForwardedHeaders__TrustedProxies` | none | See [Reverse proxies](#reverse-proxies) |
| `ForwardedHeaders__ForwardLimit` | `1` | Proxy hops to unwind |

### Security and people

See [Identity and sign-in](identity.md) for how these fit together.

| Setting | Default | Purpose |
| --- | --- | --- |
| `Security__BootstrapAdmins` | none | Subjects granted System Administrator so the first admin can sign in; remove once real assignments exist |
| `Security__SubjectClaimType` | `sub` | Claim identifying a person. Use `oid` with Microsoft Entra ID if you sync people; don't change it once people have signed in |
| `Security__GroupClaimType` | `groups` | Claim listing a person's identity provider groups |
| `Security__GroupRoleMappings__<group>` | none | Identity provider group → built-in role keys |
| `Security__AllowPrivilegedGroupMappings` | `false` | Allow mapping groups to privileged roles |
| `Security__ServicePrincipalClaims` | none | Extra claim type/value pairs marking a token as an integration (Entra `idtyp=app` is always recognised) |
| `Security__ClientIdClaimTypes` | `azp`, `appid`, `client_id` | Claims holding an integration's client id |
| `People__ClaimSyncInterval` | `00:05:00` | How often linked group memberships are reconciled with token claims |
| `People__DisplayNameClaimType` | `name` | Display name claim |
| `People__EmailClaimType` | `email` | Email claim |
| `People__EmailVerifiedClaimType` | `email_verified` | Claim saying the provider verified the address |
| `People__TrustUnverifiedEmail` | `false` | Let email intake match unverified addresses (only for providers that own the address but never send `email_verified`) |

### Service desk

| Setting | Default | Purpose |
| --- | --- | --- |
| `Sla__RunWorker` | `true` | Run the warning and breach worker in this process |
| `Sla__PollInterval` | `00:00:30` | How often timers are checked |
| `Sla__WarningPercent` | `75` | Warn once this share of a target is used; `0` turns warnings off |
| `Approvals__RunReminders` | `true` | Send approval reminders from this process |
| `Approvals__ReminderAfter` | `1.00:00:00` | Wait before the first reminder, and between reminders |
| `Approvals__MaxReminders` | `3` | Reminders per stage; `0` turns them off |
| `Approvals__ExpireAfter` | off | Expire a stage still waiting after this long |
| `Alerts__MaxIncidentsPerHour` | `3` | Incidents one monitoring alert may open per hour; `0` turns the limit off. Can be [changed in the app](#settings-changed-in-the-app) |
| `Attachments__BlockedExtensions` | programs and scripts, such as `.exe` | File name endings that can't be attached, separated by commas. Replaces the built-in list; empty refuses none |
| `Cmdb__MaxRelationshipsPerItem` | `500` | Relationships per configuration item, unless [changed in the app](#settings-changed-in-the-app) |
| `Cmdb__MaxLinksPerWorkItem` | `100` | Configuration items per work item, unless [changed in the app](#settings-changed-in-the-app) |
| `Cmdb__RunExpiryReminders` | `true` | Send [expiry reminders](cmdb.md#expiry-reminders) from this process |
| `Automation__Enabled` | `true` | Turn all automation off without deleting rules |
| `Automation__MaxChainDepth` | `3` | Rules reacting to rules, at most this deep |
| `Automation__RunScheduler` | `true` | Run scheduled rules from this process |
| `Automation__SchedulerPollInterval` | `00:01:00` | How often due scheduled rules are looked for |
| `RecurringTickets__RunScheduler` | `true` | Create [recurring tickets](automation.md#recurring-tickets) from this process |
| `RecurringTickets__PollInterval` | `00:01:00` | How often due recurring tickets are looked for |
| `LiveChat__RunSweeper` | `true` | End [live chats](live-chat.md) that nobody answered or someone left, from this process |
| `LiveChat__PollInterval` | `00:00:15` | How often those are looked for |
| `Automation__MaxScheduledItemsPerRun` | `100` | Work items one scheduled run acts on |
| `Automation__MaxScheduledCandidates` | `1000` | Matching items one scheduled run looks at |

### Email

| Setting | Default | Purpose |
| --- | --- | --- |
| `Notifications__Email__Enabled` | `false` | Send email notifications (otherwise in-app only) |
| `Notifications__Email__AppBaseUrl` | (needed for links) | Public address of the web app, for links in emails |
| `Notifications__Email__From` | (required when enabled) | Sender, e.g. `Noetrum <itsm@example.com>` |
| `Notifications__Email__Smtp__Host` / `Port` | — / `587` | SMTP relay |
| `Notifications__Email__Smtp__Security` | `StartTls` | `StartTls`, or `None` for a local relay or development mail catcher |
| `Notifications__Email__Smtp__Username` / `Password` | none | Leave empty for a relay without sign-in; supply the password as a secret |
| `Notifications__MaxGroupRecipients` | `50` | Larger groups aren't emailed member by member |
| `EmailIntake__*` | off | See [Email intake](email-and-alerts.md#email-intake) |

### Integrations

| Setting | Default | Purpose |
| --- | --- | --- |
| `Integrations__RateLimits__ClientPerMinute` | `600` | Default per integration client (a client can have its own) |
| `Integrations__RateLimits__AgentPerMinute` | `60` | Per enrolled device |
| `Integrations__RateLimits__UserPerMinute` | `1200` | Per signed-in person |
| `Integrations__RateLimits__AnonymousPerMinute` | `120` | Per address (per /64 network for IPv6) for unauthenticated calls (limits key guessing) |
| `Integrations__Agents__KeyLifetime` | `90.00:00:00` | How long a [device agent's key](integrations.md#device-agents) works, 1 to 365 days. A device that stays off for longer has to enrol again |
| `Integrations__Agents__MaxPerClient` | `25000` | Devices one integration client can have enrolled |
| `Integrations__AllowListRefreshInterval` | `00:00:30` | How long each instance caches allow lists |
| `Integrations__AllowInsecureLoopbackOrigins` | `false` | Allow `http://localhost` browser origins (development) |
| `Integrations__Webhooks__SecretKey` | (required) | Encrypts [webhook secrets](operations.md#webhook-secrets) in the database: 32 random bytes in base64. Supply it as a secret |
| `Integrations__Webhooks__PreviousSecretKeys` | none | Earlier keys, while you [change the key](operations.md#webhook-secrets) |
| `Integrations__Webhooks__AllowInsecureUrls` | `false` | Allow `http://` webhooks (development) |
| `Integrations__Webhooks__AllowedPrivateNetworks` | none | Private ranges webhooks may reach (blocked by default against SSRF) |
| `Integrations__Webhooks__Timeout` | `00:00:10` | Per delivery attempt |
| `Integrations__Webhooks__MaxAttempts` | `8` | Attempts before a delivery is dead-lettered |
| `Integrations__Events__Retention` | `30.00:00:00` | How long events and deliveries are kept |

### Background work and retention

| Setting | Default | Purpose |
| --- | --- | --- |
| `Outbox__Enabled` | `true` | Dispatch internal events from this process |
| `Outbox__MaxAttempts` | `10` | Failed attempts before a message is left dead for an operator |
| `Idempotency__Retention` | `1.00:00:00` | How long `Idempotency-Key`s are remembered |
| `Notifications__Retention` | `90.00:00:00` | In-app notifications |
| `Notifications__Email__Retention` | `14.00:00:00` | Sent and failed emails (they hold addresses) |
| `EmailIntake__Retention` | `30.00:00:00` | The email intake log (senders and subjects) |

Every worker has a `RunWorker`/`Enabled` switch so you can run them on some instances only; see
[Operations](operations.md#background-workers).
