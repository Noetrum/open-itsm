# Contributing to Noetrum

Thanks for your interest in Noetrum! This guide covers how to get set up and what we expect from contributions.

## Contributor License Agreement (CLA)

Before we can merge your first pull request, you need to sign the
[Noetrum Individual Contributor License Agreement](CLA.md). You keep the copyright in your work. The CLA
grants the project owner the rights needed to distribute your contribution, under GPLv3 and potentially
under other licenses as well. In return, every accepted contribution stays available under an open source
license.

Signing takes one comment and only has to be done once:

1. Open your pull request. The CLA Assistant bot will comment with a link to the agreement.
2. Read the [CLA](CLA.md), then reply on the pull request with exactly:

   ```text
   I have read the CLA Document and I hereby sign the CLA
   ```

3. The CLA check turns green. If it doesn't, comment `recheck`.

If you're contributing as part of your job, make sure your employer allows it. See section 5 of the CLA.

## Prerequisites

- .NET SDK 10.0 (pinned in [`global.json`](global.json))
- Node.js LTS and pnpm (for `web/`, once it exists)
- Docker, only for integration tests (Testcontainers) and running the full stack locally

## Before you open a pull request

Run these from the repository root. CI runs the same checks:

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

## Code style

The repository's [`.editorconfig`](.editorconfig) is the source of truth. In short:

- Use file-scoped namespaces, `_camelCase` for private fields, and PascalCase for `private static readonly` fields.
- Use `TimeProvider` instead of `DateTime.Now`, so time is testable.
- Async methods that do I/O accept a `CancellationToken` as their last parameter.
- Use structured logging templates (`"Ticket {TicketId} assigned"`) and never log secrets or personal data.
