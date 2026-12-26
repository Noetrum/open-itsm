# People and groups

## People

People come from your identity provider: a person record is created the first time someone signs in, and their
name, email and linked group memberships are refreshed from later sign-ins. There is no local password. A person
only has the Self-Service role until someone assigns more (see [Roles and access](access.md)).

Anyone holding `people.read` (agents, managers, admins) can look people up by name; they see limited fields (name,
email, groups), never the identity provider claims.

## Groups

Groups (**Groups**, needs `groups.manage`, part of Security Admin) serve three purposes:

- **Assignment groups (teams)**: tickets are routed to a group and its members see them through the Group
  scope.
- **Role assignment**: a role assigned to a group applies to its members.
- **Approvers**: a group can be named as the approvers of an approval stage (such as the CAB).

Each group has a **key** (used in rules, approval policies and the API), a name and optional description.

### Membership

- **App-managed**: add and remove members in the app.
- **Linked to an identity provider group**: give the group an identity provider id (the value in the groups
  claim) when you create it. Membership then follows each person's token at sign-in. Members an administrator added by hand are never removed
  by synchronisation; members who came from the token are removed when they leave the provider group.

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
