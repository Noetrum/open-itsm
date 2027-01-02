# Configuration management (CMDB)

The CMDB holds configuration items (CIs): the hardware, software and services you support, how they depend on
each other, and which tickets touched them. CMDB Managers (`cmdb.manage`) maintain it at **Configuration items**;
agents and managers with `cmdb.read` can browse it and link items to tickets.

## Configuration item types

CI types work like work item types (see [Types, fields and rules](configuration.md#types)): core types ship with
built-in fields and you can derive your own (`laptop` from Computer, `database_server` from Server) and add fields.

| Core type | Derives from | For |
| --- | --- | --- |
| Hardware | | Abstract: physical or virtual equipment |
| Computer | Hardware | Desktops, laptops and other end-user devices |
| Server | Computer | Physical and virtual servers |
| Hypervisor Host | Server | Servers that run virtual machines |
| Mobile Device | Computer | Phones and tablets |
| Network Device | Hardware | Routers, switches, firewalls, load balancers, access points |
| Application | | Installed or hosted software |
| Database | Application | Database instances |
| Cloud Resource | | Anything run by a cloud provider: app services, storage accounts, managed databases |
| Certificate | | TLS and signing certificates, and when they expire |
| Business Service | | A service as the business sees it (email, payroll), which the other items support |

Model business services and relate the applications, databases and servers behind them (*Payroll* **depends on**
*Payroll app*, which **runs on** `srv-app-01`), so an incident on one item shows which services it affects.

### Built-in attributes

Each core type comes with the attributes most CMDBs record, as ordinary extension fields (so they appear on forms,
in CSV imports and in identification rules, and admins can add rules to them):

| On | Fields |
| --- | --- |
| Every CI | Environment (Production, Staging, Test, Development, Disaster recovery), Business criticality (tiers 1-4), Business owner, Technical owner, Location, Lifecycle stage, In service since, Support ends, Retired on |
| Hardware | Asset tag, Serial number, Manufacturer, Model, Host name, IP address, MAC address, Purchased, Warranty expires |
| Computer | Used by, Operating system, OS version, Disk (GB) |
| Server | CPU cores, Memory (GB), Virtual machine |
| Hypervisor Host | Hypervisor, Cluster (plus the Server fields) |
| Mobile Device | IMEI, Phone number (plus the Computer fields) |
| Network Device | Role (router, switch, firewall, ...), Firmware version |
| Application | Vendor, Version, URL, Data classification (Public, Internal, Confidential, Restricted), Recovery time and recovery point objectives |
| Database | Engine (plus the Application fields) |
| Cloud Resource | Provider, Account or subscription, Resource type, Resource ID |
| Certificate | Subject, Issuer, Thumbprint, Expires |
| Business Service | Customer facing, Service hours, Recovery time and recovery point objectives |

Serial number, asset tag, host name, IP and MAC addresses, IMEI, resource ID and thumbprint are marked indexed, since syncs and searches look items
up by them. The value lists (`ci_environment`, `ci_criticality`, `ci_lifecycle_stage`,
`ci_data_classification`, `ci_cloud_provider`, `ci_network_role`) are yours to edit. These fields
are added at startup when missing; if you already had a field or type with the same key, yours is kept.
A type of yours that has a built-in type's key doesn't get the built-in type's own fields.

### Status

Every CI also has a name, a description, a support group and a status: **Active** (in service), **Inactive** (in stock, under
maintenance) or **Retired** (decommissioned; kept with its relationships and links for history). Retire items
instead of deleting them. Retired items can't gain relationships or new ticket links.

**Lifecycle stage** says more: Planned, On order, In stock, In use, In maintenance, Awaiting disposal or Disposed, from
a list you can edit. It is information only. Changing it doesn't change the status, and only the status affects
what can be done with an item.

## Searching

The **Configuration items** page searches names and descriptions, and narrows by type, status, when an item was last
synced and what [expires soon](#expiry-reminders). **Advanced search** goes further: choose a type to search by any of
its fields, such as *Memory is at least 64* or *Warranty expires is in the next 90 days*, combine conditions with
nested and/or groups, or edit the search as JSON. It starts from the simple filters you had. The page's address holds
the search, so you can bookmark it or send the link to a colleague.

The search box also takes conditions on any field, including your own: `manufacturer:apple`, `type:server -status:retired` or
`warranty_expires_on:+30d`. **Search tips** on the page has examples, and the README's
[Searching by field](../../README.md#searching-by-field) lists everything.

## Choosing columns

**Columns** above the list adds, removes and reorders what it shows: support group, description, any custom field and more. Fields
come from the types in the list, so filter by a type to see its own. Everyone sets their own columns, and **Reset columns** goes
back to the default ones, which a Configuration Admin can [change for everyone](configuration.md#list-columns). The Work items page works the same way, and a saved view there can keep its own columns.

## Changing many items at once

**Commands** are one-click edits, such as *Retire* or *Hand to the server team*. A Configuration Admin defines them on
the **Commands** page (see [Commands](configuration.md#commands)) for a type and the types derived from it, and can
limit them to roles. CMDB Managers run them from an item's page, or on many items from the list:

1. Search for the items, and tick some if you don't want all of them.
2. Select **Run a command**, choose the command, and whether to run it on the selected items or on everything the search
   matches.
3. **Check** lists the items it would change, how many are left out and how many an integration syncs. The next sync
   of those can replace the change. Nothing changes until you confirm.

Every item is edited as you, with its type's rules, and shows in the audit log like any edit. Items that refuse the
command are skipped and listed with the reason. A run changes at most 200 items
([a setting](installation.md#settings-changed-in-the-app)).

## Bulk update

To set fields on many items once, without defining a command, search for them and select **Bulk update**. Choose the type,
which decides the fields on offer, add the fields and their values (or tick **Clear this field**), and select **Check** to see what
would change before confirming. It needs `cmdb.bulk_update` besides `cmdb.manage`; CMDB Managers have both. The limit and the handling of refused and synced items are those of commands.

A bulk update, or a command run on many items, can be undone for 30 days: select **Undo** when it's done, or later **Bulk update** and then
**Undo an earlier one**. Values changed again since, by a person or a sync, are left alone and listed. People with `cmdb.bulk_update` can undo their
own, and System Administrators anyone's; to let someone else do that, add `cmdb.undo_any` to a custom role.

## History

Each item's page ends with its history: who changed which fields, from what to what, and when, including changes made by a
sync. Agents, Team Leads, Service Desk Managers, CMDB Managers and Auditors see it; to show it to others, add `cmdb.read_history` to a
[custom role](access.md). Relationships, linked tickets and "last seen" times aren't in it; Auditors find
relationship and link changes in the audit log. A ticket's page shows its history on the timeline, where **Notes** and
**History** show only one or the other.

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

Each item may have at most 500 relationships, and each ticket at most 100 linked items; administrators can
[change both in the app](installation.md#settings-changed-in-the-app).

### Impact map

**Impact map**, on an item with relationships or a ticket with linked items, draws what an outage or a change would affect: what needs the item, what needs
that, and so on. It can also show the other way round: what the item needs to work. **Show list** gives the same in words, with the reason for each.

- What depends on, runs on, is hosted on or uses an item is affected by it. So is everything an item contains, such as the servers in a rack.
- **Connected to** isn't followed, because it doesn't say which side needs the other. To have a server count as affected by its switch, record that it
  depends on it.
- Retired items are left out. The map shows up to 200 items and 10 steps, and says when there are more.

The map is only as complete as the relationships recorded.

## Expiry reminders

Noetrum reminds people before something they look after runs out. It watches three dates on every CI that isn't
retired:

| Date | On | Field key |
| --- | --- | --- |
| Expires | Certificates | `expires_on` |
| Warranty expires | Hardware | `warranty_expires_on` |
| Support ends | Every type | `support_ends_on` |

A date field you add to your own type under one of these keys (such as `expires_on` on a licence type) is watched too.

- **Who:** the CI's *technical owner*, or its support group when it has none or they're no longer active. Items with
  neither can't be reminded about, so keep one of them filled in. Someone named as an owner sees the item's name and
  date in the reminder, but needs `cmdb.read` (such as the Agent role) to open it.
- **When:** 30 days before the date, again a week before, and once after it has passed. Change the 30 days, or turn
  reminders off with 0, under **Admin → Settings**. Reminders go by the date in UTC; the list's **Expiring soon** goes by your own. A renewed item, with a new date, starts
  again.
- **How:** everything due for the same person or group on the same check arrives as one notification, in the app and
  by email if they haven't muted it.

Dates that passed more than a week ago get no reminder, so importing old records doesn't raise years of expired
warranties. Tick **Expiring soon** on the Configuration items page to see everything in the reminder period.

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

The [Intune connector](intune-connector.md) does this for computers, phones and tablets. A batch can also:

- **merge** (`"mode": "Merge"`), for a system that knows only some of the fields: what it leaves out stays as people
  set it. Otherwise each sync replaces the whole item;
- name people by how they sign in rather than by Noetrum's own ids;
- be followed by a report of items the system no longer has. They can be made Inactive or Retired, their page says since when
  they've been missing, and they get their earlier status back if the system sends them again.

### Discovery collectors and agents

Tools that find devices, rather than keep their own records of them, use the discovery API instead. They report what a
device is (serial number, addresses, operating system, size), and Noetrum decides which fields that fills in. Give such
an integration `cmdb.discover` and nothing else. It can then report devices and say which of its own are gone, but can't
read the CMDB, choose an owner or status, or touch anything that isn't hardware.

- [Identification rules](#identification-rules) and [source precedence](#source-precedence) apply as for any sync, and
  a report changes only what it mentions. Declare rules for the hardware types first, or devices entered by hand are duplicated.
- Placeholder serial numbers ("To be filled by O.E.M."), empty MAC addresses and loopback or link-local IP addresses are
  ignored, so devices sharing one aren't taken for the same item.
- A device's type counts the first time only. After that the item keeps its type, whatever a report says.
- Identification rules compare items of exactly the same type. If you use your own types, such as `laptop`, have the tool report those.

Noetrum's own [discovery collector](collector.md) and its connectors for [AWS](aws-connector.md), [Azure](azure-connector.md),
[Google Cloud](gcp-connector.md), [Jamf Pro](jamf-connector.md) and [VMware](vmware-connector.md) work this way. For tools of your own, the [feature reference](../../README.md) has the requests. Agents that
run on the devices themselves each [enrol for a key of their own](integrations.md#device-agents), which reports only that device. Noetrum's
own is the [device agent](device-agent.md).

### Installed software

A tool that reports a device can also report what's installed on it, with the same `cmdb.discover` permission. The device's page
then lists it under **Installed software**, with the version, publisher and since when it was seen. **Configuration items → Software**
lists every program with the number of devices that have it, and a program's page shows which devices have which version. Anyone who
can read the CMDB can see this.

- A device has one list. Each report replaces it, whichever integration sends it; source precedence doesn't apply.
- Programs are told apart by name and publisher exactly as reported, so one that puts its version in its name appears once per version.
- Retired items don't count. Items that are missing or inactive do, with what they last reported.
- Changes to the list aren't in the audit log and don't send events.

### Software licences

**Configuration items → Licences** compares what was bought with what's installed. CMDB Managers record licences (`licences.manage`);
Service Desk Managers and Auditors can see them too (`licences.read`).

1. Choose **New licence** and name it, such as the product it's for.
2. Add the programs it covers, found among the installed software. A program can be covered by one licence only, so nothing is counted twice.
3. Record each purchase: the number of devices, from when and until when it's valid, and its order or agreement number. Leave the number
   empty for a site licence.

- **Used** counts the devices that have any of the programs, in any version. A device with several of them counts once, and retired items don't count.
- **Owned** adds up the purchases that are valid today. One that ended stays as a record and no longer counts.
- Only devices whose software is reported can be counted.
- Licences are counted per device, not per user or processor core.
- **Don't record licence keys**: everyone who can see licences would see them.

### Contracts and orders

**Configuration items → Contracts** records what was agreed with suppliers. CMDB Managers keep the records (`contracts.manage`); Service Desk
Managers and Auditors can see them, including amounts (`contracts.read`).

- Add the **supplier** first, with how to reach them. A supplier with contracts or orders can't be deleted;
  the number of them in the list of suppliers leads to them.
- A **contract** runs for a time, such as support or a lease. With a last day and a notice period, the list shows by when to give notice, and warns
  60 days before.
- An **order** is something bought once. The list shows when it's late.
- Link the configuration items it's for. Each item's page then lists its contracts and orders.
- Amounts are kept in the currency you enter, and aren't converted or added up.
- Set a contract to **Ended** or an order to **Received** rather than deleting it, to keep the record.

Noetrum doesn't send orders, and they don't go through approval.

### Identification rules

When a sync sends an id it hasn't linked yet, **identification rules** (**Configuration items → Identification
rules**, `cmdb.manage`) decide whether an existing item is the same thing, so items entered by hand or by another
tool aren't duplicated. A good starting point for hardware is serial number, then MAC address, then asset tag. A type
has up to five rules, each of one to three fields (name or extension fields such as
serial number or MAC address), tried in order. Values are compared ignoring case and surrounding spaces. Derived
types inherit their ancestors' rules. The page lists the types that have rules of their own.

- A rule matching exactly one unlinked item of the same type links it to the integration and replaces it.
- A rule matching several items, or an item already linked to another integration, is refused (409) for a person to
  sort out, rather than guessed. [Source precedence](#source-precedence) lets integrations share an item instead.
- Nothing matching creates a new item.

To detach an item from an integration that syncs it (for example one an identification rule claimed by mistake),
use **Unlink** next to that integration on the item.

### Source precedence

When several systems know the same devices, an order of precedence (**Configuration items → Source precedence**,
`cmdb.manage`) lets them share one item and decides whose values win. It belongs to a type, lists up to ten sources
with the highest first, and derived types inherit it until they have their own. A source is an integration, by client id,
or **People**. The page lists the types that have an order of their own.

- **Sharing:** an integration joins an item that others already sync only when an identification rule matches it and the
  order names that integration and all the others. Otherwise it's refused as before.
- **Values:** when two sources send the same field, the higher one wins. A lower source fills in fields the higher ones
  leave empty, and can clear only what it set itself. The item's page says who set each field when it isn't the same for all.
- **People:** their edits are replaced by the next sync unless **People** is in the order; then integrations below it
  leave those edits alone. To hand a field back to the integrations, clear it. A name or status can't be empty, so once a
  person has changed one, only moving or removing **People** hands it back.
- **Missing items:** an item counts as missing, and changes status, only once every integration that syncs it has reported it
  missing. It then gets the status the highest of them asked for. Until then the others may replace the values of the one that lost it.
- **Changing the order** rewrites nothing by itself. Values change as each integration next syncs, and the same goes for
  the values of an integration that was unlinked.
- **Without an order,** integrations that already share an item keep syncing it, the first linked first, but no more can join.
- **Duplicates from before** the order was declared aren't merged: retire the extra item by hand.

Name only integrations you trust with the type: even the lowest can fill empty fields, and keeps an item from
counting as missing.
