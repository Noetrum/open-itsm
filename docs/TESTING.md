# Help test agents and integrations

Noetrum's agent and connectors have automated tests, but those mostly run against stand-ins for the other system. Most have never met
the real one, because the project has no funding for test accounts and hardware. If you have one of these systems, a short test helps a lot,
and "it just worked" is as useful as a bug report.

## What needs testing

| Part | Tried for real so far | What would help |
| --- | --- | --- |
| [Device agent](admin/device-agent.md) on Windows | No | Dry run, then the `.msi` and its scheduled task |
| [Device agent](admin/device-agent.md) on macOS | No | Dry run, then the launchd job |
| [Device agent](admin/device-agent.md) on Linux | Dry run in an Ubuntu 24.04 container | Physical computers, other distributions, the packages and the systemd timer |
| [Collector](admin/collector.md) over SNMP | Net-SNMP on one Linux machine | Switches, routers, printers and other network equipment |
| [Collector](admin/collector.md) over SSH | OpenSSH on one Linux machine | Other distributions |
| [Collector](admin/collector.md) over WinRM | No | Windows, with Kerberos and with NTLM |
| [Azure](admin/azure-connector.md), [AWS](admin/aws-connector.md), [Google Cloud](admin/gcp-connector.md) | No | Dry run on an account with a few virtual machines |
| [VMware](admin/vmware-connector.md) | No | Dry run against a vCenter |
| [Jamf](admin/jamf-connector.md) | No | Dry run against Jamf Pro |
| [Intune](admin/intune-connector.md), [Entra](admin/entra-connector.md) | No | A test tenant and a test Noetrum |
| [Jira](admin/jira-connector.md) | No | Escalating a ticket to a test project |
| [Teams and Slack](admin/chat-connector.md) | No | Posting to a test channel |
| [Excel and Power BI](admin/reporting.md#reports-in-excel-and-power-bi) | No | Loading and refreshing the feed |

## Test safely

- Use a test system or account where you can, and only systems you're allowed to test.
- Start with a dry run where there is one. It reads the other system, logs what it would report, and sends nothing.
- Give the connector only the read access its page asks for, and remove that access and its secrets afterwards.
- Intune, Entra, Jira, Teams and Slack have **no dry run**. Use a Noetrum installation made for testing with them, never your real one.

## Do a dry run

| Part | Setting | Needs a running Noetrum |
| --- | --- | --- |
| Device agent | `--Agent:DryRun=true` | No |
| Azure, AWS, Google Cloud, VMware, Jamf | `Sync__DryRun=true` | No |
| Collector | `Scan__DryRun=true` | Yes, it first asks which devices are known |

Where no running Noetrum is needed, its address must still be filled in, and for the connectors a key too. Made-up values will do:
`Noetrum__Url=https://itsm.example.com` and `Noetrum__ApiKey=unused`. Follow the connector's page for the rest, and skip its steps in Noetrum.

The agent needs only the .NET 10 SDK and a copy of this repository. Run this as an administrator, or with `sudo`:

```bash
dotnet run --project src/Connectors/Noetrum.Connectors.Agent -- --Agent:DryRun=true --Noetrum:Url=https://itsm.example.com
```

Then compare the log with what you know about the devices:

- Are all of them there, and none twice?
- Are the name, serial number, maker, model, addresses and operating system right?
- Is anything empty that the other system does know?

## Tell us how it went

[Open an issue](https://github.com/Noetrum/open-itsm/issues/new?template=tested-for-real.md) with what you tested, its version, and what was
right or wrong.

**Issues are public.** Logs contain computer names, serial numbers, network addresses and installed software. Replace them, and never
post keys, passwords or tenant ids. A description in your own words is enough.
