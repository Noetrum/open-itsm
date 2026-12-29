# Teams and Slack connector

The chat connector posts to Microsoft Teams and Slack channels when something happens to a ticket: a new incident for the
network team, a P1 for the on-call channel, a change that needs approval.

It's a separate program that reads Noetrum's [event feed](integrations.md#event-feed) and calls its public API. It only
makes outgoing connections, so nothing has to be opened to the internet, and it can't change anything in Noetrum.

## What it posts

Each message says what happened, the ticket's title, priority, status, group and assignee, and has a link to it:

> **INC000123 is now On hold**
> Printer on the second floor keeps jamming
> P2 · On hold · Network · Ann Agent

Descriptions, notes and custom fields are never sent. A message about a new note says there is one, not what it says.

**Everyone in the channel can read these messages**, whatever they may see in Noetrum. The connector reads every ticket, so
the channel's settings are what limits it: choose groups and types with that in mind, and set `ShowTitle` to `false`
where even titles are too much, for security incidents or HR requests for example.

## Set it up

1. **Create a webhook for each channel.**
   - *Teams*: in the channel, open **Workflows** and use the template that posts to a channel when a webhook request is
     received. Copy its URL. Give the workflow a second owner, or it stops when its owner leaves.
   - *Slack*: create a Slack app with **Incoming Webhooks** on, add a webhook for the channel and copy its URL.
2. **In Noetrum**, at **Integrations**, register a client (API key only), add the connector's address to its allowed
   networks, and create an API key. Grant it `events.read` and `workitems.read` and nothing else. Keys expire within a
   year; replace them before then.
3. **Build and run** the connector, with a volume for its state:

   ```bash
   docker build -f deploy/chat-connector.Dockerfile -t noetrum-chat-connector .
   docker run -d --restart unless-stopped --env-file chat-connector.env -v noetrum-chat:/state noetrum-chat-connector
   ```

A webhook's URL is a secret: anyone who has it can post to the channel. Keep the URLs and the API key in a secret store. The
connector never logs them.

An example `chat-connector.env`:

```bash
Noetrum__Url=https://itsm.example.com
Noetrum__ApiKey=nk_...

Chat__Channels__0__Name=Network team
Chat__Channels__0__Kind=Teams
Chat__Channels__0__WebhookUrl=https://...
Chat__Channels__0__Groups__0=network

Chat__Channels__1__Name=Major incidents
Chat__Channels__1__Kind=Slack
Chat__Channels__1__WebhookUrl=https://hooks.slack.com/services/...
Chat__Channels__1__Types__0=incident
Chat__Channels__1__Priority=1
Chat__Channels__1__Events__0=Created
Chat__Channels__1__Events__1=StatusChanged
```

## Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `Noetrum__Url` | (required) | The Noetrum server, such as `https://itsm.example.com` |
| `Noetrum__ApiKey` | (required) | The integration client's API key |
| `Noetrum__AllowInsecureHttp` | `false` | Allow an `http` address. It sends the key unencrypted, so only on a private container network |
| `Chat__WebUrl` | `Noetrum__Url` | The address people open Noetrum at, for the links |
| `Chat__PollInterval` | `00:00:15` | How often to look for news (5 seconds to 10 minutes) |
| `Chat__MaxAge` | `01:00:00` | News older than this is left out, so an outage isn't followed by a flood (1 minute to 7 days) |
| `Chat__StatePath` | `/state/channels.json` in the container | Where it keeps how far each channel has got |

For each channel, under `Chat__Channels__0__`, `Chat__Channels__1__` and so on:

| Setting | Default | Purpose |
| --- | --- | --- |
| `Name` | (required) | For the logs, and to remember how far the channel has got. A renamed channel counts as new |
| `Kind` | (required) | `Teams` or `Slack` |
| `WebhookUrl` | (required) | The channel's webhook |
| `Events__0`, … | `Created`, `Assigned`, `StatusChanged` | Any of `Created`, `Assigned` (routed to another group), `StatusChanged`, `NoteAdded`, `ApprovalRequested`, `ApprovalCompleted` |
| `Groups__0`, … | all | Keys of assignment groups. Tickets without a group are left out |
| `Types__0`, … | all | Type keys. A built-in type includes the types derived from it |
| `Priority` | all | The least urgent priority to include: `2` means P1 and P2 |
| `ShowTitle` | `true` | Show ticket titles |

A message describes the ticket as it is when the message is sent, and the filters look at that too. A ticket routed
away from a group within seconds may not be mentioned in that group's channel.

## When something goes wrong

- A new channel starts with what happens next, not with history.
- If Teams or Slack is down or slow, the connector waits and tries again, for up to `Chat__MaxAge`. Other channels carry on.
- If a webhook was removed, the log says which channel and that the webhook answered 404 or similar. Put in the new URL and
  restart.
- A message is posted once. Only if the connector is stopped in the moment between posting and saving can one appear twice.
- Run one copy. Two would post everything twice.
- If you restore Noetrum's database from a backup, delete the state file: the feed may have gone back to an earlier
  position, and the connector would wait for it to catch up.
