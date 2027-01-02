# Types, fields and rules

Noetrum is extended by configuration, not code. Configuration Admins (`metadata.manage`, `rules.manage`) shape what
tickets and configuration items look like and how forms behave.

Everything here is set up under **Admin**: **Types and fields**, **Value lists**, [Commands](#commands) and
[Packages](#moving-configuration-between-environments).

The same settings are available through the API (`/api/v1/types` and `/api/v1/lists`).

## Types

Every record has a **type**. Types form a tree:

- **Families** shipped in code: work items (`work_item`), configuration items (`configuration_item`) and records.
- **Core types** derived from them: Incident, Service Request, Problem, Change and Task for work items; Computer,
  Server and Application (and the others listed in [CMDB](cmdb.md#configuration-item-types)) for configuration
  items. Core types come with their own built-in fields (category, impact, urgency, ...).
- **Your types**, derived from any core type or from another of your types, to any depth: for example
  `hardware_request` from Service Request, or `laptop` from Computer.

A derived type inherits its ancestors' fields, rules and lifecycle, and behaves as its core type everywhere else
(SLA, approvals, reports, the portal). Mark a type *abstract* when it only groups others and nobody should create
records of it directly. Type keys are lowercase (`a-z`, `0-9`, `_`) and permanent.

**Admin → Types and fields** shows the tree. Open a type to see its fields and where each comes from, to add a field, or
to select **Derive a type**.

## Fields

Core work item types have built-in ITIL fields stored in their own columns:

| Type | Built-in fields |
| --- | --- |
| Incident | Category, subcategory, channel, severity, impact, urgency, major incident, resolution code and notes |
| Service request | Category, subcategory, channel, impact, urgency, requested for, due, business justification, fulfilment code and notes |
| Problem | Category, subcategory, impact, urgency, root cause, workaround, known error, resolution code and notes |
| Change | Category, change type, risk, impact, planned start and end, implementation, backout and test plans, closure code and notes |

Requesters see category, subcategory and business justification in the portal; agents see the rest. Configuration
item types come with built-in extension fields instead (see [CMDB](cmdb.md#built-in-attributes)). Add your
own **extension fields** to any type; derived types inherit them.

| Field type | Holds |
| --- | --- |
| Text, Long text | Text, with an optional maximum length |
| Whole number, Number | Numbers |
| Boolean | Yes/no |
| Date, Date and time | Dates (date-times are stored in UTC and shown in the viewer's time zone) |
| Choice, Multiple choice | Values from a [value list](#value-lists) or inline options |
| Person, Group | A person or group |
| Reference | Another record of a given type |

Options when adding a field: label and description, required (always or *required when* a condition holds), sort
order on the form, and **indexed**, which marks fields people look records up by. (Creating the matching database
index automatically is planned; until then, ask your database administrator to index heavily filtered fields.)

Select **Edit** next to a field to change it later. Everything can change except what stored values depend on: the key,
what the field holds, and the value list or type it refers to. Options can be added but not removed, and the longest
text allowed can grow but not shrink. Making a field required doesn't touch existing records, but each needs a value the
next time someone saves it. Fields can't be removed, because records may hold values; hide them with a *show only when*
rule instead.

Under **Translations**, write the label, help text and options for people who use Noetrum in
[another language](languages.md#translating-your-fields).

Your types can be renamed and described with **Edit** too. What a type is derived from never changes.

## Value lists

Choice fields and statuses take their values from **value lists** (**Admin → Value lists**, or `/api/v1/lists`). Each value has a permanent
key, a label, a sort order, an active flag and, for status lists, a state category. Values can be relabelled or
deactivated but never removed, so stored records stay valid: a record keeps an inactive value it already has but
can't pick one anew. A value can name a parent value (subcategory → category) so forms show only the children of
the selected parent.

Noetrum seeds lists for the built-in fields (incident and request categories and subcategories, channels,
resolution codes, ...). Edit their values to match your organisation; the lists themselves can't be deleted while
fields use them.

Under **Translations**, write the values' labels for people who use Noetrum in [another language](languages.md#translating-your-fields).

**Change key** on a list's page gives one of your lists another key, for example when an upgrade brings a built-in list with the same one.
Fields and lifecycles that use the list move with it, and records don't change. Integrations and saved packages that name the old key have
to be updated. Lists behind built-in fields keep their keys.

## List columns

**List columns** sets which columns the Work items and Configuration items lists show, and in which order, for everyone who
hasn't chosen their own. Any field can be one, including those you added. **Save for everyone** applies it the next time a list
is opened, and **Use the standard columns** followed by saving goes back to those that come with Noetrum.

People can still pick their own columns with **Columns** above a list. **Reset columns** there returns to yours. Columns only change
what a list shows, not who may see what. Changes are in the audit log, but [packages](#moving-configuration-between-environments)
don't carry them.

## Lifecycles

A **lifecycle** is a type's statuses, its initial status and the transitions allowed between them. Types without
their own lifecycle inherit their parent's, or use the built-in default. Every status maps to a fixed state
category (New, Active, Pending, Resolved, Closed), which is what SLAs, reports and automation rely on, so a custom
lifecycle never breaks them. A status's category can't change once a lifecycle uses it: add a new status and
deactivate the old one instead.

To give a type its own lifecycle:

1. Under **Admin → Value lists**, make a list, tick **These values are statuses** and choose each value's state. The
   built-in status list can't be changed.
2. Under **Admin → Types and fields**, open the type and select **Give it its own lifecycle**. It starts as a copy of the
   one the type follows now.
3. Choose the list and the status new records start in, then tick the statuses each status may move to. The page points
   out statuses nothing leads to and lifecycles that can never finish.

It applies as soon as you save. Records whose status the new lifecycle doesn't have keep it, and can be moved to any
active status. **Remove** puts the type back on the lifecycle of the type it's derived from.

## Rules

Rules are attached to a type and inherited by its derived types. A derived type can override or disable an
inherited rule by using the same rule key. Conditions are JSON Logic expressions, evaluated the same way in the
browser and on the server.

| Kind | Effect |
| --- | --- |
| Validation | The record can only be saved when the condition holds; otherwise the message is shown |
| Default | On create, fills an empty field |
| Calculated | The field is always computed; people can't set it |
| Read-only | People can't change the field while the condition holds |
| Visible | Shows the field on the form only while the condition holds (a form hint, not a security control) |
| Allowed options | Limits a choice field's options (dependent picklists) |
| Set fields | Before save, sets fields (including assignment) when the condition holds |

A rule can't set **Requested for**, because the person named there can read the ticket. A rule saved before this was
refused still runs, but skips that field and logs a warning. Rules can route tickets to a team, whose agents then see them.

Rules run in a fixed order on every save, from any source (web, API, email, automation): read-only check, defaults
(create only), calculated values, set-field rules, calculated values again, then validation. Rule-made changes are
tagged with the rule in the audit trail. If a condition can't be evaluated, the rule **fails closed** (a validation
fails, a field stays required or read-only).

Rules are at the bottom of a type's page under **Admin → Types and fields**, and managing them needs `rules.manage`:

- **Add rule** writes a new one. Choose what it does, the field it's about and its conditions. A default or calculated
  value can be chosen, or worked out from the record by a JSON Logic formula.
- **Try rules** runs every rule of the type, with the one you're writing, on a made-up record and shows whether it would
  be saved, what rules set, and which fields end up required, read-only or hidden. Nothing is saved. Through the API it's
  `POST /api/v1/types/{key}/rules/dry-run`.
- **Override** replaces an inherited rule for this type and the types derived from it. **Switch off** stops it applying to
  them. Deleting the override, or **Switch on**, brings the inherited rule back.

Rules apply from the next save as soon as they're saved.

## Commands

**Commands** (**Commands** page, `metadata.manage`) are one-click updates agents run from a ticket: a preset set of
field changes, such as *Escalate to network team* (assignment group and priority) or *Waiting for customer* (status
Pending), optionally with a note. The note template is editable before the agent runs the command, and its
visibility (public or internal) is set per command.

Choose the fields and their values by name, or select **Edit as JSON** to work on the same settings as a JSON merge
patch, for example to paste one from another environment. You can switch between the two at any time. Values the
builder has no input for, such as a field that only a derived type has, are kept as they are.

A command belongs to a type and is offered on that type and its derived types. It can change any field except the
title and description. It runs as the agent clicking it, with their permissions, rules and lifecycle, so a command
never grants anything: if the agent couldn't make the change by hand, the command fails the same way.

For a one-off change, nobody needs to define a command: Team Leads and Service Desk Managers select **Bulk update** on the Work items
page and choose the fields there. It needs `workitems.bulk_update`, and changes only tickets the person can edit anyway. To give it
to others, add it to a [custom role](access.md).

A bulk update, or a command run on several tickets, can be undone for 30 days: select **Undo** when it's done, or later **Bulk update**
and then **Undo an earlier one**. Each ticket gets back the values it had. Anything changed again since is left alone and listed, and so are
tickets that can't go back, for example because their status doesn't allow it. Notes stay. People with `workitems.bulk_update` can undo their own, and
System Administrators anyone's; to let someone else do that, add `workitems.undo_any` to a custom role.

Under **Roles**, tick the roles that may see and run a command, for example Team Lead and Service Desk Manager for
*Declare a major incident*. With none ticked, everyone who can edit the ticket can run it. Roles limit the command,
not the edit: someone who can change a ticket can still make the same change by hand. If every ticked role is later
deleted, nobody can run the command until you choose others.

Agents can also run a command on several tickets from the **Work items** list: tick tickets, or search for them,
then select **Run a command**. **Check** shows which tickets would change and how many are left out, because the
command isn't for their type or the agent can't change them. Nothing changes until the agent confirms. A command
runs on at most 200 tickets at a time ([a setting](installation.md#settings-changed-in-the-app)), and any it couldn't change are listed with the reason.

Commands for **configuration items** are made on the same page: choose a configuration item type. They set the
status, the support group and the type's own fields, and have no note. People with `cmdb.manage` run them from an
item's page or [on many items at once](cmdb.md#changing-many-items-at-once).

## Moving configuration between environments

**Packages** (`/api/v1/metadata/package`) exports configuration as one JSON document, to import into another
environment (test to production, for example) or keep under version control. It covers value lists, types
with their fields, rules and lifecycles, SLA calendars and policies, approval policies, catalog items, commands and
automation rules. An export holds what you have permission to manage, and the page says what it left out.
Importing a section needs the same permission as editing it.

You choose what goes in, both when you export and when you import. A type goes as a whole, with its fields, rules and lifecycle.

- The page says when something you selected uses something you didn't, such as a policy's calendar, and can add it. It can't
  see everything: a condition that depends on a status or on a setting elsewhere isn't noticed until the import is checked.
- On import, **Leave out what can't be imported** takes out the entries that conflict or are invalid, so the rest can go in. After
  any change to the selection, check it again.
- Leaving something out never deletes it from the environment you import into.

Imports are additive and all-or-nothing: anything new is added, values are added to existing lists, and if
anything you selected conflicts with what's already there or is invalid, nothing is imported and every problem is reported. The
page checks the package first and shows what would happen before you import it.

Choose **Update existing definitions** when the target should match the package: entries that differ take
the package's version, including whether they are active. Anything the package doesn't mention is never
deleted. A difference in what a type is derived from or what a field holds still stops the import, because those can't
change once created.

Translations of fields and values go along. A package that has none for a field or value, such as one from an older version, leaves the ones already there.

Packages name groups by key, people by email address and webhooks by name, because their ids differ between
environments. Before importing:

- Create the groups and webhooks the package names. Webhooks must be subscribed to `automation.webhook`.
- Ask people it names, such as a named approver, to sign in once. Their email address must be verified by the
  identity provider.
- Export with `people.manage` if the package names people. Without it you can't see email addresses, so the export
  has ids that only work in the environment they came from.

Automation rules start working as soon as they are imported if they're enabled in the package. To script imports,
or check an environment for drift, see [Configuration packages](../../README.md#configuration-packages).
