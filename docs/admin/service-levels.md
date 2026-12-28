# Service levels

Service Desk Managers and Configuration Admins (`sla.manage`) define response and resolution targets at
**Service levels**.

## Business-hours calendars

A calendar says when the clock runs: working hours per weekday in an IANA time zone (`Europe/London`,
`America/New_York`), plus holidays, or *always open* (24x7). Targets are counted in business minutes of the
policy's calendar, so a four-hour target raised on Friday at 16:00 against a 09:00–17:00 Monday–Friday calendar is
due Monday at 12:00. Changing a calendar affects running timers from their next check. A calendar used by a policy
or a timer can't be deleted.

## SLA policies

A policy has a type, an optional condition, a calendar, and a response and/or resolution target in minutes.
When a work item is created, the first enabled policy (by order, then key) whose type is the item's type or an
ancestor of it, and whose condition holds, starts its timers. Typical set-up for incidents:

| Order | Policy | Condition | Response | Resolution |
| --- | --- | --- | --- | --- |
| 10 | P1 incidents | priority = 1 | 15 min | 4 h (24x7 calendar) |
| 20 | P2 incidents | priority = 2 | 30 min | 8 h |
| 30 | Other incidents | (none) | 4 h | 3 days |

Items keep the targets they started with: editing or deleting a policy doesn't change items already created. A
condition that can't be evaluated doesn't match, and the next policy is tried.

## How the clocks run

- Both timers start when the item is created.
- **Response** is met by the first public note from someone other than the requester, or the first move out of the
  New state category (taking the item on, asking the requester something, resolving it).
- **Resolution** runs in New and Active, pauses in Pending (waiting for the customer or a supplier), and is met in
  Resolved or Closed. Reopening resumes it with the time already used.
- A timer warns once it has used `Sla__WarningPercent` of its target (default 75%) and breaches at the target. Both
  notify the assignee (or, when nobody is assigned, the assignment group), appear on the ticket, and are events automation and webhooks can react
  to.

## SLAs in the work item list

The **Work items** list has an **SLA** column with the one timer that needs watching: a target already missed, or
else the one due next, with the business time left. It turns amber once three quarters of the target is used and
red when the target passes. *Paused* means the item is waiting in Pending, and a dash means no SLA applies. The
figures refresh every minute. The list can't be sorted or filtered by SLA yet.

## Reporting on SLAs

The **Dashboard** shows, for each timer, the share of items created in the chosen period that met their
target, and how many open items are past a target. A timer counts as missed as soon as its target passes,
even before the breach check records the breach and sends the notification. Team Leads see figures for
their groups' items, Service Desk Managers see figures for every item. The figures are left out when more
than 50,000 items are in scope. Choose a type or a shorter period to bring them back.
