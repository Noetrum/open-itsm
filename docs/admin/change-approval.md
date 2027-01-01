# Change approval

Changes, and requests for [catalog items](service-catalog.md#approval) that need it, are authorised through **approval policies** (Approval Policy Admin, `approvals.manage`; a privileged role,
because policies decide who gates work). Manage them at **Approval policies**.

## Policies

A policy covers one change type (`normal`, `emergency`, or your own) and lists **stages** that run in order. Each
stage must be approved before the next starts; any rejection rejects the change. Only one active policy may cover
a change type. A change type with no active policy needs no approval; standard (pre-approved) changes work this
way.

A policy can instead cover **catalog requests**. It has no change type: it applies to the catalog items that name it.

Noetrum seeds two policies, which you can edit or replace:

| Policy | Stages |
| --- | --- |
| Normal change | 1. Team approval (the assignment group's approvers group), 2. Change advisory board (group `cab`) |
| Emergency change | 1. Emergency change advisory board (group `ecab`) |

## Who approves a stage

| Approver source | Approvers |
| --- | --- |
| Team approvers | Members of the group whose key is the change's assignment group key plus a suffix (default `-approvers`): changes assigned to `network` are approved by `network-approvers` |
| Group | Members of a named group, such as `cab` |
| Person | One named person |
| The requester's manager | The manager recorded for the person the item is for ([Managers](people-and-groups.md#managers)). If that manager is involved, for example because they raised it, the next manager up is asked |
| Assignment group | Any member of the change's assignment group. Lets whoever routes the change choose its approvers; prefer Team approvers |

One approval from any approver completes a stage. Approvers need `workitems.approve` (Change Approver, Team Lead,
Service Desk Manager), except a requester's manager, who needs no role. All see their queue at **Approvals**, with the
change's plans, window and risk, or the request's answers and justification. The
requester, creator, assignee and the person it is for can't approve an item. If a stage's group doesn't exist or has no eligible members, the change stays
unapproved (fail closed); see [Approver groups](people-and-groups.md#approver-groups).

## Approval and editing

- A change can't move into an Active or Resolved status without approval under its policy. Closing (cancelling)
  a change never needs approval.
- Approvers sign off on what they saw. Editing a **material field** (title, description, assignment group, change type,
  risk, impact, planned start and end, implementation, backout and test plans) voids pending and granted approvals;
  approval must be requested again. While the change is being worked (Active), such edits are refused.
  Even a small correction to the title counts, because approvers may know the change by its title alone. Adding notes
  is always allowed.
- Editing a policy doesn't affect approvals already requested; they keep the stages they started with.
  Changes approved under the earlier version need approval again before work starts; approved catalog requests don't.

## Reminders and expiry

- Approvers of a waiting stage are reminded after `Approvals__ReminderAfter` (default 24 hours), up to
  `Approvals__MaxReminders` times (default 3).
- Set `Approvals__ExpireAfter` to expire a stage that waited too long: the change stays unapproved and the
  requester is told to ask again. Off by default.

The **Change calendar** shows changes by their planned window and flags overlaps. Anyone who can create work items can raise one there with
**New change**, or from **New** on the work items page, which lists every type they can create, including your own.

## Releases

A release groups changes that go out together. Open **Changes**, then **Releases**. Each has a status, a planned window and a plan: the
steps, how it's tested and how to go back.

- Seeing releases needs `releases.read`, which Agents, Team Leads, Service Desk Managers and Auditors have. Creating and changing them needs
  `releases.manage`, which Service Desk Managers have.
- A change is in one release at most, and a release has up to 200 changes. Only changes can be added, not other tickets.
- A release doesn't give access to its changes. Everyone sees the ones they can open, and how many others there are.
- Changes planned outside the release's window are marked, and so are those still open once it's completed.
- Moving a release to another status does nothing to its changes: each still needs its own approval. Deleting a release keeps them too.
