using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Knowledge.Domain;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Knowledge.Data;

/// <summary>Sample articles, self-service and internal, in every status; some linked to the sample tickets they helped with.</summary>
internal sealed class KnowledgeSampleData(KnowledgeDbContext db, TimeProvider timeProvider) : ISampleDataLoader
{
    internal sealed record SampleArticle(string Title, string Summary, string Body, ArticleAudience Audience, string Category, string[] LinkedWorkItems, ArticleStatus Status = ArticleStatus.Published);

    internal static readonly SampleArticle[] Articles =
    [
        new("Connect to the VPN from home", "Install the client, sign in, and what to do when it drops.",
            """
            ## Before you start

            You need a company laptop and your normal sign-in.

            ## Connect

            1. Open **Remote Access** from the Start menu (or Applications on a Mac).
            2. Choose **Noetrum VPN** and select **Connect**.
            3. Approve the sign-in prompt on your phone.

            ## If the connection drops

            Select **Connect** again. If it keeps dropping, raise an incident and mention the time it dropped.
            """,
            ArticleAudience.Public, "network", ["vpn-disconnects"]),
        new("Reset your password or unlock your account", "Self-service reset, and what to check on your phone afterwards.",
            """
            1. Go to the sign-in page and select **Forgot password**.
            2. Follow the steps to verify it's you.
            3. Choose a new password.

            After a reset, update the password saved on your phone (mail and Wi-Fi), or your account may lock again.
            """,
            ArticleAudience.Public, "access", ["password-locked"]),
        new("Request a new laptop", "How to ask for a laptop for yourself or a new starter.",
            """
            Request **New laptop** from the service catalog in the portal.

            - For a new starter, use **New starter** instead: it covers the account and applications too.
            - Say why you need it. Your manager approves it.
            - Allow ten working days. You can follow each step on the request's page.
            """,
            ArticleAudience.Public, "hardware", ["new-laptop"]),
        new("Payroll is slow: first checks", "Internal runbook for slow payroll screens.",
            """
            1. Check `payroll-db` for long-running queries.
            2. Check CPU and memory on `srv-app-01` and `srv-db-01`.
            3. If the database is busy, ask the requester which screens are slow before restarting anything.

            Escalate to the Server Team if the database is the bottleneck.
            """,
            ArticleAudience.Internal, "software", ["payroll-slow"]),
        new("Set up your phone for work", "Mail, calendar and sign-in approvals on a new phone.",
            """
            ## Before you start

            Keep your old phone until the new one works.

            1. Install the **Authenticator** app and sign in with your work account.
            2. Approve the test sign-in it sends you.
            3. Add your work account to the mail app.

            If you no longer have the old phone, call the Service Desk: they check who you are and reset your sign-in method.
            """,
            ArticleAudience.Public, "how_to", ["vpn-new-phone"]),
        new("Connect to the office Wi-Fi", "Staff and guest networks, and what to try when it drops.",
            """
            | Network | For | How to sign in |
            | --- | --- | --- |
            | `Noetrum` | Company laptops and phones | Automatic |
            | `Noetrum-Guest` | Visitors | A code from reception |

            ## When it drops

            1. Turn Wi-Fi off and on again.
            2. Move away from the kitchen: microwaves interfere.
            3. Still dropping? Report it with the **room** and the **time**.
            """,
            ArticleAudience.Public, "network", ["wifi-floor-2", "wifi-guests"]),
        new("Free up space in your mailbox", "What to do when you can no longer send mail.",
            """
            1. Empty **Deleted items**.
            2. Sort by size and remove large attachments you've saved elsewhere.
            3. Turn on the **online archive**: mail older than two years moves there and stays searchable.
            """,
            ArticleAudience.Public, "email", ["mailbox-full"]),
        new("Get a deleted file back", "Restore it yourself, or ask us to.",
            """
            Right-click the folder it was in and choose **Previous versions**. Pick a date and drag the file out.

            Nothing there? Request a restore and tell us the folder, the file name and roughly when you last saw it. We keep backups for **90 days**.
            """,
            ArticleAudience.Public, "how_to", ["files-restore"]),
        new("Book and use the meeting rooms", "Booking, screens and calls with people outside the office.",
            """
            - Book the room as a **location** in the invitation.
            - Connect your laptop with the cable on the table; the screen turns on by itself.
            - For calls, choose the **room microphone** and speaker, not your laptop's.

            No sound? Check that the microphone's cable is plugged in at the wall.
            """,
            ArticleAudience.Public, "how_to", ["meeting-audio"]),
        new("What to do about a suspicious email", "Don't click, report it, and what happens next.",
            """
            1. Don't open links or attachments, and don't reply.
            2. Select **Report phishing** in the mail app.
            3. Clicked already, or typed your password? Change your password and call the Service Desk **straight away**. Nobody will be cross.
            """,
            ArticleAudience.Public, "policies", []),
        new("What happens when someone joins or leaves", "Which request to use, and how early.",
            """
            | When | Request | How early |
            | --- | --- | --- |
            | Someone joins | **New starter** | Ten working days |
            | Someone leaves | **Someone is leaving** | As soon as you know |

            One request covers accounts, equipment and applications. You can follow each step on the request's page.
            """,
            ArticleAudience.Public, "policies", ["leaver-access", "new-starter-finance"]),
        new("Major incident checklist", "Who does what in the first hour.",
            """
            1. **Declare it**: use the *Declare a major incident* command on the ticket.
            2. **Name a lead**. They coordinate and don't fix.
            3. **Tell people**: a public note every 30 minutes, even when nothing changed.
            4. **Link** duplicates and the affected service.
            5. **Afterwards**: complete the review task that opens when it's resolved.
            """,
            ArticleAudience.Internal, "policies", ["vpn-outage", "website-cert"]),
        new("Website: put a server back in the load balancer", "Runbook for lb-web-01.",
            """
            1. Open the pool `www` on `lb-web-01`.
            2. A server marked *down*: check `https://srv-web-0x/health` from the management network.
            3. Healthy? Set it to *enabled*, and watch the response time for ten minutes.

            Never disable both servers: the site goes down.
            """,
            ArticleAudience.Internal, "network", ["website-slow"]),
        new("Restart the nightly backup", "Runbook for failed jobs on srv-backup-01.",
            """
            1. Check free space: `df -h /backup`. Below 10%? Remove expired sets first.
            2. Start the job again: `backupctl run files-nightly`.
            3. Check the log, and add the result to the ticket.
            """,
            ArticleAudience.Internal, "software", ["backup-failed"]),
        new("Choosing between payroll releases", "Draft: how we test a payroll release before installing it.",
            """
            To be completed after the upgrade to 12.5.

            - Which reports do we compare?
            - Who signs off?
            """,
            ArticleAudience.Internal, "software", ["payroll-upgrade"], ArticleStatus.Draft),
        new("Use the CRM on your phone", "Install the app and work offline.",
            """
            1. Install **Northwind CRM** from your phone's app store.
            2. Sign in with your work account.
            3. Turn on **Offline customers** to see your own customers without a connection.
            """,
            ArticleAudience.Public, "software", [], ArticleStatus.InReview),
        new("Connect with the old VPN client", "For laptops from before 2024. Replaced by the new client.",
            """
            Open **Legacy VPN** and sign in with your token.
            """,
            ArticleAudience.Public, "network", [], ArticleStatus.Retired),
    ];

