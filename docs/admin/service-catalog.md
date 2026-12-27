# Service catalog

The catalog is what people can request from the portal: a laptop, access to an application, a desk move. Each
**item** has its own questions, the team that handles it and, if needed, an approval that has to be given before
work starts. Manage items at **Catalog** (Catalog Manager or Configuration Admin, `catalog.manage`).

Everyone who can raise tickets sees every active item. Requesting one creates a service request titled with the
item's name, with the answers attached.

## Items

| Setting | What it does |
| --- | --- |
| Name, summary, description, icon | What people see on the card and above the form |
| Category | Groups cards. Categories come from the `catalog_category` [value list](configuration.md#value-lists) |
| Approval | The [approval policy](change-approval.md#policies) requests need, or none |
| Assignment group, priority | Where requests go and how urgent they are |
| Created as | `service_request`, or a type of yours derived from it. Its fields, rules, lifecycle and SLAs apply |
| Has to say why | Makes the business justification required |
| Position | Order within the catalog, lowest first |
| Offered in the portal | Turn off to hide an item without deleting it |

Changing or deleting an item never changes requests already made: they keep the questions and answers they were
submitted with, and the approval they need.

If a derived type has required fields of its own, requests for the item are refused, because the catalog form only
asks the item's questions. Use questions rather than required type fields for items.

## Questions

An item can ask up to 30 questions: short or long text, one choice, several choices, yes or no, a whole number, a
date, or a person. Options are typed on the question or come from a value list, whose active values are offered. A
list can't be renamed or deleted while a question uses it.

- **Show it, depending on** an earlier yes/no or choice question asks a question only when it matters. A hidden
  question is never required, and an answer left in it is dropped.
- **Person** questions offer a directory search to staff who can look people up (`people.read`). Everyone else types
  a name, so the portal doesn't expose the directory.

Answers can't be edited after submission. To correct one, add a note or submit a new request.

## Approval

Choose an approval policy that covers **Catalog requests**. A typical one has a single stage given by
**the requester's manager**; add a group stage for, say, the application's owner.

- Approval is asked for the moment the request is submitted. If a stage has no one to give it, for example because
  the requester has no manager recorded, the request is refused and the requester is told why. Set managers at
  [People](people-and-groups.md#managers).
- The request can't move into an Active or Resolved status until it's approved. Closing (cancelling) it never needs
  approval.
- Changing the description, business justification or who it's for voids the approval; request it again from the
  ticket. Moving it between teams doesn't.
- A request keeps needing the policy it was submitted under, even if the item or policy is changed later. A policy
  can't be turned off while an offered item uses it, or deleted while any item or unclosed request does.
- Nobody gives two stages of a request. A second **requester's manager** stage goes to the next manager up.
- Closing a request withdraws an approval still waiting.
- Changing or removing the policy of an existing item, or deleting an item that has one, also needs `approvals.manage`.
  Creating a new item without a policy doesn't, so review new items for anything that should be approved. Every change
  to the catalog is in the [audit log](access.md#audit-log).

Service requests raised without the catalog (**Request something** in the portal, by email or through the API) don't
need approval.

## API

`GET /api/v1/catalog` lists what the caller can request and `POST /api/v1/catalog/{key}/requests` requests it.
`/api/v1/catalog-items` manages items. The answers are in `catalogRequest` when a single work item is read.
