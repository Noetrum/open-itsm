using System.Text.RegularExpressions;
using Noetrum.Modules.Notifications.Application;
using Noetrum.Modules.Notifications.Application.Words;
using Noetrum.Modules.Notifications.Domain;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.SharedKernel.Domain;
using static Noetrum.Modules.Cmdb.Contracts.CmdbReminderEvents;

namespace Noetrum.Modules.Notifications.Tests;

public sealed class NotificationWordsTests
{
    private static readonly ItemFacts Item = new(Guid.NewGuid(), "INC000042", "x", Guid.NewGuid(), null, null);

    public static TheoryData<string> Translations => new(NotificationWords.Languages.Where(l => l != "en"));

    [Fact]
    public void Notifications_come_in_the_languages_administrators_can_translate_into() =>
        Assert.Equal(AppLanguages.All.Order(StringComparer.Ordinal), NotificationWords.Languages.Order(StringComparer.Ordinal));

    [Theory]
    [InlineData(null)]
    [InlineData("nl")]
    public void Unknown_languages_are_english(string? language) => Assert.Same(NotificationWords.English, NotificationWords.For(language));

    [Theory]
    [MemberData(nameof(Translations))]
    public void Every_kind_names_the_item_and_differs_from_english(string language)
    {
        var words = NotificationWords.For(language);
        foreach (var kind in Enum.GetValues<NotificationKind>().Except([NotificationKind.ItemsExpiring, NotificationKind.Automation]))
        {
            var text = NotificationText.Summary(words, kind, Item, "Nina", "Network", publicNote: true);
            Assert.Contains("INC000042", text, StringComparison.Ordinal);
            Assert.NotEqual(NotificationText.Summary(NotificationWords.English, kind, Item, "Nina", "Network", publicNote: true), text);
        }
    }

    [Theory]
    [InlineData("es", "Nuevo estado de INC000042: En curso")]
    [InlineData("de", "Neuer Status von INC000042: In Bearbeitung")]
    [InlineData("fr", "Nouveau statut du ticket INC000042 : En cours")]
    public void Shipped_statuses_are_translated(string language, string expected) =>
        Assert.Equal(expected, NewStatus(language, "In progress"));

    [Fact]
    public void Statuses_an_administrator_named_are_left_alone() =>
        Assert.Equal("Neuer Status von INC000042: With the vendor", NewStatus("de", "With the vendor"));

    [Fact]
    public void Long_names_still_fit() =>
        Assert.Equal(Notification.SummaryMaxLength, NotificationText.Summary(NotificationWords.For("fr"), NotificationKind.AssignedToGroup, Item, "Nina", new string('n', 400), publicNote: true).Length);

    [Theory]
    [InlineData("es", ExpiryKind.Item, false, "www caduca el 1 de marzo de 2027")]
    [InlineData("es", ExpiryKind.Warranty, true, "www – la garantía terminó el 1 de marzo de 2027")]
    [InlineData("de", ExpiryKind.Item, false, "www läuft am 1. März 2027 ab")]
    [InlineData("fr", ExpiryKind.Support, false, "www – le support prend fin le 1er mars 2027")]
    public void Dates_are_written_as_in_the_language(string language, ExpiryKind what, bool passed, string expected) =>
        Assert.Equal(expected, ExpiryText.Summary(NotificationWords.For(language), new ItemsExpiringPayload(Guid.NewGuid(), null, 1, [new ExpiringDate(Guid.NewGuid(), "www", what, new DateOnly(2027, 3, 1), passed)])));

    [Theory]
    [MemberData(nameof(Translations))]
    public void Statuses_read_the_same_as_in_the_web_app(string language)
    {
        var web = File.ReadAllText(Path.Combine(RepositoryRoot(), "web", "src", "i18n", $"{language}.ts"));
        var shipped = web[web.IndexOf("shipped: {", StringComparison.Ordinal)..];
        var words = NotificationWords.For(language);
        Assert.NotEmpty(words.ShippedStatuses);
        foreach (var (english, translated) in words.ShippedStatuses)
        {
            Assert.Matches($"(?m)^\\s*\"?{Regex.Escape(english)}\"?: \"{Regex.Escape(translated)}\",", shipped);
        }
    }

    private static string NewStatus(string language, string label) =>
        NotificationText.Summary(NotificationWords.For(language), NotificationKind.Watching, Item, "Nina", null, publicNote: false, watched: new WatchedChange(WorkItemEvents.StateChanged, label));

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Noetrum.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("Noetrum.slnx isn't above the tests.");
    }
}
