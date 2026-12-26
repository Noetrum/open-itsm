# Configuration management (CMDB)

The CMDB holds configuration items (CIs): the hardware, software and services you support, how they depend on
each other, and which tickets touched them. CMDB Managers (`cmdb.manage`) maintain it at **Configuration items**;
agents and managers with `cmdb.read` can browse it and link items to tickets.

## Configuration item types

CI types work like work item types (see [Types, fields and rules](configuration.md#types)): core types ship with
built-in fields and you can derive your own (`laptop` from Computer, `database_server` from Server) and add fields.

| Core type | For |
| --- | --- |
| Computer | Desktops, laptops and other end-user devices |
| Server | Physical and virtual servers |
| Application | Installed or hosted software |

Every CI has a name, a description and a status: **Active** (in service), **Inactive** (in stock, under
maintenance) or **Retired** (decommissioned; kept with its relationships and links for history). Retire items
instead of deleting them. Retired items can't gain relationships or new ticket links.

## Relationships

Relationships read "source *kind* target": an application **runs on** a server, a service **depends on** a
database.

| Kind | Example |
| --- | --- |
| Depends on | Payroll service depends on the payroll database |
| Runs on | Payroll application runs on `srv-app-01` |
| Hosted on | `srv-app-01` is hosted on the VMware cluster |
| Connected to | `srv-app-01` is connected to `switch-core-02` |
| Contains | The rack contains `srv-app-01` |
| Uses | The laptop uses the VPN service |

Each item may have at most `Cmdb__MaxRelationshipsPerItem` relationships (default 500), and each ticket at most
`Cmdb__MaxLinksPerWorkItem` linked items (default 100).

## Linking CIs to tickets

Agents link affected CIs to incidents, problems and changes from the ticket. A CI's page shows the tickets linked to
it, among those the viewer may read, so recurring trouble with one item is visible at a glance.

## Bulk import

**Configuration items → Import** creates up to 500 items at once of one type from a CSV file (a header row naming the columns). It is all or nothing: any
invalid row refuses the whole import, with errors by row. Rows naming an existing item of the same type and name are
left alone, so re-running an import is safe. Use **dry run** to check a file first.

## Synchronising from other systems

Discovery tools and asset systems keep the CMDB current through the API as [integrations](integrations.md). Each
integration links items to its own ids with `PUT /api/v1/cmdb/items/external/{externalId}` (or a batch of up to
100), creating or replacing the item.

### Identification rules

When a sync sends an id it hasn't linked yet, **identification rules** (**Configuration items → Identification
rules**, `cmdb.manage`) decide whether an existing item is the same thing, so items entered by hand or by another
tool aren't duplicated. A type has up to five rules, each of one to three fields (name or extension fields such as
serial number or MAC address), tried in order. Values are compared ignoring case and surrounding spaces. Derived
types inherit their ancestors' rules.

- A rule matching exactly one unlinked item of the same type links it to the integration and replaces it.
- A rule matching several items, or an item already linked to another integration, is refused (409) for a person to
  sort out, rather than guessed.
- Nothing matching creates a new item.

To detach an item from the integration that syncs it (for example one an identification rule claimed by mistake),
use **Unlink** on the item.
