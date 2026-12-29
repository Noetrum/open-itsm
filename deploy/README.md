# Local environments

Two ways to run Noetrum with its dependencies (PostgreSQL, Keycloak, Mailpit) on your machine.
Both need a container runtime (Docker or Podman). **Neither is a production deployment.**

## .NET Aspire (recommended for development)

Prerequisites: the .NET 10 SDK and a container runtime. The AppHost uses the Aspire CLI bundle
(dashboard and orchestrator). If the `aspire` command isn't on your PATH, the first build installs
the version matching the AppHost packages through `dnx`, which ships with the .NET 10 SDK.

```bash
dotnet user-secrets set Parameters:keycloak-admin-password '<choose one>' --project src/Noetrum.AppHost
dotnet user-secrets set Parameters:webhook-secret-key "$(openssl rand -base64 32)" --project src/Noetrum.AppHost
aspire run --project src/Noetrum.AppHost    # or: dotnet run --project src/Noetrum.AppHost
```

The Aspire dashboard shows every resource, its logs, traces and metrics. The web app runs on
<http://localhost:5173> (Aspire installs its packages with pnpm, so run `corepack enable` once), the
API on <http://localhost:5080> (API reference at `/scalar`), and Keycloak is fixed at
<http://localhost:8080> because token issuers must match the URL browsers use.

## docker compose

```bash
export POSTGRES_PASSWORD='<choose one>' KEYCLOAK_ADMIN_PASSWORD='<choose one>'
export NOETRUM_WEBHOOK_SECRET_KEY='<the output of: openssl rand -base64 32>'
docker compose -f deploy/docker-compose.yml up --build
```

| Service  | URL                                   |
|----------|---------------------------------------|
| Web app and API | <http://localhost:5080> (`/scalar` for the API reference) |
| Keycloak | <http://localhost:8080> (admin console: user `admin`, your `KEYCLOAK_ADMIN_PASSWORD`) |
| Mailpit  | <http://localhost:8025>               |

All ports are bound to `127.0.0.1` only.

`NOETRUM_WEBHOOK_SECRET_KEY` encrypts webhook signing secrets in the database. Generate it once and use the same value
every time: secrets already stored can't be read with another key.

To start with demo data (sample people, tickets, configuration items and articles; loaded once, into an empty
database), set `NOETRUM_SAMPLE_DATA=true` before `docker compose up`, then sign in as one of the sample realm's users.
See the [administrator guide](../docs/admin/installation.md#sample-data).

The image (`deploy/Dockerfile`) builds `web/` and the API serves it from the same origin, so the app
needs no CORS. Sign-in settings reach the app at runtime through `/app-config.json`:

| Setting | Default | Purpose |
|---------|---------|---------|
| `WebApp__OidcAuthority` | `Oidc__Authority` | Issuer URL as browsers reach it (compose sets `http://localhost:8080/...` because the API itself uses `keycloak:8080`) |
| `WebApp__OidcClientId` | `noetrum-web` | The public PKCE client the app signs in with |
| `WebApp__Enabled` | `true` | Set `false` to serve the API only |

## Sample realm

`deploy/keycloak/noetrum-realm.json` is imported into Keycloak on first start. It defines:

- `noetrum-api`: the API audience (bearer-only).
- `noetrum-web`: the web app, a public client using authorization code + PKCE (S256), redirecting to
  <http://localhost:5173> (Vite dev server) or <http://localhost:5080> (the API serving the built app). Its access tokens carry `aud: noetrum-api` and a `groups` claim.
- `noetrum-integration-sample`: a client-credentials service principal (tokens carry `idtyp: app`).
  Keycloak generates its secret on import; copy it from the admin console. It has no Noetrum
  permissions by default (deny by default). The API rejects its calls until an Integration Admin
  registers it (`POST /api/v1/integrations/clients` with `{"clientId": "noetrum-integration-sample", "name": "Sample"}`)
  and allows its network, for example
  `POST /api/v1/integrations/allowed-networks` with `{"clientId": "noetrum-integration-sample", "network": "127.0.0.1"}`.
  A Security Admin then grants it permissions with `PUT /api/v1/integrations/clients/noetrum-integration-sample/permissions`.
  Use the address the API logs when it rejects a call ("Rejected service principal ... calling from ...").
  Under docker compose that is usually the Docker bridge gateway rather than 127.0.0.1.

Test users. **The password is the username**, so never expose this realm beyond your machine.

| User      | Groups                           | Noetrum roles                         |
|-----------|----------------------------------|---------------------------------------|
| `admin`   | –                                | System Administrator (bootstrap only) |
| `agent`   | `itsm-agents`                    | Agent                                 |
| `lead`    | `itsm-agents`, `itsm-team-leads` | Agent, Team Lead                      |
| `manager` | `itsm-desk-managers`             | Service Desk Manager                  |
| `config`  | `itsm-config-admins`             | Configuration Admin                   |
| `knowledge` | `itsm-knowledge-managers`      | Knowledge Manager                     |
| `cmdb`    | `itsm-cmdb-managers`             | CMDB Manager                          |
| `cab`     | `itsm-change-approvers`          | Change Approver                       |
| `user`    | –                                | Self-Service only                     |

Everyone also holds Self-Service. `admin` is System Administrator only through
`Security:BootstrapAdmins` (matched on its fixed Keycloak user id); assign real roles through
`/api/v1/role-assignments`, then remove the bootstrap entry. Group-to-role mappings never grant
privileged roles; `tests/Noetrum.Host.Tests/DeploymentConfigurationTests.cs` keeps the realm, the
compose file and the AppHost consistent with that. To edit approval policies, assign Approval Policy
Admin (privileged, so it needs an expiry) to `config` as `admin`.

To try change approval, sign in once as `cab` (people exist after their first sign-in), then as
`admin` create a group with key `cab` (and `ecab` for emergency changes) and add `cab` to it.
The team stage is given by the change's team's approvers group: for a change assigned to group
`network`, create `network-approvers` and add its approvers (other than the assignee) to it.
