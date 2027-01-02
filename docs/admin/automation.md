# Automation

Automation rules (**Automation**, Automation Admin, `automation.manage`) act on work items without anyone clicking.
They act *as the system*, beyond the access of the person who wrote them, which is why the role is privileged.

## After-save rules

An after-save rule has a type (it applies to that type and every derived type), one or more triggers, an optional
condition and a list of actions.

- **Triggers**: `workitem.created`, `workitem.updated`, `workitem.state_changed`.
- **Condition**: JSON Logic over the record (core fields at the root, extension fields under `ext`) and the event
  under `event` (`type`, `changedFields`, `fromStatus`, `toStatus`). Omit it to act on every trigger.
- **Actions**, run in order:

| Action | Does |
| --- | --- |
| Set fields | Sets title, description, priority or `ext.<field>` from expressions |
| Assign | Sets the assignment group and assignee (the assignee must be in the group) |
| Set status | Moves to a status, following the lifecycle's transitions |
| Create work item | Creates another item (for example a follow-up task) for the same requester |
| Add note | Adds a public or internal note written by the rule |
| Notify | Notifies the requester, assignee and/or assignment group in the app and by email |
| Call webhook | Sends a signed event to one webhook its owner subscribed to `automation.webhook` |

Rules run asynchronously after the save commits, in their configured order. Use **Test** to evaluate a saved or
draft rule against a sample record; nothing is changed.

## Scheduled rules

A scheduled rule uses the trigger `schedule` and a schedule instead of a condition:

- **Every** 15 minutes to 7 days.
- **Filter**: the same JSON Logic filter as the work item list, run in the database. Dates can be relative, such as
  `{"<": [{"var": "updatedAt"}, {"ago": [3, "days"]}]}` (untouched for three days) or `fromNow` for due dates.
- **Repeat every** (optional): by default a rule acts on an item once, and again only after the item changes. Set
  this to act again on unchanged items after that long, for example a daily reminder on items still waiting.

Typical uses: remind requesters of items pending for three days, close resolved items after five days, escalate
unassigned items after an hour. One run acts on at most `Automation__MaxScheduledItemsPerRun` items (default 100);
the rest wait for the next run.

## Recurring tickets

For work that comes back, such as a monthly check, **Admin → Recurring tickets** creates a ticket on a schedule. It needs
`workitems.schedule`, which Service Desk Managers have.

- **When**: every so many days, weeks (on the days you choose) or months, on a day of the month or on a weekday such as the second
  Tuesday, at a time in a time zone. In a shorter month, day 31 is its last day.
- **What**: a ticket of any type, with its fields, requester and team. You can schedule only what you could create yourself. For
  types with a due date, say how many days after it's created it's due.
- **Create none while the last one is still open** keeps unfinished work from piling up.

The list shows when each is next, the last ticket, and why there was none if something changed since, such as a requester who left or
a field that became required. It goes on with its next turn, so look at the list now and then. After an outage of the app, one
ticket makes up for the turns it missed. Automation rules, approvals and automatic assignment treat these tickets like any other.

## Safety limits

- **Chains**: a rule's change can trigger other rules, at most `Automation__MaxChainDepth` steps deep (default 3).
  A rule never re-triggers itself. Deeper chains are stopped and logged as skipped.
- **One at a time**: each scheduled rule's turn is claimed by one instance, and a rule locks each item while it
  acts on it, so two runs of the same rule never act on the same item at once.
- **Rules follow the rules**: actions go through the same validation, lifecycle and type rules as people's edits.
  An action that fails is recorded in the run log with its error.
- **Kill switch**: `Automation__Enabled=false` stops all automation without deleting rules, for example while
  investigating a rule that misbehaves. Disable a single rule from its page instead when you can.

## Run log

The **Automation** pages show the run log (`GET /api/v1/automation/runs`): every run, newest first, for all rules or
one rule, with its outcome (succeeded, failed, or skipped by the chain limit) and the work items it acted on. Every rule-made change also appears on the
ticket's timeline, tagged with the rule.

People with `automation.manage` also see the runs for a single ticket on its page, under **Automation runs**.
