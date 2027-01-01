# Reports in Excel and Power BI

Noetrum has a read-only [OData](https://www.odata.org/) feed of work items, for your own reports in Excel, Power BI and other tools that
read OData v4. The **Dashboard** in the web app needs none of this.

The feed's address is `https://<your Noetrum>/api/v1/odata`. It has one table, **WorkItems**, with a row for each ticket:
number, title, type, status, state, priority, group, assignee, requester, the dates, and the built-in fields such as
category, impact and resolution code.

Descriptions, notes, plans and custom fields aren't in it, because reports are often shared more widely than the tickets
behind them. **It does have titles and people's names**: remove those columns from a report that doesn't need them.

## Set it up

1. At **Integrations**, register a client for reporting (API key only) and grant it `workitems.read` and nothing else. **It reads
   every ticket**, so give the key only to people who may see them all.
2. Add the addresses reports are refreshed from to its allowed networks: your office or VPN, or the Power BI gateway.
3. Create an API key. Keys expire within a year; replace them before then.

**In Excel**: **Data** > **Get Data** > **From Other Sources** > **From OData Feed**. **In Power BI Desktop**: **Get data** > **OData
feed**. Enter the feed's address, choose **Basic**, type any user name and use the API key as the password. The first time it may
ask which address the password is for: choose the feed's.

The password only works at the feed's address. Everywhere else a key is sent as `Authorization: Bearer nk_...`, which
the feed takes as well. A report published to the Power BI service needs an on-premises data gateway for Basic sign-in.

## Large reports

Filter early, in the query editor, so Noetrum only sends what the report needs. It handles:

- filters on most columns: equals, before and after, one of a list, contains (matching case), combined with and, or and not
- sorting by `Priority`, `Title`, `TypeKey`, `CreatedAt` or `UpdatedAt`, one at a time
- choosing columns, and the first rows

Filtering on a name (`GroupName`, `AssigneeName`, `RequesterName`), on `Number` or on `StatusLabel`, or on how a text begins, isn't handled. The
feed's description says which columns these are. If a query fails because of one, filter on `GroupId`, `AssigneeId` or `Status`
instead, or put the filter after a step that Power Query does itself, such as `Table.Buffer`.

For a big history, use *incremental refresh* in Power BI on `CreatedAt` or `UpdatedAt`.

Rows arrive 500 at a time, and each page counts towards the client's [rate limit](integrations.md#integration-clients).

## Time spent on tickets

Agents log the time they spend on a ticket in its **Time** card (`workitems.log_time`). Everyone who can read a ticket's internal notes sees
the entries and the total; requesters don't. People can remove their own entries to correct a mistake.

The dashboard totals the time of the chosen period by team and by type of ticket. It never totals it by person. The time isn't in the OData
feed.
