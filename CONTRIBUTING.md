# Contributing to Noetrum

Thanks for your interest in Noetrum! This guide covers how to get set up and what we expect from contributions.

## License of contributions

Noetrum is licensed under the [GNU General Public License v3.0](LICENSE). By opening a pull request you agree that
your contribution is licensed under the same terms, and that you have the right to submit it. You keep the
copyright in your work, and there's nothing to sign.

If you're contributing as part of your job, make sure your employer allows it.

## Ways to help without writing C#

- **Test an agent or integration.** Most have never run against the real system. [Help test agents and integrations](docs/TESTING.md) says
  what's needed and how to do it safely.
- **Improve a translation.** See below.

### Improving a translation

The Spanish, German and French texts haven't been checked by a fluent speaker yet. Corrections are welcome, however small; if you'd rather
not open a pull request, open an issue with the text and your suggestion.

- The web app's texts are in `web/src/i18n/es.ts`, `de.ts` and `fr.ts`, after their English text. Change only the translation, and keep
  placeholders such as `{count}`.
- What the server says when it refuses something is in the files of the same names in `web/src/i18n/refusals/`.
- Notifications and emails are in `src/Modules/Noetrum.Modules.Notifications/Application/Words/`.
- Address people formally: *usted*, *Sie*, *vous*. French has a no-break space before `: ; ? ! »` and after `«`.
- Use one word for one thing. A work item is a *ticket* in all three languages. A configuration item is an *elemento de configuración*,
  *Konfigurationselement* or *élément de configuration*.
- To check a change to the web app, run `pnpm typecheck` and `pnpm test` in `web/`.

## Prerequisites

- .NET SDK 10.0 (pinned in [`global.json`](global.json))
- Node.js LTS and pnpm (for `web/`, once it exists)
- Docker, only for integration tests (Testcontainers) and running the full stack locally

## Before you open a pull request

Run these from the repository root. CI runs the same checks, with the tests in two parts at the same time
([`eng/run-tests.sh`](eng/run-tests.sh)):

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
```

- Add or update tests with every behavior change and bug fix.
- Fix analyzer warnings at their cause. Warnings are treated as errors.
- Changes to the expression language must update the shared vectors in `spec/expressions/`, so that the
  C# and TypeScript evaluators stay in agreement.
- Response enums are extensible (see "API compatibility" in the README): adding a value is fine, but
  removing or renaming one, or making a response property nullable, is a breaking change.
- Changes to the rule engine must update the shared cases in `spec/rules/`, which both the C# engine and
  the web app's TypeScript engine run.
- Keep module boundaries: modules talk to each other through public contracts and domain events, never
  through another module's internals or DbContext.

## Preventing defects we've had before

Reviews of the search, bulk update and list features kept finding the same kinds of mistakes. Check a change against these rules
before you open its pull request, and add a rule here when a review finds a new kind.

**Limits and cost**

- Limit the work a request can cause, not only the length of its text: how many items it names, and how many queries and subqueries
  each one adds. The rate limit counts requests, not their cost.
- Never act on a list that was cut short. Refuse the request, or say that it was cut.
- Don't key a cache by text from a request. Use the value the lookup returned, and make sure the cache can't keep growing.
- Lists don't send one request per row. Load what the rows need together.

**Input**

- Check enums from routes, queries and bodies with `Enum.IsDefined`. .NET accepts any number for them.
- Parse JSON from outside with `AllowDuplicateProperties = false`, including query parameters and webhooks. Otherwise
  `JsonNode.Parse` reports a repeated property only when the object is first used, as a server error.
- Input that can't be used is a 400 that says why. A value that means nothing for a
  field isn't ignored or answered with an empty list.
- Compare ids as values. One id can be written in capitals, without hyphens or in braces.

**Access**

- A search or filter must not confirm what the caller may not read. If they see only an id, they can't search by the name behind it.
  That goes for people, groups and anything else shown by id.

**Failures**

- A run over many records reports every one, even when one fails. Recognise failed saves with `DatabaseErrors.IsFailure`: EF Core
  wraps deadlocks and timeouts in an `InvalidOperationException`, so catching `DbUpdateException` misses them.
- Say "try again" only when that can work.
- Test with a failure that may pass (a deadlock) as well as one that won't (a broken constraint).

**Search**

- Whatever finds a record, such as its number, also leaves it out when it's excluded.
- An exact match must not hide others that count as the same value.
- Test new combinations of conditions, words and exclusions on PostgreSQL and SQL Server.

**One rule, one place**

- Put a rule that several places need in one function, with a test for each case. When you fix a mistake, search for the same
  pattern elsewhere and fix it there too.

**Web app**

- Don't let people change saved settings before they've loaded.
- Reset state together with the input it belongs to.
- A confirmation shows everything the action will do, including notes and who sees them.
- When a limit disables a control, say which limit.

## Releasing the SDKs

The C# client (`src/Noetrum.Client`) and the TypeScript client (`web/packages/client`) are released together. Pushing a
tag such as `sdk-v0.2.0` runs [`sdk-release.yml`](.github/workflows/sdk-release.yml), which builds both with that
version and publishes them to NuGet and npm. Running the workflow by hand builds the packages without publishing.

It uses trusted publishing, so no API keys are stored. A maintainer sets that up once:

1. Create a GitHub environment named `sdk-release` with required reviewers.
2. On nuget.org, add a trusted publishing policy for this repository, `sdk-release.yml` and that environment, and set the
   repository variable `NUGET_USER` to the nuget.org profile name.
3. On npmjs.com, create the `noetrum` organisation, publish the first version by hand (npm needs the package to exist),
   then add the same workflow and environment as its trusted publisher.

## Releasing the device agent

Pushing a tag such as `agent-v0.2.0` runs [`agent-release.yml`](.github/workflows/agent-release.yml). It builds the `.deb`, `.rpm` and
`.msi` packages for x64 and arm64 and puts them in a draft release with their checksums, for a maintainer to check and publish.
Versions are three numbers. Running the workflow by hand only builds the packages.

The packages aren't signed yet. Each has a provenance attestation, which shows that this repository's workflow built it:

```bash
gh attestation verify noetrum-agent_0.2.0_x64.msi --repo Noetrum/open-itsm
```

## Code style

The repository's [`.editorconfig`](.editorconfig) is the source of truth. In short:

- Use file-scoped namespaces, `_camelCase` for private fields, and PascalCase for `private static readonly` fields.
- Use `TimeProvider` instead of `DateTime.Now`, so time is testable.
- Async methods that do I/O accept a `CancellationToken` as their last parameter.
- Use structured logging templates (`"Ticket {TicketId} assigned"`) and never log secrets or personal data.
