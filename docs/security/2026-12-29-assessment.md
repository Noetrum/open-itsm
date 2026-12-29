# Security assessment, 29 December 2026

A code review and a penetration test of the server, web app, connectors, deployment files and CI. It was done by Claude Code
for the maintainer, not by an independent firm. Everything listed under Findings is fixed. To repeat the automated part, see [`eng/security`](../../eng/security/README.md).

## Findings

| # | Severity | Finding | Fix |
| --- | --- | --- | --- |
| 1 | High | Someone with `groups.manage` but not `roles.assign_privileged` could add another person to a group that holds a privileged role, up to System Administrator. Only custom roles separate the two permissions; the built-in Security Admin has both. | Changing members of such a group needs `roles.assign_privileged` |
| 2 | High | A type rule could set "requested for" on service requests. The person named there can read the ticket, so a Configuration Admin, who has no ticket access, could be let in to every request of a type from then on. | Rules can't set the field. Stored rules that do skip it and log a warning |
| 3 | Low | Webhook addresses in some reserved IPv6 ranges, and IPv4 addresses embedded in IPv6, weren't on the block list. No internal service was reached through them in the test. | Added, and `localhost.` is refused when saving |
| 4 | Low | The limit on unauthenticated calls counted single IPv6 addresses, so one network could avoid it. | Counted per /64 |
| 5 | Low | NUL characters, or half a surrogate pair, in text caused server failures (HTTP 500) on many endpoints. Nothing was stored or disclosed. | Answered with 400 |
| 6 | Info | Responses named the server software. | Header removed |
| 7 | Low | A change could be renamed after approval and stay approved, so it could pass for something its approvers never saw. | A new title needs approval again |

Findings 1, 2, 3, 5 and 6 were shown against a running server, then tried again after the fix. Findings 4 and 7 are covered by tests.

If you ran an earlier version, look for rules that set `requestedForId`, and check who was added to groups with privileged roles:
the audit log has both.

## Results after the fixes

| Check | Result |
| --- | --- |
| Penetration test | 97 of 97 checks held |
| Fuzzing | 2,020 requests over 216 of 224 operations, no server failures |
| Secrets in Git history | None found |
| Known vulnerabilities in packages | None listed |
| Static analysis | 2 results, both reviewed and harmless (`eng/security/accepted-findings.txt`) |

## What was reviewed by hand

Sign-in and API keys, roles and record access, search and exports, approvals, rules, automation, configuration packages,
webhooks, idempotency, email intake, the CMDB's SQL, HTML and Markdown handling, response headers, the web app's sign-in,
the connectors' HTTP clients, Docker files and workflows.

## Accepted by design

- **Identity provider groups.** Whoever controls a linked group in the provider, or the key of an integration that syncs it,
  controls who gets the roles assigned to it here.
- **Routing rules.** A rule can route tickets to a team, whose agents then see them. That is what routing is for.

## Limits

- The identity provider was a stand-in that issues real signed tokens; Keycloak and Entra ID weren't tested.
- TLS, reverse proxies and container isolation weren't tested, and Docker wasn't available.
- Mail servers, Microsoft Graph, Jira, Teams and Slack were reviewed in code only.
- Fuzzing ran for 45 seconds. Many made-up requests stop at "not found" or validation, so deeper logic relies on the written attacks.
- There was no load or denial-of-service testing, and no browser-driven attack on the web app.
