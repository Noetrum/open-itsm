# Identity and sign-in

Noetrum doesn't store passwords. People sign in with any OpenID Connect provider (Microsoft Entra ID, Keycloak, Okta,
Auth0, ...). The provider says who someone is and which groups they're in; Noetrum decides what they may do.

## Register Noetrum with your provider

You need two registrations:

1. **The API** (`Oidc__Audience`, for example `noetrum-api`): the audience of access tokens. Tokens the web app
   receives must carry this `aud`.
2. **The web app** (`WebApp__OidcClientId`, default `noetrum-web`): a *public* client using authorization code with
   PKCE (S256). No client secret. Redirect URIs:
   - `https://<your host>/auth/callback`
   - `https://<your host>/auth/silent-callback` (silent renewal in a hidden iframe)
   - Post-logout redirect: `https://<your host>/`

   It requests the scopes `openid profile email`. Access tokens must include the API audience and, if you map groups
   to roles, a groups claim.

Then set `Oidc__Authority` to the issuer (for example `https://login.microsoftonline.com/<tenant>/v2.0` or
`https://keycloak.example.com/realms/<realm>`). If the API reaches the provider at another address than browsers do
(inside a container network, say), set `WebApp__OidcAuthority` to the address browsers use; the token issuer must
match it.

The sample Keycloak realm in `deploy/keycloak/noetrum-realm.json` is a working example of both clients.

### Microsoft Entra ID notes

- Expose an API on the API app registration and grant the web app's registration delegated access to it.
- To use the [Entra connector](entra-connector.md), set `Security__SubjectClaimType=oid` before anyone signs in: `sub` differs
  per app, so people synced from Entra couldn't be matched to their sign-ins.
- Group claims carry group object ids by default. Use those ids as the keys of `Security__GroupRoleMappings` and
  as groups' identity provider ids.
- Entra work accounts don't send `email_verified`. If you use [email intake](email-and-alerts.md#email-intake) with
  Entra, set `People__TrustUnverifiedEmail=true`; Entra owns those addresses.

## Claims Noetrum reads

| Claim (setting) | Default | Used for |
| --- | --- | --- |
| `Security__SubjectClaimType` | `sub` | Identifying a person; never reuse subjects |
| `Security__GroupClaimType` | `groups` | Group memberships and group-to-role mappings |
| `People__DisplayNameClaimType` | `name` | Display name (falls back to `preferred_username`, then the subject) |
| `People__EmailClaimType` | `email` | Notifications and email intake |
| `People__EmailVerifiedClaimType` | `email_verified` | Whether email intake may match this address |

A person record is created on first sign-in and refreshed from the token (at most every
`People__ClaimSyncInterval`, default five minutes).

## The first administrator

A fresh installation has no role assignments. To get in, put your own subject in `Security__BootstrapAdmins`:

```bash
Security__BootstrapAdmins__0=<your sub claim>
```

That subject is treated as System Administrator; every use is logged at Warning. Sign in, assign proper roles to
real people or groups ([Roles and access](access.md)), then remove the setting and restart. Don't leave a bootstrap
admin configured.

## Mapping provider groups to roles

The simplest way to grant roles at scale is to map provider groups to built-in roles:

```bash
Security__GroupRoleMappings__itsm-agents__0=agent
Security__GroupRoleMappings__itsm-desk-managers__0=service_desk_manager
```

The key is the group as it appears in the groups claim. Privileged roles (Security Admin, Integration Admin,
Automation Admin, Approval Policy Admin, Settings Admin, System Administrator) can't be mapped this way unless
`Security__AllowPrivilegedGroupMappings=true`: they should be assigned to named people, with an expiry. Role
assignments made in the app (to people or to Noetrum groups) work alongside mappings.

## Integrations (service principals)

Machine callers sign in with the client credentials flow of the same provider, or use Noetrum API keys. A token is
treated as an integration rather than a person when it is an Entra app-only token (`idtyp=app`) or matches one of
`Security__ServicePrincipalClaims` (for Keycloak, for example, a claim your client mapper adds). Its client id is
read from `azp`, `appid` or `client_id`. Integrations can do nothing until they are registered and granted
permissions; see [Integrations](integrations.md).

## Sign-in in the browser

Tokens are kept in memory only, never in browser storage. After a reload the app restores the session silently from
the provider's own session cookie, using a hidden iframe. It only tries this when the browser signed in recently, so
people who aren't signed in see the **Sign in** button straight away.
