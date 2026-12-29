---
name: security-assessment
description: Security review and penetration test of Noetrum ITSM. Use when asked for a security review, penetration test, security audit or assessment of the whole project (not just a diff).
---

# Security assessment

1. Read `eng/security/README.md` and the newest report in `docs/security/`. It says what was reviewed, accepted and not tested.
2. Run `eng/security/run.sh` (about a minute, plus the first download of scanners). In claude-box use
   `NOETRUM_TEST_POSTGRES='Host=127.0.0.1;Port=5433;Username=postgres'`; the auto-memory has the recipe to start it.
3. Review by hand only what changed since the last report: `git log --stat <commit of that report>..HEAD -- src web/src deploy .github`.
   Scanners rarely find what matters here. Ask of each change:
   - Can someone without a permission get its effect another way: a group, a rule, automation, a package import, an integration?
   - Does any field, note, count, export or event show a record out of the caller's reach? Which fields *give* reach
     (requester, requested for, assignee, group)?
   - Does a role still match its description in `BuiltInRoles.cs`, such as "no access to ticket data"?
   - Does stored data from before a new check still get past it?
4. Prove a suspicion before reporting it: add an attack to `eng/security/Noetrum.PenTest/Attacks/` that fails, then fix, then see it hold.
5. Fix on stacked branches (access, then hardening, then tools and report), each with tests.
6. Write `docs/security/<date>-assessment.md` like the last one. The repository may be public: leave out anything that isn't
   fixed, and tell the user about it instead.

Traps: fuzzing webhook registration would call strangers' servers, so it's left out. A custom `JsonConverter` for `JsonObject` changes
nullability in the OpenAPI document. Never point the tools at a server you didn't start.
