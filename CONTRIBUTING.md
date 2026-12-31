# Contributing to Noetrum

Thanks for your interest in Noetrum! This guide covers how to get set up and what we expect from contributions.

## License of contributions

Noetrum is licensed under the [GNU General Public License v3.0](LICENSE). By opening a pull request you agree that
your contribution is licensed under the same terms, and that you have the right to submit it. You keep the
copyright in your work, and there's nothing to sign.

If you're contributing as part of your job, make sure your employer allows it.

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
