# Roles and access

Access is a set of **permissions** (`area.action`, such as `workitems.update`), bundled into **roles**, assigned to
**people** or **groups**. Roles are additive. Everyone holds Self-Service; everything else is granted on purpose.
Manage roles at **Roles** and **Role assignments** (Security Admin).

## Scopes

Permissions on tickets are granted with a scope, which limits *which* tickets they apply to:

| Scope | Tickets |
| --- | --- |
| Own | Where the person is the requester or the creator (or the person it was requested for) |
| Assigned | Assigned to the person |
| Group | Assigned to one of the person's groups |
| All | Every ticket |

Several grants of the same permission add up: an agent with `workitems.read` at Assigned and at Group sees both.
Row-level access is enforced by the API on every query, export, report and search, not only in the web app.

## Built-in roles

Built-in roles can't be changed. To adjust one, clone it into a custom role.

| Role | Key | For | Privileged |
| --- | --- | --- | --- |
| Self-Service User | `self_service` | Everyone: raise requests, follow and comment on their own tickets, read knowledge | |
| Agent | `agent` | Work tickets assigned to them or their groups, [escalate them](jira-connector.md) and answer [live chats](live-chat.md); draft knowledge; read the CMDB and its history; see [releases](change-approval.md#releases) | |
| Team Lead | `team_lead` | Agent, plus assigning within their groups, group reports, approving, [bulk updates](configuration.md#commands) | |
| Service Desk Manager | `service_desk_manager` | All tickets, queues and SLAs, reports and [sharing them](reporting.md#sharing), bulk updates, [releases](change-approval.md#releases); sees software licences and contracts | |
| Change Approver | `change_approver` | Decide approvals they're named on (such as CAB members); no other ticket access | |
| Knowledge Manager | `knowledge_manager` | Review, publish and retire articles | |
| CMDB Manager | `cmdb_manager` | Maintain configuration items and relationships, one by one or in bulk, and see their history; record [software licences](cmdb.md#software-licences), [contracts and orders](cmdb.md#contracts-and-orders); look up people (owners); no ticket access | |
| Catalog Manager | `catalog_manager` | [Service catalog](service-catalog.md) items; look up people; no ticket access | |
| Configuration Admin | `configuration_admin` | Types, fields, rules, SLAs, queues, commands, the service catalog; no ticket access | |
| Approval Policy Admin | `approval_admin` | Approval policies | Yes |
| Integration Admin | `integration_admin` | Integration clients, API keys, webhooks | Yes |
| Automation Admin | `automation_admin` | Automation rules and their run log | Yes |
| Security Admin | `security_admin` | Roles, assignments, groups, who reports to whom; the audit log and email intake log | Yes |
| Settings Admin | `settings_admin` | [Limits changed in the app](installation.md#settings-changed-in-the-app) | Yes |
| Auditor | `auditor` | Read-only: all tickets (with internal notes), configuration items and their history, software licences, contracts, releases, reports, roles, the audit log | |
| System Administrator | `system_administrator` | Break-glass: everything | Yes |

The full permission list, with a description of each, is at `GET /api/v1/permissions` and on the **Roles** page.

## Privileged roles

A role is privileged when it holds a privileged permission: one that can grant access, mint credentials or act
beyond its holder's own access (roles, groups, people's managers, integrations, automation, approval policies, system settings).
Guardrails:

- Only holders of `roles.assign_privileged` can assign, revoke or edit privileged roles.
- Every privileged assignment **must have an expiry**, so standing admin access is always a dated decision. Renew
  it deliberately.
- Privileged roles can't be granted through identity provider group mappings (see
  [Identity](identity.md#mapping-provider-groups-to-roles)).
- Assignments are logged at Warning and audited.

Keep System Administrator for emergencies; give day-to-day admins the narrower role they need.

## Separation of duties

Nobody can assign or revoke roles for themselves or for a group they belong to, or edit a role they hold. A second
administrator has to do it. Only active people and existing groups can receive roles; integrations get permissions
through their own [permission list](integrations.md#permissions).

## Custom roles

Create a custom role from explicit grants or by cloning another role (**Roles → New role**). Edits use optimistic
concurrency: if someone else changed the role since you opened it, the save is refused and you reload. A role with
assignments can't be deleted; revoke them first. If an edit would make a role privileged while it has assignments
without an expiry, the edit is refused until those are reassigned with an expiry.

## Assigning roles

**Role assignments → Assign**: pick the role, a person or a group, and optionally an expiry (required for privileged
roles). Assigning to a Noetrum group grants the role to its current and future members. Expired assignments stop
applying immediately and stay listed (with *include expired*) for the record.

To review access, filter the list by role, group or person. With `roles.read`, a person's page also lists the roles they hold themselves and through their
groups, and a group's page lists the group's. Roles that sign-in groups get from the server's configuration aren't in any of these.

## Audit log

Every change to records and configuration is written to the audit log in the same transaction as the change: who
(person, integration or rule), when, what, and a field-level before/after diff. It is append-only and never deleted
automatically. Security Admins and Auditors (`audit.read`) search it at **Audit log** by record, actor and time range.
Because it shows ticket field changes, `audit.read` is effectively read access to ticket history; grant it
accordingly.
