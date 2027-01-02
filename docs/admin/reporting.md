# Reports

The **Dashboard** shows fixed figures. People with `reports.read` can also [put their own together](#reports-and-dashboards-you-put-together)
in the web app, or [use Excel and Power BI](#reports-in-excel-and-power-bi).

## Reports and dashboards you put together

At **Reports**, choose **New report**, then:

- **Show**: the number of tickets, the mean time to resolve, the time spent or the mean rating.
- **By**: a field such as team or type, or days, weeks or months. Counts can be split by a second field.
- **Period**: how far back to look, and for counts whether tickets were created or resolved in it.
- **As**: horizontal or vertical bars, a pie or a table; over time, bars, lines or a table. A pie needs parts that add up, so it's
  offered for the number of tickets and the time spent, without a split.
- **Which tickets**: the same conditions as in the ticket list.

The preview follows each change. A saved report always shows current figures. **New dashboard** puts up to 12 saved reports on one page.

Only counts can be by assignee. Time to resolve, time spent and ratings never are, so they can't be used to compare people.

A chart shows the 20 largest values of a field and the 5 largest of a split; the rest of a split is added up as **Other**.

In charts by a field, the 8 largest values each have a color and smaller ones are gray; a pie adds those up as **Other**. Priorities and states
always have the same color. A team or type can get another one when the figures change, so go by its name.

### Your home page

**Use as home page**, on the **Dashboard** and on every saved one, opens Noetrum with that dashboard. The Noetrum name and icon at the top lead to it too.
Everyone who can see reports chooses for themselves, and **Stop using as home page** brings back the usual start page. That also shows
when the chosen dashboard is deleted or no longer shared with them.

### Sharing

Reports and dashboards are private at first. Service Desk Managers and System Administrators (`reports.share`) can share
theirs with everyone who can see reports, or with some roles.

- Sharing doesn't give access to tickets. Everyone sees figures over only the tickets they can both report on and read, so two
  people can see different numbers in the same report.
- **The name, description and conditions are shared as they are.** Keep confidential details out of them.
- Sharing a dashboard doesn't share the reports on it. People see only those that are shared with them too.
- Private ones can be changed and deleted only by their owner; shared ones by anyone with `reports.share`. Everyone who sees a report can
  make a copy of it.

### Moving reports between environments

**Reports → Export and import** copies reports and dashboards, for example from a test environment to production, as a JSON file.

**Export** asks how widely something has to be shared to be included: with everyone who can see reports, also with some roles, or everything you
can see, with your own private ones. Other people's private ones are never included. A dashboard leaves out the reports that don't qualify, and
the page says how many.

The file has no figures, but **names, descriptions and conditions are in it as they are**. Conditions name teams by key. They name people by email address when
you have `people.manage`, and otherwise by an id that means nothing in another environment.

**Import** checks the file first and shows what would happen to each item. Untick what you don't want.

- What you import is yours and private. With `reports.share` you can also choose **As in the file**. Roles that don't exist here are then left out, and
  an item with none left becomes private.
- Nothing that exists is changed. What you already have just the same is skipped, so importing a file twice is harmless. A changed report is
  added next to the older one.
- If anything you selected can't be added, such as a report about a team that doesn't exist here, nothing is imported.
- Conditions that name people by email address can only be imported with `people.manage`.

## Reports in Excel and Power BI

Noetrum has a read-only [OData](https://www.odata.org/) feed of work items, for your own reports in Excel, Power BI and other tools that
read OData v4. Reports in the web app need none of this.

The feed's address is `https://<your Noetrum>/api/v1/odata`. It has one table, **WorkItems**, with a row for each ticket:
number, title, type, status, state, priority, group, assignee, requester, the dates, and the built-in fields such as
category, impact and resolution code.

Descriptions, notes, plans and custom fields aren't in it, because reports are often shared more widely than the tickets
behind them. **It does have titles and people's names**: remove those columns from a report that doesn't need them.

### Set it up

1. At **Integrations**, register a client for reporting (API key only) and grant it `workitems.read` and nothing else. **It reads
   every ticket**, so give the key only to people who may see them all.
2. Add the addresses reports are refreshed from to its allowed networks: your office or VPN, or the Power BI gateway.
3. Create an API key. Keys expire within a year; replace them before then.

**In Excel**: **Data** > **Get Data** > **From Other Sources** > **From OData Feed**. **In Power BI Desktop**: **Get data** > **OData
feed**. Enter the feed's address, choose **Basic**, type any user name and use the API key as the password. The first time it may
ask which address the password is for: choose the feed's.

The password only works at the feed's address. Everywhere else a key is sent as `Authorization: Bearer nk_...`, which
the feed takes as well. A report published to the Power BI service needs an on-premises data gateway for Basic sign-in.

### Large reports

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
