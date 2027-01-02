# Integrations

Other systems (monitoring, discovery, HR, chat, reporting) use the same API as the web app. Integrations are first
class and deny by default: a new integration can do nothing until an Integration Admin registers it and a Security
Admin grants it permissions. Manage them at **Integrations** (`integrations.manage`, privileged).

## Integration clients

Register each calling system as a client:

- **OAuth client** (preferred): the system gets tokens from your identity provider with the client credentials
  flow (see [Identity](identity.md#integrations-service-principals)). Register it by its client id.
- **API key only**: register it by name and issue keys. Keys are shown once, expire within 365 days and are sent as
  `Authorization: Bearer nk_...` (or, for the [OData feed](reporting.md) only, as the password). Revoke a key and it stops working immediately; revoked keys stay listed.

Only registered, enabled clients are accepted. Disabling a client stops its tokens, keys and webhooks at once.
Each client has a rate limit (`Integrations__RateLimits__ClientPerMinute` by default, 600 per minute); calls beyond it
get `429` with `Retry-After`.

### Permissions

A client's permissions are a list of permissions held at scope All (an integration has no "own" or "assigned"
tickets). Grant the least it needs, for example `workitems.create` for a monitoring tool,
`cmdb.discover` for a [discovery tool](cmdb.md#discovery-collectors-and-agents), `events.read` for a reporting feed. Privileged permissions also
need `roles.assign_privileged`, so an Integration Admin alone can't hand an integration admin powers.

### Allowed networks

Every client must have at least one allowed network (an IP address or CIDR range it may call from); a client with
none is rejected. An integration can't change its own list. Behind a reverse proxy, configure
[trusted proxies](installation.md#reverse-proxies), or every call appears to come from the proxy. When a call is
refused, the API logs the address it came from ("Rejected service principal ... calling from ...").

### Device agents

Agents that run on the devices themselves share one integration client, their fleet, but each gets a key of its own that can
report only that device. Noetrum has [its own agent](device-agent.md); the [feature reference](../../README.md) has the requests
for tools of your own. To set up a fleet:

1. Register a client and grant it `agents.enrol` and `cmdb.discover`. Allow the networks the devices call from. For laptops
   away from the office that can mean any address (`0.0.0.0/0` and `::/0`).
2. Issue an **enrolment key**: an API key limited to `agents.enrol`. Noetrum refuses to enrol devices with a key that can do more.
3. Give the key to the agents with your device management tool. An agent uses it once, to get its own key.

Expect the enrolment key to leak, since it's on every device. Whoever has it can enrol devices that aren't enrolled yet, and
report made-up facts for those, but can't touch an enrolled device or read anything. Keep its expiry short, and revoke it
when a rollout is done. Devices that already enrolled keep working.

**Enrolled devices** on the client's page lists them:

- **Block** stops a device's key at once and keeps the device from enrolling again, for example when it was stolen.
- **Release** forgets the device, so it can enrol again. Do this after reinstalling one, or to undo a block. Its configuration
  item stays.

Devices renew their keys themselves. One that stays off until its key expires (90 days by default) can enrol again without
being released. If a device that was working is suddenly refused with `401` and can't enrol, its key may have been copied and
renewed by someone else. Look for it in the audit log, where a device's changes are recorded as `agent:<id>`, before releasing it.

### Client libraries

Two typed clients are generated from the API's OpenAPI document. Both send the API key or token, wait and retry when
rate-limited, and help with ETags:

- C#: [`Noetrum.Client`](../../src/Noetrum.Client/README.md)
- TypeScript: [`@noetrum/client`](../../web/packages/client/README.md)

They're versioned separately from the server. A client ignores response fields it doesn't know, so it keeps working
when the server is upgraded within API v1.

## Allowed origins (CORS)

Websites other than Noetrum itself that call the API from a browser must be listed as allowed origins (exact
`https://` origins, no wildcards). The web app never needs an entry. An origin entry grants nothing by itself:
callers still need a token and permissions.

## Webhooks

A webhook sends a client's chosen events to an HTTPS endpoint as [CloudEvents](https://cloudevents.io), signed in the
[Standard Webhooks](https://www.standardwebhooks.com) format (`webhook-id`, `webhook-timestamp`,
`webhook-signature: v1,<HMAC-SHA256>`). Verify the signature and reject old timestamps on the receiving side.

- The signing secret is shown once. **Rotate secret** replaces it; the old one stops working at once.
- Signing secrets are encrypted in the database with a [key the operator supplies](operations.md#webhook-secrets).
- A webhook can carry a JSON Logic condition to send only some events.
- Nothing is sent unless the client holds `events.read`, and configuration item events also need `cmdb.read`.
- Payloads hold ids, types, statuses and changed field names, never field values: the receiver calls the API, with
  its own permissions, for details.
- Failed deliveries are retried with backoff (`Integrations__Webhooks__MaxAttempts`, default 8), then dead-lettered.
  The webhook's page shows recent deliveries with their last error; **Redeliver** sends one again.
- Private, loopback and link-local addresses are blocked to prevent server-side request forgery. Operators can
  allow internal receivers with `Integrations__Webhooks__AllowedPrivateNetworks`.

Automation rules can call a webhook too (**Call webhook** action), but only one its owner subscribed to
`automation.webhook`, so an automation author can't send ticket events to an arbitrary endpoint.

## Event feed

`GET /api/v1/events?after=<cursor>` (`events.read`) returns the same CloudEvents in order, for systems that would
rather poll than receive webhooks. Start from 0 and pass the last sequence number you saw. Events are kept for
`Integrations__Events__Retention` (default 30 days). The [Teams and Slack connector](chat-connector.md) works this way.

## Typed API for your types

`GET /api/v1/openapi/types.json` describes `/api/v1/types/{key}/items` with this installation's own types, fields,
choices and statuses, so client generators get exact models. Integrations can also link work items and CIs to
their own ids (`.../external/{externalId}`), which makes syncs idempotent. A ticket's page shows agents these ids
under **Ids in other systems**.
