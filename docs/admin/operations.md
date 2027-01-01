# Operations

## Health checks

| Endpoint | Use for |
| --- | --- |
| `/health/live` | Liveness: the process is running |
| `/health/ready` | Readiness: the database is reachable; send traffic |
| `/health` | Everything, for a dashboard |

They are anonymous and excluded from request tracing.

## Logging and telemetry

Logs go to the console as JSON (one object per line) for your log collector. Default levels are Information, and
Warning for ASP.NET Core internals; adjust with `Logging__LogLevel__<category>`. Logs are written not to hold secrets or
tokens. Security-relevant events are logged at Warning, including bootstrap admin use, privileged role
assignments, refused integration calls and dead-lettered messages, so alert on Warning and above.

Traces and metrics use OpenTelemetry. Set `OTEL_EXPORTER_OTLP_ENDPOINT` to send them to an OTLP collector.
Traces include database queries, without the values sent with them.

## Background workers

Work that doesn't belong in a request runs in background workers inside the app. Every worker can be turned off
per instance, so you can run them on some instances only (for example one "worker" instance and several web
instances). Where several instances run the same worker, each piece of work is claimed by one.

| Worker | Switch | Does |
| --- | --- | --- |
| Outbox dispatcher | `Outbox__Enabled` | Delivers internal events (notifications, automation, SLA, the event feed) after each save |
| Automation scheduler | `Automation__RunScheduler` | Runs scheduled rules |
| Recurring tickets | `RecurringTickets__RunScheduler` | Creates tickets on their schedule |
| Live chat | `LiveChat__RunSweeper` | Ends chats nobody answered or someone left |
| SLA worker | `Sla__RunWorker` | Raises SLA warnings and breaches |
| Approval reminders | `Approvals__RunReminders` | Reminds approvers and expires stale approvals |
| Expiry reminders | `Cmdb__RunExpiryReminders` | Reminds owners before certificates, warranties and support run out |
| Email delivery | `Notifications__Email__RunWorker` | Sends queued emails |
| Email intake | `EmailIntake__RunWorker` | Reads the intake mailboxes |
| Webhook delivery | `Integrations__Webhooks__Enabled` | Sends webhooks |

A message the outbox fails to deliver `Outbox__MaxAttempts` times (default 10) is left *dead* with its last error
and logged at Warning, for an operator to investigate.

## Retention

Noetrum deletes personal and operational data it no longer needs. Tickets, CIs, knowledge and the audit log are
never deleted automatically.

| Data | Kept for | Setting |
| --- | --- | --- |
| In-app notifications | 90 days | `Notifications__Retention` |
| Sent and failed emails | 14 days | `Notifications__Email__Retention` |
| Email intake log | 30 days | `EmailIntake__Retention` |
| Events and webhook deliveries | 30 days | `Integrations__Events__Retention` |
| Idempotency keys, with the response to repeat (never one that holds a new API key or webhook secret) | 24 hours | `Idempotency__Retention` |

## Backups

All data lives in the database: back it up with your usual tooling (`pg_dump` or continuous archiving for PostgreSQL,
full and log backups for SQL Server) and test restores. Server settings and the secrets in them live outside the database; keep
them in your deployment configuration or secret store. The database holds only hashes of API keys, and webhook signing
secrets encrypted with a key it doesn't hold. Back that key up too, but not with the database.

## Webhook secrets

Noetrum signs webhooks with secrets it has to be able to read, so it encrypts them (AES-256-GCM) with a key you supply:

```bash
openssl rand -base64 32                              # generate it once and keep it in your secret store
Integrations__Webhooks__SecretKey=<the key>          # the same on every instance
```

- **The key is required**, even if you don't use webhooks: without a valid one, the app stops at startup.
- **When upgrading** from a version without this setting, set the key before you start the new version. Its first start
  encrypts the existing secrets, which older versions can't read, so stop older instances first. If one keeps running, the
  webhooks it tries to send fail until it's stopped. Backups made before the upgrade still hold plain secrets, so rotate
  the secrets if those backups may have been exposed.
- **To change the key**, put the new one in `SecretKey` and the old one in
  `Integrations__Webhooks__PreviousSecretKeys__0`. With several instances, first add the new key as a previous key
  everywhere, so each can read what the others write. Startup re-encrypts every secret; remove the old key after the log
  shows "Encrypted ... webhook secrets with the current key" and no decryption errors.
- **If the key is lost**, deliveries fail with "the signing secret can't be decrypted". Set a new key, rotate each webhook's
  secret and give receivers the new one.

## Upgrading

1. Read the release notes for changes to settings and permissions.
2. Back up the database.
3. Apply migrations (deploy step, or `Database__ApplyMigrationsOnStartup` on one instance) and start the new
   version. Built-in rows new in the release are added by startup seeds (see [Database](installation.md#database)) without overwriting your edits.
4. Roll out the remaining instances. Keep the time old and new versions run side by side short.

## Security checklist

- HTTPS everywhere; `Oidc__RequireHttpsMetadata` left on.
- `Security__BootstrapAdmins` removed after the first sign-in.
- Privileged roles assigned to named people with short expiries; System Administrator kept for emergencies.
- No privileged group mappings unless you've decided you need them.
- `ApiDocs__Enabled` off on public deployments unless you want the API reference anonymous.
- Trusted proxies set exactly; integrations limited to their own networks.
- Development-only switches (`AllowUnverifiedSenders`, `AllowInsecureUrls`, `AllowInsecureLoopbackOrigins`,
  `SampleData__Load`) off.
- Alerts on Warning-level logs and on audit log entries for role changes.
