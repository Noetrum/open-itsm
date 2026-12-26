using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Knowledge.Domain;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Knowledge.Data;

/// <summary>Published sample articles (self-service and internal), some linked to the sample tickets they helped with.</summary>
internal sealed class KnowledgeSampleData(KnowledgeDbContext db, TimeProvider timeProvider) : ISampleDataLoader
{
    internal sealed record SampleArticle(string Title, string Summary, string Body, ArticleAudience Audience, string Category, string[] LinkedWorkItems);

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
            Raise a **Service Request** in the portal, category **Hardware → New device**.

            - For a new starter, fill in **Requested for** with their name.
            - Say why it's needed in **Business justification**.
            - Allow five working days.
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
            article.Publish(author, now);
            db.Articles.Add(article);

            var revision = new ArticleRevision(OrderedIds.Next(now), article.Id, 1, sample.Title, sample.Summary, sample.Body, sample.Audience, author, now, sample.Category);
            revision.MarkPublished(author, now);
            db.Revisions.Add(revision);

            foreach (var workItem in sample.LinkedWorkItems)
            {
                if (data.TryGet(SampleDataSet.Kinds.WorkItem, workItem, out var workItemId))
                {
                    db.WorkItemLinks.Add(new ArticleWorkItemLink(OrderedIds.Next(now), article.Id, workItemId, data.Get(SampleDataSet.Kinds.Person, "agent"), now));
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
