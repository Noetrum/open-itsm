# Noetrum administrator guide

This guide is for the people who install, secure and configure Noetrum. It is versioned with the code, so the copy
in a release describes that release. Pages in the web app link to the section that covers them (the **Help** link
in each admin page's header).

| Page | Covers |
| --- | --- |
| [Installation and settings](installation.md) | Deploying, the database, reverse proxies, the settings reference, sample data |
| [Identity and sign-in](identity.md) | Connecting an OpenID Connect provider, claims, the first administrator |
| [Roles and access](access.md) | Built-in roles, scopes, custom roles, assignments, privileged roles |
| [People and groups](people-and-groups.md) | People from the identity provider, managers, groups, approver groups, the CAB |
| [Types, fields and rules](configuration.md) | Work item and CI types, fields, value lists, lifecycles, rules, commands, configuration packages |
| [Service levels](service-levels.md) | Business-hours calendars and SLA policies |
| [Service catalog](service-catalog.md) | What people can request, the questions asked, approval of requests |
| [Live chat](live-chat.md) | Letting requesters talk with the team about their ticket |
| [Change approval](change-approval.md) | Approval policies, stages, reminders and expiry |
| [Automation](automation.md) | After-save and scheduled rules, the run log, safety limits |
| [Configuration management (CMDB)](cmdb.md) | Configuration items, relationships, import, identification rules, source precedence |
| [Email and alerts](email-and-alerts.md) | Email intake, outgoing email, monitoring alerts |
| [Integrations](integrations.md) | Integration clients, API keys, allowed networks and origins, webhooks, the event feed |
| [Microsoft Entra connector](entra-connector.md) | Syncing people, managers and leavers from Microsoft Entra ID |
| [Microsoft Intune connector](intune-connector.md) | Syncing computers, phones and tablets from Microsoft Intune into the CMDB |
| [Device agent](device-agent.md) | Keeping Windows, macOS and Linux computers current, wherever they are |
| [AWS connector](aws-connector.md) | Keeping EC2 instances in AWS current in the CMDB |
| [Google Cloud connector](gcp-connector.md) | Keeping Compute Engine instances in Google Cloud current in the CMDB |
| [Azure connector](azure-connector.md) | Keeping Azure virtual machines current in the CMDB |
| [Jamf connector](jamf-connector.md) | Keeping Macs, iPhones and iPads managed in Jamf Pro current in the CMDB |
| [VMware connector](vmware-connector.md) | Keeping the virtual machines and hosts in vCenter current in the CMDB |
| [Discovery collector](collector.md) | Finding network devices, Linux and Windows computers on your own network |
| [Teams and Slack connector](chat-connector.md) | Posting ticket news to Microsoft Teams and Slack channels |
| [Jira connector](jira-connector.md) | Sending tickets to other teams' Jira projects and following the issues |
| [Reports](reporting.md) | Reports and dashboards people put together, and the OData feed for Excel and Power BI |
| [Accessibility and themes](accessibility.md) | What the web app supports, contrast, the light and dark themes |
| [Languages](languages.md) | The languages of the web app, and what is translated so far |
| [Operations](operations.md) | Health checks, logging, background workers, retention, backups, upgrades |

## Principles you'll meet everywhere

- **Deny by default.** A new person can only raise and follow their own tickets (Self-Service). A new integration
  can do nothing. Every other permission is granted on purpose.
- **Fail closed.** If a rule's condition can't be evaluated, a validation fails and a field stays required or
  read-only. If an approval stage can't be resolved, the change stays unapproved.
- **Everything is audited.** Changes to records and to configuration land in the audit log in the same transaction
  as the change. Security Admins and Auditors can read it at **Audit log**.
- **Settings vs. configuration.** *Settings* (this guide's [settings reference](installation.md#settings-reference))
  are deployment options in `appsettings.json` or environment variables, changed by whoever runs the server. A few
  limits can also be [changed in the app](installation.md#settings-changed-in-the-app).
  *Configuration* (types, rules, SLAs, roles, ...) lives in the database and is changed in the app or the API by
  people holding the matching permission.
- **API first.** Everything the web app does goes through the documented API (`/scalar` when
  [API docs](installation.md#settings-reference) are enabled), so every admin task in this guide can be scripted.
