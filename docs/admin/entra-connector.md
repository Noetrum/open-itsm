# Microsoft Entra connector

The Entra connector keeps people in Noetrum current from Microsoft Entra ID: names, email addresses, managers, and who
has left. Without it, people appear when they first sign in and managers are set by hand.

It's a separate program that reads Microsoft Graph and calls Noetrum's public API, so it can run anywhere that reaches
both. It never writes to Entra.

## What it does

Every hour (`Sync__Interval`) it reads the tenant's users and:

- creates people who aren't in Noetrum yet, so they can be named on tickets before they first sign in;
- updates names and email addresses. For synced people these no longer change at sign-in;
- sets managers. A manager an administrator chose by hand is kept; remove it at **Roles → People** to let the next sync
  set it. A manager who is disabled or not synced counts as none;
- deactivates people who were disabled in Entra, deleted, or left the synced scope. They keep their history but lose
  **all** access at once, even with a token that is still valid. Enabling them in Entra restores it at the next sync.

Synced people get no roles beyond Self-Service. Group memberships still come from each person's sign-in
(see [People and groups](people-and-groups.md#membership)).

If one run would deactivate more than 10% of the synced people (and more than five), it deactivates nobody and logs an
error, in case the scope was changed by mistake. Raise `Sync__MaxDeactivationPercent` for a run that should remove more.

## Before you start: identify people by object id

Noetrum must recognise people by Entra's object id, the `oid` claim. The default claim, `sub`, is different for every
app in Entra, so no connector can know it. Set this on the Noetrum server:

```bash
Security__SubjectClaimType=oid
```

**Do this before people sign in.** On an installation already using `sub`, everyone gets a new person record at their
next sign-in, without their old tickets, roles and groups. `Security__BootstrapAdmins` entries must be object ids too.
The server refuses a sync that uses another claim than sign-ins do.

`Oidc__Authority` must be `https://login.microsoftonline.com/<tenant id>/v2.0`: the connector files people under that
issuer.

## Set it up

1. **In Entra**, register an app for the connector and add a client secret. Grant these Microsoft Graph *application*
   permissions, with admin consent:
   - `User.Read.All`
   - `GroupMember.Read.All`, only if you limit the sync to a group
2. **In Noetrum**, at **Integrations**, register a client (API key only), add the connector's address to its allowed
   networks, and create an API key. Grant it `people.manage`. That permission is privileged, so it also takes someone who
   can assign privileged roles. Keys expire within a year; replace them before then.
3. **Build and run** the connector:

   ```bash
   docker build -f deploy/entra-connector.Dockerfile -t noetrum-entra-connector .
   docker run -d --restart unless-stopped --env-file entra-connector.env noetrum-entra-connector
   ```

Run one copy. If a run fails, the connector logs why and tries again after five minutes.

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `Entra__TenantId` | (required) | The tenant's id (a GUID, not a domain name) |
| `Entra__ClientId` | (required) | The app registration's client id |
| `Entra__ClientSecret` | (required) | Its client secret |
| `Entra__GroupId` | (none) | Only sync members of this group, including nested groups. Leaving the group deactivates people |
| `Entra__IncludeGuests` | `false` | Also sync guest accounts |
| `Entra__Authority` | `https://login.microsoftonline.com/` | Sign-in address, for national clouds |
| `Entra__GraphBaseUrl` | `https://graph.microsoft.com/v1.0/` | Graph address, for national clouds |
| `Sync__Interval` | `01:00:00` | Time between runs (5 minutes to 1 day) |
| `Sync__MaxDeactivationPercent` | `10` | The share of synced people one run may deactivate |

Keep the API key and client secret in a secret store.

## Replacing the connector

People belong to the integration client that synced them, and other clients can't change them. To move to a new client,
disable the old one first; the new one takes over at its next run. If you stop using a connector altogether, synced
people stay as they are, and their names and addresses no longer update.

## Syncing from another directory

The connector uses `POST /api/v1/people/directory` and `GET /api/v1/people/directory`, which any integration with
`people.manage` can call. Send up to 100 people at a time, managers before the people who report to them, with the issuer
and subject they sign in with.
