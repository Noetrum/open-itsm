# Jira connector

The Jira connector lets agents send a ticket to another team's Jira project, and shows the Jira issue's status on the
ticket. It works with Jira Cloud.

It's a separate program that calls Noetrum's public API and Jira's. It only makes outgoing connections, so nothing has to
be opened to the internet. It doesn't import issues from Jira, and it doesn't change an issue after making it.

## How it works

1. On a ticket's page, an agent chooses **Escalate**, picks a destination such as "Network team (Jira)", and edits the title
   and description that will be sent.
2. Within half a minute the connector makes the Jira issue. The ticket shows its key, a link and its status.
3. The connector checks the issue's status every five minutes. When the issue is finished, the ticket gets an internal
   note, which notifies the people working on it. The ticket's own status doesn't change: whether the problem is solved is
   for them to say.

If Jira doesn't accept the issue, the ticket shows Jira's reason and gets an internal note with it. The agent can then
send it again. An escalation that's still waiting can be withdrawn.

**Everyone who can see the Jira project can read what is sent**: the title and description as the agent left them, the
ticket's number and a link to it. Notes, custom fields and people's names are never added. The link opens the ticket only
for people who may see it in Noetrum.

## Who can escalate

`workitems.escalate` on a ticket allows sending it. The Agent role has it for tickets assigned to them or their groups,
and Service Desk Manager for all tickets. Seeing a ticket's escalations takes `workitems.read_internal` on it, so
requesters don't see them. A custom role for escalating needs both.

## Set it up

1. **In Jira**, use an account made for this, such as a service account, with access to only the projects tickets go to. It
   needs the *Browse projects* and *Create issues* permissions there.
   - Create an API token for it. A token with scopes needs `read:jira-work`, `write:jira-work` and `read:jira-user`.
   - Tokens with scopes, and all tokens of service accounts, only work at Atlassian's API address. Set `Jira__ApiUrl` to
     `https://api.atlassian.com/ex/jira/<cloud id>`. Your cloud id is at `https://<your site>.atlassian.net/_edge/tenant_info`.
   - Tokens expire within a year. Replace the token before then.
   - The issue type's create screen must have the **Labels** field. The connector labels each issue `noetrum-<id>`, to find
     it again and not make a second one.
2. **In Noetrum**, at **Integrations**, register a client (API key only), add the connector's address to its allowed
   networks, and create an API key. Grant it `escalations.deliver` and nothing else. It gives no access to tickets: the
   connector gets only the text agents send. Keys expire within a year too.
3. **Build and run** the connector:

   ```bash
   docker build -f deploy/jira-connector.Dockerfile -t noetrum-jira-connector .
   docker run -d --restart unless-stopped --env-file jira-connector.env noetrum-jira-connector
   ```

Keep the token and the API key in a secret store. The connector never logs them.

An example `jira-connector.env`:

```bash
Noetrum__Url=https://itsm.example.com
Noetrum__ApiKey=nk_...

Jira__Url=https://example.atlassian.net
Jira__Email=noetrum@example.com
Jira__ApiToken=...

Jira__Destinations__0__Key=network
Jira__Destinations__0__Name=Network team (Jira)
Jira__Destinations__0__Project=NET

Jira__Destinations__1__Key=apps
Jira__Destinations__1__Name=Applications (Jira)
Jira__Destinations__1__Project=APP
Jira__Destinations__1__IssueType=Bug
Jira__Destinations__1__Labels__0=servicedesk
```

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `Jira__Url` | (required) | The address people open Jira at, for the links |
| `Jira__ApiUrl` | `Jira__Url` | Where the API is, for tokens with scopes and service accounts |
| `Jira__Email` | (required) | The account's email address |
| `Jira__ApiToken` | (required) | The account's API token |
| `Jira__WebUrl` | `Noetrum__Url` | The address people open Noetrum at, for the links in Jira |
| `Jira__PollInterval` | `00:00:30` | How often to look for tickets to send (10 seconds to 10 minutes) |
| `Jira__StatusInterval` | `00:05:00` | How often to check the issues (1 minute to 1 day) |

For each destination (at most 50), under `Jira__Destinations__0__`, `Jira__Destinations__1__` and so on:

| Setting | Default | Purpose |
| --- | --- | --- |
| `Key` | (required) | Identifies the destination. Letters, digits, `.`, `_` and `-`. Keep it when you change the name |
| `Name` | (required) | What agents choose from |
| `Project` | (required) | The Jira project's key |
| `IssueType` | `Task` | The issue type's name in that project |
| `Labels__0`, … | none | Labels for every issue. No spaces |

A destination you remove from the settings is no longer offered after a restart. Tickets still waiting for it stay
waiting until they're withdrawn or it's back.

## When something goes wrong

- **Nobody sees Escalate**: the connector hasn't offered its destinations. Its log says why, usually the API key or the
  allowed networks.
- **"… is required"**: the project has a mandatory field the connector doesn't fill in. Use an issue type without it, or
  give the field a default in Jira.
- **"Field 'labels' cannot be set"**: add the Labels field to the issue type's create screen.
- **Jira is down, or the token expired**: tickets wait, and the connector keeps trying, up to 15 minutes apart. The log says what
  Jira answered.
- **"No longer found"** on a ticket: the issue was deleted, or moved to a project the account can't see.
- A finished or missing issue is still checked for 30 days, in case it's reopened.
- Run one copy. Two could make an issue twice. That can also happen if the connector is killed in the seconds between
  making an issue and telling Noetrum.

## Other trackers

The API isn't specific to Jira. A program of your own can offer destinations and deliver to them with the operations
tagged **Escalations** in the [API description](../../api/openapi.v1.json). Each integration sees only what's sent to
its own destinations.
