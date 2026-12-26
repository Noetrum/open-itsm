using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Metadata.Domain;
using Keys = Noetrum.Modules.Metadata.Contracts.CoreTypeFields.Lists;

namespace Noetrum.Modules.Metadata.Data;

/// <summary>
/// Starter values for the lists behind the built-in ITIL fields, and for reserved lists other modules use. They are ordinary value lists, so administrators
/// rename, add and deactivate values as they like; they can't be deleted while the built-in fields use them.
/// </summary>
internal static class ItilListSeed
{
    private sealed record SeedList(string Key, string Name, string Description, (string Key, string Label, string? Parent)[] Items);

    private static readonly SeedList[] Seeds =
    [
        new(Keys.IncidentCategory, "Incident categories", "Categories of incidents.",
        [
            ("hardware", "Hardware", null), ("software", "Software", null), ("network", "Network", null),
            ("access", "Access and accounts", null), ("email", "Email and collaboration", null), ("other", "Other", null),
        ]),
        new(Keys.IncidentSubcategory, "Incident subcategories", "Subcategories of incidents, each under a category.",
        [
            ("laptop", "Laptop", "hardware"), ("desktop", "Desktop", "hardware"), ("printer", "Printer", "hardware"), ("peripheral", "Peripheral", "hardware"),
            ("application_error", "Application error", "software"), ("installation", "Installation", "software"), ("performance", "Performance", "software"),
            ("connectivity", "Connectivity", "network"), ("vpn", "VPN", "network"), ("wifi", "Wi-Fi", "network"),
            ("password", "Password or sign-in", "access"), ("permissions", "Permissions", "access"), ("locked_account", "Locked account", "access"),
            ("mail_delivery", "Mail delivery", "email"), ("mailbox", "Mailbox", "email"), ("meetings", "Meetings and calls", "email"),
        ]),
        new(Keys.RequestCategory, "Request categories", "Categories of service requests.",
        [
            ("access", "Access", null), ("hardware", "Hardware", null), ("software", "Software", null),
            ("information", "Information", null), ("other", "Other", null),
        ]),
        new(Keys.RequestSubcategory, "Request subcategories", "Subcategories of service requests, each under a category.",
        [
            ("new_account", "New account", "access"), ("permission_change", "Permission change", "access"), ("remove_access", "Remove access", "access"),
            ("new_device", "New device", "hardware"), ("replacement", "Replacement", "hardware"), ("accessory", "Accessory", "hardware"),
            ("install_software", "Install software", "software"), ("license", "License", "software"),
            ("question", "Question", "information"), ("report", "Report", "information"),
        ]),
        new(Keys.Channel, "Channels", "How a work item was raised.",
        [
            ("phone", "Phone", null), ("email", "Email", null), ("portal", "Portal", null), ("chat", "Chat", null),
            ("walk_in", "Walk-in", null), ("monitoring", "Monitoring", null), ("api", "Integration", null),
        ]),
        new(Keys.IncidentResolution, "Incident resolution codes", "How an incident was resolved.",
        [
            ("solved_permanently", "Solved (permanent fix)", null), ("solved_workaround", "Solved (workaround)", null),
            ("not_reproducible", "Not reproducible", null), ("user_guidance", "User guidance", null),
            ("duplicate", "Duplicate", null), ("cancelled", "Cancelled", null),
        ]),
        new(Keys.RequestFulfilment, "Request fulfilment codes", "How a service request was completed.",
        [
            ("fulfilled", "Fulfilled", null), ("partially_fulfilled", "Partially fulfilled", null),
            ("rejected", "Rejected", null), ("duplicate", "Duplicate", null), ("cancelled", "Cancelled", null),
        ]),
        new(Keys.ProblemResolution, "Problem resolution codes", "How a problem was resolved.",
        [
            ("root_cause_fixed", "Root cause fixed", null), ("change_raised", "Fixed by a change", null),
            ("workaround_accepted", "Workaround accepted", null), ("not_reproducible", "Not reproducible", null),
            ("duplicate", "Duplicate", null), ("cancelled", "Cancelled", null),
        ]),
        new(Keys.ChangeCategory, "Change categories", "Categories of changes.",
        [
            ("application", "Application", null), ("infrastructure", "Infrastructure", null), ("network", "Network", null),
            ("security", "Security", null), ("end_user", "End-user devices", null), ("other", "Other", null),
        ]),
        new(Keys.ChangeType, "Change types", "Standard changes are pre-approved; normal changes are assessed; emergency changes are expedited.",
        [
            ("standard", "Standard", null), ("normal", "Normal", null), ("emergency", "Emergency", null),
        ]),
        new(ReservedLists.KnowledgeCategory, "Knowledge categories", "Topics knowledge articles are filed under.",
        [
            ("hardware", "Hardware", null), ("software", "Software", null), ("network", "Network", null),
            ("access", "Access and accounts", null), ("email", "Email and collaboration", null), ("how_to", "How-to guides", null),
            ("policies", "Policies", null), ("other", "Other", null),
        ]),
        new(Keys.ChangeClosure, "Change closure codes", "How a change ended.",
        [
            ("successful", "Successful", null), ("successful_with_issues", "Successful with issues", null),
            ("unsuccessful", "Unsuccessful", null), ("backed_out", "Backed out", null), ("cancelled", "Cancelled", null),
        ]),
    ];

    public static void Apply(ModelBuilder modelBuilder)
    {
        foreach (var list in Seeds)
        {
            var listId = SeedId($"list:{list.Key}");
            modelBuilder.Entity<ValueList>().HasData(new { Id = listId, list.Key, list.Name, Description = (string?)list.Description });
            modelBuilder.Entity<ValueListItem>().HasData(list.Items.Select((item, index) => new
            {
                Id = SeedId($"item:{list.Key}:{item.Key}"),
                ListId = listId,
                item.Key,
                item.Label,
                SortOrder = (index + 1) * 10,
                IsActive = true,
                ParentKey = item.Parent,
            }));
        }
    }

    // Stable ids so the migration's seed rows never change between builds.
    private static Guid SeedId(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"noetrum.metadata.seed:{name}")).AsSpan(0, 16));
}
