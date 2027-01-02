# Email and alerts

## Outgoing email

Notifications always appear in the app (the bell). To also send them by email, configure an SMTP relay:

```bash
Notifications__Email__Enabled=true
Notifications__Email__AppBaseUrl=https://itsm.example.com
Notifications__Email__From="Noetrum <itsm@example.com>"
Notifications__Email__Smtp__Host=smtp.example.com
Notifications__Email__Smtp__Port=587
Notifications__Email__Smtp__Username=itsm@example.com
Notifications__Email__Smtp__Password=<secret>
```

Emails are queued and retried (`Notifications__Email__MaxAttempts`, default 6). People choose which notifications
they get by email in their notification preferences. Sent and failed emails are deleted after
`Notifications__Email__Retention` (default 14 days), since they hold addresses.

People also hear about tickets they **watch**. They choose that on the ticket's page, where staff who may
(`workitems.manage_watchers`) can add others. Watching never gives access: people who can't open a ticket can't be added, and those who
lose access stop hearing about it. If someone who gets their role from a sign-in group can't be added after an upgrade, they need to
sign in once first.

To let staff add people who **can't open** a ticket, such as a requester's colleague, turn on **Watchers who can't open the ticket**
under **Admin → Settings**. It's off by default, because it sends the ticket's title, status changes and public notes to people
without access to it. They never get internal notes and still can't open the ticket; its link lets them stop watching.
People who chose to watch a ticket themselves still stop hearing about it when they lose access. Turning the setting off stops
these messages at once.

## Service announcements

Announce outages, planned maintenance and other news under **Admin → Announcements**. They appear at the top of every page, outages
first, for everyone or only for staff (people whose role reaches tickets beyond their own). No email is sent.

Choose from when and until when to show each one. Without an end it stays until you choose **End now**. People can hide an
announcement in their browser; it comes back if you change it. Writing them needs `announcements.manage`, which Service Desk
Managers have. The audit log has every change, as `notifications.announcement`.

## Satisfaction ratings

When an incident or request is resolved, its requester can rate how it was handled, from 1 to 5, and add a comment. The message
that it was resolved asks them to, so no extra email is sent. They rate it on the ticket's page, and can change their answer for 14
days. Change that under **Admin → Settings**, **Days to rate a resolved ticket**; 0 turns ratings off.

The staff who can read the ticket's internal notes see the rating and comment on its page. The **Dashboard** shows the average,
how many there were of each score, and the latest comments, over the tickets each person can report on. The comments can be narrowed to low ratings (1 and 2).

## Email intake

Email intake turns mail sent to a service desk mailbox into tickets, and replies into notes on them. It reads unread
messages in Microsoft 365 mailboxes through Microsoft Graph, or in other mailboxes over IMAP, marks them read once processed, and is off
by default.

### How a message is handled

In order: loop guard (the notification sender and the mailboxes themselves are ignored), **sender verification**,
then the sender must be exactly one active person with that address (a *verified* address, see below). A message
whose subject names one of the sender's open items becomes a public note on it (quoted text below the reply is
dropped); anything else raises a new item of the mailbox's default type, within the per-sender hourly limit
(`EmailIntake__MaxMessagesPerSenderPerHour`, default 20). Senders are never told why mail was refused, so intake
can't be used to bounce mail at third parties or to probe which addresses are known.

