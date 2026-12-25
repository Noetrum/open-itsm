# Contributing to Noetrum

Thanks for your interest in Noetrum! This guide covers how to get set up and what we expect from contributions.

## Developer Certificate of Origin (DCO)

Every commit must be signed off under the [Developer Certificate of Origin 1.1](https://developercertificate.org/).
By signing off, you certify that you wrote the change, or otherwise have the right to submit it under the
project's license (GPLv3, see [LICENSE](LICENSE)).

Sign off by adding `-s` when you commit:

```bash
git commit -s -m "Add business-hours calendar"
```

This adds a trailer with your real name and email:

```text
Signed-off-by: Jane Doe <jane@example.com>
```

Pull requests with unsigned commits can't be merged. To sign off on commits you've already made, run
`git rebase --signoff main` and force-push your branch.

> **Heads-up:** the project may later adopt a Contributor License Agreement (CLA) for new contributions.
> If it does, this file will be updated and announced in advance.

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
- Keep module boundaries: modules talk to each other through public contracts and domain events, never
  through another module's internals or DbContext.

## Code style

The repository's [`.editorconfig`](.editorconfig) is the source of truth. In short:

- Use file-scoped namespaces, `_camelCase` for private fields, and PascalCase for `private static readonly` fields.
- Use `TimeProvider` instead of `DateTime.Now`, so time is testable.
- Async methods that do I/O accept a `CancellationToken` as their last parameter.
- Use structured logging templates (`"Ticket {TicketId} assigned"`) and never log secrets or personal data.
