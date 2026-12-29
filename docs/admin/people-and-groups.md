# People and groups

## People

People come from your identity provider: a person record is created the first time someone signs in, and their
name, email and linked group memberships are refreshed from later sign-ins. The [Entra connector](entra-connector.md) can
create people before they sign in and deactivate those who leave. There is no local password. A person
only has the Self-Service role until someone assigns more (see [Roles and access](access.md)).

Anyone holding `people.read` (agents, managers, admins) can look people up by name; they see limited fields (name,
email, groups, manager), never the identity provider claims.

### Managers

Record who someone reports to at **Roles → People** (`people.manage`, part of Security Admin). The manager is asked to
approve the person's requests when an approval stage is given by **the requester's manager**, and needs no role for it.

Setting managers decides who can approve, so `people.manage` is a privileged permission: a custom role that holds it can
only be assigned with an expiry. Nobody can change their own manager or make themselves someone's manager, and a
reporting line can't loop. Without a manager, requests that need one are refused rather than let through.

The [Entra connector](entra-connector.md) can set managers from Microsoft Entra ID. It never replaces one an administrator
chose. Scripts can set them with `PUT /api/v1/people/{id}/manager`.

## Groups

Groups (**Groups**, needs `groups.manage`, part of Security Admin) serve three purposes:

- **Assignment groups (teams)**: tickets are routed to a group and its members see them through the Group
  scope.
- **Role assignment**: a role assigned to a group applies to its members.
- **Approvers**: a group can be named as the approvers of an approval stage (such as the CAB).

Each group has a **key** (used in rules, approval policies and the API), a name and optional description.

### Membership

- **App-managed**: add and remove members in the app. If the group holds a privileged role, this also needs
  `roles.assign_privileged` (Security Admin has it), because members get the role.
- **Linked to an identity provider group**: give the group an identity provider id (the value in the groups
  claim) when you create it. Membership then follows each person's token at sign-in. Members an administrator added by hand are never removed
  by synchronisation; members who came from the token are removed when they leave the provider group.

The [Entra connector](entra-connector.md#group-memberships) can sync linked groups from Microsoft Entra ID instead, without waiting
for people to sign in.

Whoever controls membership of a linked group in the provider controls who gets the roles assigned to it here, privileged
ones included. Link privileged roles only to provider groups that are managed as carefully.

Linking is the easier option at scale: your existing joiner/mover/leaver process then keeps Noetrum teams correct.

### Large groups

Groups larger than `Notifications__MaxGroupRecipients` (default 50) aren't emailed member by member when a ticket is
routed to them. For big teams, rely on queues and saved views instead of notifications.

## Approver groups

Approval stages name their approvers by group (see [Change approval](change-approval.md)). Two conventions are set
up by the default policies:

| Group key | Purpose |
| --- | --- |
| `cab` | Change advisory board: approves normal changes after the team |
| `ecab` | Emergency change advisory board: approves emergency changes |
| `<team key>-approvers` | The people in a team allowed to give the team's approval (for example `network-approvers` for `network`) |

Create these groups before changes need approval; until a stage's group exists, the change stays unapproved
(fail closed). Approvers need the `workitems.approve` permission (Change Approver, Team Lead or Service Desk
Manager) to see and decide approvals.
