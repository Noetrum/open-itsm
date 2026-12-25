# Noetrum ITSM

Coherent, open-source ITSM: more than a few firing neurons.

Noetrum is an open-source IT service management platform: incidents, requests, problems, changes,
knowledge and a CMDB, built around types that administrators extend and derive from, one business
rule language everywhere (JSON Logic), least-privilege RBAC, and an API-first design where the web
app uses nothing that integrations can't.

**Status:** early development (Phase 0, the foundation). Not ready for production use.

## What's here

| Path | Contents |
|------|----------|
| `src/Noetrum.Host` | The API host (ASP.NET Core, .NET 10). Modules register themselves here. |
| `src/Modules/*` | Modular monolith: Access (roles), Audit, Metadata (types, fields, rules), People, ServiceDesk (work items). Each owns a Postgres schema. |
| `src/Noetrum.Expressions` | JSON Logic evaluator and SQL translator used for rules and filters. |
| `src/Noetrum.Api.Conventions`, `Authorization`, `Persistence`, `SharedKernel`, `ServiceDefaults` | Shared building blocks: API conventions and idempotency, permissions, EF Core + audit + outbox, telemetry and health. |
| `src/Noetrum.AppHost` | .NET Aspire AppHost for local development. |
| `web/` | React web app and `packages/expressions`, the TypeScript twin of the evaluator. |
| `api/openapi.v1.json` | The committed public API contract. CI rejects unintended changes. |
| `spec/expressions` | Shared test vectors both evaluators must pass. |
| `deploy/` | docker-compose environment, Dockerfile and the sample Keycloak realm. |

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
  they're skipped locally; CI always runs them.
- Changing the API changes `api/openapi.v1.json`. Regenerate it with
  `UPDATE_SNAPSHOTS=1 dotnet test --project tests/Noetrum.Host.Tests`, then `pnpm generate:api` in
  `web/`, and review the diff.
- Migrations are generated with `dotnet tool run dotnet-ef`, never edited by hand.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Contributions require signing the [CLA](CLA.md).

## License

Noetrum is licensed under the GNU General Public License v3.0. See [LICENSE](LICENSE).