Files sent along are kept with the ticket, where the requester sees them too, within the
[limits on attachments](installation.md#settings-changed-in-the-app). The **Email intake log** names files that were left
out, such as programs or ones that are too large. Small pictures in the text (up to 16 KB, mostly logos in
signatures) are skipped. **Files aren't scanned for malware**, so keep that protection on in your mail system.

### Sender verification

A From address is easy to forge, so a message only counts as coming from its sender when your receiving mail system
vouches for it. With none of these on, nothing is processed:

| Setting | When to use |
| --- | --- |
| `SenderVerification__AuthServId` | Your mail server writes `Authentication-Results` with this authserv-id; DMARC must pass |
| `SenderVerification__UseTopmostHeader` | Exchange Online (it always adds its own header on top) |
| `SenderVerification__AcceptCompositeAuthPass` | Also accept Microsoft 365 composite authentication (`compauth=pass`) |
| `SenderVerification__TrustExchangeInternal` | Accept mail Exchange marks as sent inside your organisation |
| `SenderVerification__AllowUnverifiedSenders` | Development only: anyone could raise items as anyone |

Also list the domains whose people may raise items by email in `EmailIntake__AllowedSenderDomains` (exact match;
list subdomains too), only domains for which your identity provider is the authority. Addresses the identity
provider didn't mark verified are ignored unless `People__TrustUnverifiedEmail=true`.

### Mailboxes

```bash
EmailIntake__Enabled=true
EmailIntake__AllowedSenderDomains__0=example.com
EmailIntake__SenderVerification__UseTopmostHeader=true
EmailIntake__Mailboxes__0__Key=servicedesk
EmailIntake__Mailboxes__0__Address=servicedesk@example.com
EmailIntake__Mailboxes__0__DefaultTypeKey=incident
EmailIntake__Mailboxes__0__Graph__TenantId=<tenant id>
EmailIntake__Mailboxes__0__Graph__ClientId=<app registration id>
EmailIntake__Mailboxes__0__Graph__ClientSecret=<secret>
```

The app registration needs the Graph application permission `Mail.ReadWrite`, which you should restrict to the
service desk mailboxes with an Exchange application access policy.

For a mailbox on another mail server, use IMAP instead of `Graph`:

```bash
EmailIntake__Mailboxes__1__Key=plant
EmailIntake__Mailboxes__1__Address=plant@example.com
EmailIntake__Mailboxes__1__Imap__Host=imap.example.com
EmailIntake__Mailboxes__1__Imap__Username=plant@example.com
EmailIntake__Mailboxes__1__Imap__Password=<secret>
EmailIntake__Mailboxes__1__SenderVerification__AuthServId=mx.example.com
```

- The connection is always encrypted: TLS on port 993, or `Imap__Security=StartTls` with `Imap__Port=143`. The server's
  certificate must be trusted by the machine Noetrum runs on. If your private certificate authority publishes no
  revocation list, set `Imap__CheckCertificateRevocation=false`.
- An IMAP mailbox needs its own `SenderVerification` section, with the settings from the table above. It replaces the
  general one for that mailbox. Don't use `UseTopmostHeader` or `TrustExchangeInternal` unless your mail server always
  adds or removes those headers itself: otherwise anyone could raise items as someone else.
- Only the inbox is read, unless you name another folder in `Imap__Folder`. The account must be able to mark mail read.
- Sign-in is by user name and password; OAuth isn't supported. For Exchange Online, use Graph.

### Intake log

**Email intake log** (Security Admin, `audit.read`) shows each processed message, what it became (created, replied,
ignored, rejected, failed) and why. It holds senders and subjects, so it is deleted after `EmailIntake__Retention`
(default 30 days). Narrow it by outcome or by mailbox key.

## Monitoring alerts

Monitoring tools open incidents by posting alerts to `POST /api/v1/alerts/{format}`, as an
[integration](integrations.md) holding `workitems.create`. Supported formats: `generic`, `alertmanager` (Prometheus
Alertmanager), `azure-monitor` (common alert schema) and `datadog`.

- A firing alert opens an incident; repeats of the same firing episode change nothing.
- When the alert resolves, its incident is resolved (with `resolutionCode` from the request, default
  `alert_cleared`) unless it is already resolved or closed.
- If an alert fires again after resolving, a new incident opens.
- **Flapping**: one alert may open at most 3 incidents per hour ([a setting](installation.md#settings-changed-in-the-app)). Past that,
  new episodes add a note to its latest incident instead.
- Query parameter `type` picks the incident type (default `incident`), for example a derived `monitoring_incident`
  type with its own SLA policy and routing rule.

All alert text is treated as untrusted plain text and trimmed to field limits.
