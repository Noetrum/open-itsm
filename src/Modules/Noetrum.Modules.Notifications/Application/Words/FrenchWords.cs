using static Noetrum.Modules.Cmdb.Contracts.CmdbReminderEvents;

namespace Noetrum.Modules.Notifications.Application.Words;

/// <summary>
/// French, with "vous". "ticket" stands before the number where "de" or "à" would come, as whether they contract depends on the
/// number's prefix, and it avoids having to know the gender.
/// </summary>
internal sealed class FrenchWords : NotificationWords
{
    private static readonly string[] Months =
        ["janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre"];

    public override string Someone => "Quelqu’un";

    public override string Automation => "Automatisation";

    public override string UnnamedGroup => "groupe";

    public override string RatingRequest => "Êtes-vous satisfait de notre aide ? Vous pouvez évaluer le traitement de ce ticket sur sa page.";

    public override string OpenIt => "Ouvrir :";

    public override string WhyWatching => "Vous recevez ce message car vous suivez ce ticket. Vous pouvez cesser de le suivre sur sa page.";

    public override string Footer => "Ceci est un message automatique de Noetrum. Choisissez les e-mails que vous recevez dans vos paramètres de notification.";

    protected internal override IReadOnlyDictionary<string, string> ShippedStatuses { get; } = new Dictionary<string, string>
    {
        ["New"] = "Nouveau",
        ["In progress"] = "En cours",
        ["On hold"] = "En attente",
        ["Resolved"] = "Résolu",
        ["Closed"] = "Fermé",
    };

    public override string ApprovalRequested(string number) => $"Le ticket {number} attend votre approbation";

    public override string ApprovalReminder(string number) => $"Le ticket {number} attend toujours votre approbation";

    public override string Approved(string number) => $"Le ticket {number} a été approuvé";

    public override string Rejected(string number, string actor) => $"{actor} a refusé le ticket {number}";

    public override string ApprovalExpired(string number) => $"L’approbation du ticket {number} a expiré sans décision ; demandez-la à nouveau";

    public override string ApprovalSuperseded(string number) => $"L’approbation du ticket {number} n’est plus valable après une modification ; demandez-la à nouveau";

    public override string RuleRan(string number, string rule) => $"{rule} sur {number}";

    public override string Received(string number) => $"Votre demande {number} a été reçue";

    public override string AssignedToYou(string number) => $"Le ticket {number} vous a été affecté";

    public override string AssignedToGroup(string number, string group) => $"Le ticket {number} attend dans la file « {group} »";

    public override string Replied(string number, string actor) => $"{actor} a répondu sur le ticket {number}";

    public override string NoteAdded(string number, string actor, bool isPublic) => isPublic ? $"{actor} a ajouté une note au ticket {number}" : $"{actor} a ajouté une note interne au ticket {number}";

    public override string FilesAdded(string number, string actor, bool isPublic) => isPublic ? $"{actor} a ajouté des fichiers au ticket {number}" : $"{actor} a ajouté des fichiers internes au ticket {number}";

    public override string MadeWatcher(string number, string actor) => $"{actor} vous a ajouté aux abonnés du ticket {number}";

    public override string NewStatus(string number, string status) => $"Nouveau statut du ticket {number} : {status}";

    public override string StatusChanged(string number) => $"Le statut du ticket {number} a changé";

    public override string Resolved(string number) => $"Le ticket {number} a été résolu";

    public override string SlaWarning(string number, string? timer) => $"Le ticket {number} approche de son échéance {Target(timer)}";

    public override string SlaBreached(string number, string? timer) => $"Le ticket {number} a dépassé son échéance {Target(timer)}";

    public override string Updated(string number) => $"Le ticket {number} a été mis à jour";

    public override string NewChatMessages(string number) => $"Vous avez de nouveaux messages de chat sur le ticket {number}";

    public override string ChatUnanswered(string number) => $"Personne n’a répondu à un chat sur le ticket {number}";

    public override string ChatUnseen(string number) => $"Le ticket {number} a des messages de chat que personne n’a vus";

    public override string ChatEnded(string number) => $"Un chat sur le ticket {number} s’est terminé";

    public override string Expiry(ExpiryKind what, bool hasPassed, DateOnly on)
    {
        var verb = (what, hasPassed) switch
        {
            (ExpiryKind.Warranty, false) => "– la garantie prend fin",
            (ExpiryKind.Warranty, true) => "– la garantie a pris fin",
            (ExpiryKind.Support, false) => "– le support prend fin",
            (ExpiryKind.Support, true) => "– le support a pris fin",
            (_, false) => "expire",
            (_, true) => "a expiré",
        };
        return $"{verb} le {(on.Day == 1 ? "1er" : on.Day)} {Months[on.Month - 1]} {on.Year}";
    }

    public override string ExpiryDates(int count, bool passed, bool upcoming)
    {
        var when = (passed, upcoming) switch
        {
            (true, true) => "sont passées ou approchent",
            (true, false) => "sont passées",
            _ => "approchent",
        };
        return $"{count} dates d’expiration d’éléments de configuration dont vous avez la charge {when}";
    }

    public override string AndMore(int count) => $"et {count} de plus";

    private static string Target(string? timer) => timer switch
    {
        "Response" => "de réponse",
        "Resolution" => "de résolution",
        _ => "SLA",
    };
}
