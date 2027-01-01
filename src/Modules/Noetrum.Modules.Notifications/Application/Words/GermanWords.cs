using static Noetrum.Modules.Cmdb.Contracts.CmdbReminderEvents;

namespace Noetrum.Modules.Notifications.Application.Words;

/// <summary>German, with "Sie".</summary>
internal sealed class GermanWords : NotificationWords
{
    private static readonly string[] Months =
        ["Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];

    public override string Someone => "Jemand";

    public override string Automation => "Automatisierung";

    public override string UnnamedGroup => "Gruppe";

    public override string RatingRequest => "Wie waren wir? Auf der Seite des Tickets können Sie die Bearbeitung bewerten.";

    public override string OpenIt => "Öffnen:";

    public override string WhyWatching => "Sie erhalten diese Nachricht, weil Sie dieses Ticket beobachten. Auf seiner Seite können Sie das beenden.";

    public override string Footer => "Dies ist eine automatische Nachricht von Noetrum. Welche E-Mails Sie erhalten, legen Sie in Ihren Benachrichtigungseinstellungen fest.";

    protected internal override IReadOnlyDictionary<string, string> ShippedStatuses { get; } = new Dictionary<string, string>
    {
        ["New"] = "Neu",
        ["In progress"] = "In Bearbeitung",
        ["On hold"] = "Zurückgestellt",
        ["Resolved"] = "Gelöst",
        ["Closed"] = "Geschlossen",
    };

    public override string ApprovalRequested(string number) => $"{number} braucht Ihre Genehmigung";

    public override string ApprovalReminder(string number) => $"{number} wartet immer noch auf Ihre Genehmigung";

    public override string Approved(string number) => $"{number} wurde genehmigt";

    public override string Rejected(string number, string actor) => $"{actor} hat {number} abgelehnt";

    public override string ApprovalExpired(string number) => $"Die Genehmigung von {number} ist ohne Entscheidung abgelaufen; fordern Sie sie erneut an";

    public override string ApprovalSuperseded(string number) => $"Die Genehmigung von {number} ist durch eine Änderung überholt; fordern Sie sie erneut an";

    public override string RuleRan(string number, string rule) => $"{rule} bei {number}";

    public override string Received(string number) => $"Ihre Anfrage {number} ist eingegangen";

    public override string AssignedToYou(string number) => $"{number} wurde Ihnen zugewiesen";

    public override string AssignedToGroup(string number, string group) => $"{number} wartet in der Warteschlange von {group}";

    public override string Replied(string number, string actor) => $"{actor} hat bei {number} geantwortet";

    public override string NoteAdded(string number, string actor, bool isPublic) => isPublic ? $"{actor} hat {number} eine Notiz hinzugefügt" : $"{actor} hat {number} eine interne Notiz hinzugefügt";

    public override string FilesAdded(string number, string actor, bool isPublic) => isPublic ? $"{actor} hat {number} Dateien hinzugefügt" : $"{actor} hat {number} interne Dateien hinzugefügt";

    public override string MadeWatcher(string number, string actor) => $"{actor} lässt Sie {number} beobachten";

    public override string NewStatus(string number, string status) => $"Neuer Status von {number}: {status}";

    public override string StatusChanged(string number) => $"Der Status von {number} hat sich geändert";

    public override string Resolved(string number) => $"{number} wurde gelöst";

    public override string SlaWarning(string number, string? timer) => $"{number} nähert sich dem {Target(timer)}";

    public override string SlaBreached(string number, string? timer) => $"{number} hat das {Target(timer)} verfehlt";

    public override string Updated(string number) => $"{number} wurde aktualisiert";

    public override string NewChatMessages(string number) => $"Sie haben neue Chatnachrichten bei {number}";

    public override string ChatUnanswered(string number) => $"Niemand hat einen Chat bei {number} beantwortet";

    public override string ChatUnseen(string number) => $"{number} hat Chatnachrichten, die niemand gesehen hat";

    public override string ChatEnded(string number) => $"Ein Chat bei {number} wurde beendet";

    public override string Expiry(ExpiryKind what, bool hasPassed, DateOnly on)
    {
        var date = $"{on.Day}. {Months[on.Month - 1]} {on.Year}";
        return (what, hasPassed) switch
        {
            (ExpiryKind.Warranty, false) => $"– Garantie endet am {date}",
            (ExpiryKind.Warranty, true) => $"– Garantie endete am {date}",
            (ExpiryKind.Support, false) => $"– Support endet am {date}",
            (ExpiryKind.Support, true) => $"– Support endete am {date}",
            (_, false) => $"läuft am {date} ab",
            (_, true) => $"ist am {date} abgelaufen",
        };
    }

    public override string ExpiryDates(int count, bool passed, bool upcoming)
    {
        var when = (passed, upcoming) switch
        {
            (true, true) => "sind verstrichen oder stehen bevor",
            (true, false) => "sind verstrichen",
            _ => "stehen bevor",
        };
        return $"{count} Ablaufdaten von Configuration Items, für die Sie zuständig sind, {when}";
    }

    public override string AndMore(int count) => $"und {count} weitere";

    private static string Target(string? timer) => timer switch
    {
        "Response" => "Reaktionsziel",
        "Resolution" => "Lösungsziel",
        _ => "SLA-Ziel",
    };
}
