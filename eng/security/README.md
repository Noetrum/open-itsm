# Security checks

One command runs everything, in one to three minutes:

```bash
export NOETRUM_TEST_POSTGRES='Host=127.0.0.1;Port=5433;Username=postgres'   # any server you may create databases on
eng/security/run.sh
```

It exits 0 when everything passed, 1 when a check found something and 2 when a check couldn't run. Reports go to
`artifacts/security/<time>/`, which Git ignores: they can describe holes that aren't fixed yet.

| Check | What it does |
| --- | --- |
| `attacks` | `Noetrum.PenTest` starts the real server in Production mode with a database of its own, and attacks it |
| `fuzz` | The same server, sent requests made up from the OpenAPI document by Schemathesis |
| `secrets` | Gitleaks over every commit. Reviewed false alarms are in `.gitleaksignore` in the root, with the reason |
| `dependencies` | OSV-Scanner over the NuGet and pnpm packages |
| `code` | Semgrep. Reviewed false alarms are in `accepted-findings.txt`, with the reason |

`install-tools.sh` downloads pinned scanners to `~/.cache/noetrum-security`, checking the two binaries' SHA-256. Package names are
sent to osv.dev and rules come from semgrep.dev; source code stays on the machine.

Between runs, Dependabot opens pull requests for NuGet and pnpm packages with a known vulnerability (`.github/dependabot.yml`).

## The penetration test

It only attacks a server it started itself, on 127.0.0.1, and drops the database afterwards. Its webhooks point to
addresses that don't exist, and the fuzzer leaves webhook registration out, so nothing outside is contacted.

```bash
dotnet build
dotnet eng/security/Noetrum.PenTest/bin/Debug/net10.0/Noetrum.PenTest.dll --root . --output artifacts/security/dev --only escalation
```

| `--only` | Tries to |
| --- | --- |
| `tokens` | Get in with forged, expired, misdirected or missing tokens |
| `records` | Reach other people's tickets, notes, approvals and exports |
| `escalation` | Gain roles or access through groups, integration clients, rules and stale accounts |
| `keys` | Misuse API keys: from other networks, after revocation, beyond their limits |
| `agents` | Report other devices with a device's key, or take over their enrolment |
| `ssrf` | Make webhooks call internal addresses |
| `input` | Break the server with text and parameters it doesn't expect |
| `http` | Find missing headers, open CORS and error details |
| `matrix` | Call every operation as every built-in role, and compare with `permission-matrix.json` |
| `leaks` | Find keys, tokens and email addresses in the log and database |

**When you add an endpoint or change a role**, `matrix` fails until you run it with `--update-matrix` and review the diff.
The matrix shows who gets past an operation's permission check. Access to each record is checked after that, by `records`.

**To add an attack**, add a class in `Attacks/` and register it in `Program.cs`. Say what must hold, not what you tried, and
see it fail once against code without the defence.