    public int Order => 50;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.Articles.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        var now = timeProvider.GetUtcNow();
        var author = data.Get(SampleDataSet.Kinds.Person, "knowledge");

        foreach (var sample in Articles)
        {
            var article = new Article(OrderedIds.Next(now), sample.Title, sample.Summary, sample.Body, sample.Audience, author, now, sample.Category);
            db.Articles.Add(article);
            if (sample.Status is ArticleStatus.Published or ArticleStatus.Retired)
            {
                article.Publish(author, now);
                var revision = new ArticleRevision(OrderedIds.Next(now), article.Id, 1, sample.Title, sample.Summary, sample.Body, sample.Audience, author, now, sample.Category);
                revision.MarkPublished(author, now);
                db.Revisions.Add(revision);
            }

            if (sample.Status == ArticleStatus.Retired)
            {
                article.Retire(author, now);
            }
            else if (sample.Status == ArticleStatus.InReview)
            {
                article.SetReview(inReview: true, author, now);
            }

            foreach (var workItem in sample.LinkedWorkItems)
            {
                db.WorkItemLinks.Add(new ArticleWorkItemLink(OrderedIds.Next(now), article.Id, data.Get(SampleDataSet.Kinds.WorkItem, workItem), data.Get(SampleDataSet.Kinds.Person, "agent"), now));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
