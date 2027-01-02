# Noetrum ITSM

ASP.NET Core (.NET 10) modular monolith on PostgreSQL or SQL Server, with a React web app in `web/`. Standards are in
`CONTRIBUTING.md` and `.editorconfig`; this file is the map, so you don't have to explore.

## Where things are

- `src/Modules/Noetrum.Modules.X/`: `XModule.cs` (DI and endpoint mapping), `Api/`, `Application/` (services;
  DTOs usually in `Contracts.cs`), `Domain/`, `Data/` (DbContext, migrations, sample data).
  `X.Contracts` is all that other modules may use.
- Modules: Access, Audit, Automation, Cmdb, EmailIntake, Integrations, Knowledge, Metadata (types, fields, rules,
  lifecycles), Notifications, People, ServiceDesk (work items, approvals, catalog), Settings, Sla.
- `src/Noetrum.Authorization/`: `CorePermissions.cs`, `BuiltInRoles.cs`.
- `src/Connectors/`: separate programs that use only `Noetrum.Client`, never the modules. Chat is the pattern to copy.
- `web/src/`: one folder per feature, pages in `routes/`, every API hook in `api/queries.ts`, basic controls in
  `components/ui/` (use its `confirmAction`, not `window.confirm`), navigation in `layout/`. A mutation
  hook's `meta.success` is its toast. Tests sit beside the code. Build forms from `forms/`: `FormSection`, `FormRow`, `FormAlert`, `FormActions`.
  Show a record with `DetailList` (`components/ui/details.tsx`) and head cards with `CardTitle`.
- `tests/Noetrum.IntegrationTests/` covers the API against real Postgres. The other test projects need no database.
- `eng/security/` is the penetration test and scanners (`run.sh`, needs Postgres); past assessments are in `docs/security/`.
- `docs/admin/` is the admin guide, `docs/ROADMAP.md` the plan. `spec/` holds cases shared by C# and TypeScript.

## Reading cheaply

- Never read these whole; grep them for a name: `api/openapi.v1.json`, `web/src/api/schema.d.ts`,
  `web/packages/client/src/schema.d.ts` (generated, 450-590 KB each), `*.Designer.cs`, `*ModelSnapshot.cs`,
  `pnpm-lock.yaml`.
- Read by section, after `grep -n`: `README.md` (feature reference, 80 KB: `grep -n '^#' README.md`),
  `web/src/api/queries.ts`, `WorkItemService.cs` (a partial class; look for the matching `WorkItemService.*.cs`).
- Search with `git grep` or `rg`, which skip `bin`, `obj`, `dist` and `node_modules`. Plain `grep -r` and `find` don't.
- To add a feature, read one similar one from end to end (`git show --stat <commit>` lists its files), not the module.
- Limit output: `dotnet build -v q --nologo 2>&1 | grep -E 'error|warn' | sort -u | head -20`, and `| tail -20` for tests.

## Building and testing

While working, build and test only what you changed. Run the full set once, before calling the work done.

```bash
dotnet test --project tests/<Project> --no-build --filter-class "*.<Class>"   # after building that test project
(cd web && npx -y pnpm@10 exec vitest run src/<folder>)
```

- Integration tests need Docker, or a server named in `NOETRUM_TEST_POSTGRES`, for example
  `Host=127.0.0.1;Port=5433;Username=postgres`. Check that they ran and weren't skipped.
- In an integration test class, use `postgres.Host` or `HostWith`, shared by its tests. `IntegrationFactory.Create` starts a server per
  test (seconds each): only for a clock or services of its own.
- The full .NET set is slow. Build once, then run independent projects at the same time with `--no-build`, and split the
  integration classes in two. Never run two builds of the same tree at once.
- Run the full web tests with nothing else going: under load some form tests time out.
- Full set: `dotnet build`, `dotnet test`, `dotnet format --verify-no-changes`, `bash eng/check-migrations.sh`, and in
  `web/` `pnpm lint`, `typecheck`, `test` and `build`.

## When you change...

- **The API** (endpoint, DTO, summary): run `tests/Noetrum.Host.Tests` with `UPDATE_SNAPSHOTS=1` to refresh
  `api/openapi.v1.json`, then `pnpm generate:api` in `web/`. The C# client regenerates when it's built. Do this once the
  API's shape has settled, not after every edit.
- **Permissions or built-in roles**: run `tests/Noetrum.Authorization.Tests` with `UPDATE_SNAPSHOTS=1` and review the diff.
- **An endpoint's permission, or a new endpoint**: run the `matrix` attack with `--update-matrix` (`eng/security/README.md`) and review the diff.
- **An EF model**: `dotnet tool run dotnet-ef migrations add <Name> --project <module> --context <Context> --output-dir
  Data/Migrations`, then the same for SQL Server with `--project` and `--startup-project src/Noetrum.Migrations.SqlServer
  --output-dir <Module>/Migrations`. Add new migrations; never edit or regenerate one that's committed.
- **SQL, or anything only one database has**: put both variants in `src/Noetrum.Persistence/` (`DatabaseLocks`, `LockedRows`,
  `TextSearch`, `SqlServerModel`...), not in a module, and run the tests on both (`NOETRUM_TEST_SQLSERVER`).
- **Expressions or rules**: update the shared cases in `spec/`.
- **Text in the web app that's already translated** (`web/src/i18n/`): write it as `t("English text")`, or `plural` and `rich`, and add it to `es.ts`,
  `de.ts` and `fr.ts`; the type check finds missing ones. Show names from the configuration with `shipped()`.
- **A text the server refuses something with**: the web app recognises it by its English text. Add it to `es.ts`, `de.ts` and `fr.ts` in `web/src/i18n/refusals/`,
  or to a list in `serverTexts.ts` there; `refusals.test.ts` finds missing ones.
- **Anything people see**: update the page in `docs/admin/`, and `docs/ROADMAP.md` when it finishes an item.

## Rules that are easy to miss

- Every endpoint declares `RequirePermission`, `AllowAnyAuthenticatedUser` or `AllowAnonymous`; a test enforces it. The
  endpoint checks the permission at any scope, and the service applies the scope per record (`WorkItemAccess`).
- Least privilege and fail closed. New capabilities get new permissions; don't widen a built-in role in passing.
- Records out of the caller's reach are "not found", not "forbidden".
- Response enums may gain values. Removing or renaming one, or making a response property nullable, is a breaking change.
- Warnings are errors. New packages need the maintainer's approval.

## Keeping this file current

- When a change makes something here wrong (a moved folder, a new module or connector, a different command), fix it in the
  same commit.
- Add something only if it would have saved real time and isn't obvious from the code. Feature details belong in `README.md`
  or `docs/`.
- Keep it under about 100 lines, since it's loaded in every session: shorten or remove a line when you add one.
