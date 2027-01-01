using static Noetrum.Modules.Cmdb.Contracts.CmdbReminderEvents;

namespace Noetrum.Modules.Notifications.Application.Words;

/// <summary>Neutral Spanish, with "usted".</summary>
internal sealed class SpanishWords : NotificationWords
{
    private static readonly string[] Months =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    public override string Someone => "Alguien";

    public override string Automation => "Automatización";

    public override string UnnamedGroup => "grupo";

    public override string RatingRequest => "¿Qué tal lo hicimos? Puede valorar la atención recibida en la página del ticket.";

    public override string OpenIt => "Abrir:";

    public override string WhyWatching => "Recibe este mensaje porque sigue este ticket. Puede dejar de seguirlo en su página.";

    public override string Footer => "Este es un mensaje automático de Noetrum. Elija qué correos recibe en la configuración de sus notificaciones.";

    protected internal override IReadOnlyDictionary<string, string> ShippedStatuses { get; } = new Dictionary<string, string>
    {
        ["New"] = "Nuevo",
        ["In progress"] = "En curso",
        ["On hold"] = "En espera",
        ["Resolved"] = "Resuelto",
        ["Closed"] = "Cerrado",
    };

    public override string ApprovalRequested(string number) => $"{number} necesita su aprobación";

    public override string ApprovalReminder(string number) => $"{number} sigue esperando su aprobación";

    public override string Approved(string number) => $"Se aprobó {number}";

    public override string Rejected(string number, string actor) => $"{actor} rechazó {number}";

    public override string ApprovalExpired(string number) => $"La aprobación de {number} caducó sin una decisión; solicítela de nuevo";

    public override string ApprovalSuperseded(string number) => $"La aprobación de {number} dejó de ser válida por una modificación; solicítela de nuevo";

    public override string RuleRan(string number, string rule) => $"{rule} en {number}";

    public override string Received(string number) => $"Hemos recibido su solicitud {number}";

    public override string AssignedToYou(string number) => $"Se le asignó {number}";

    public override string AssignedToGroup(string number, string group) => $"{number} está esperando en la cola de {group}";

    public override string Replied(string number, string actor) => $"{actor} respondió en {number}";

    public override string NoteAdded(string number, string actor, bool isPublic) => isPublic ? $"{actor} añadió una nota a {number}" : $"{actor} añadió una nota interna a {number}";

    public override string FilesAdded(string number, string actor, bool isPublic) => isPublic ? $"{actor} añadió archivos a {number}" : $"{actor} añadió archivos internos a {number}";

    public override string MadeWatcher(string number, string actor) => $"{actor} le añadió a los seguidores de {number}";

    public override string NewStatus(string number, string status) => $"Nuevo estado de {number}: {status}";

    public override string StatusChanged(string number) => $"Cambió el estado de {number}";

    public override string Resolved(string number) => $"Se resolvió {number}";

    public override string SlaWarning(string number, string? timer) => $"{number} está cerca de su límite de {Target(timer)}";

    public override string SlaBreached(string number, string? timer) => $"{number} ha superado su límite de {Target(timer)}";

    public override string Updated(string number) => $"Se actualizó {number}";

    public override string NewChatMessages(string number) => $"Tiene mensajes de chat nuevos en {number}";

    public override string ChatUnanswered(string number) => $"Nadie respondió a un chat en {number}";

    public override string ChatUnseen(string number) => $"{number} tiene mensajes de chat que nadie ha visto";

    public override string ChatEnded(string number) => $"Terminó un chat en {number}";

    public override string Expiry(ExpiryKind what, bool hasPassed, DateOnly on)
    {
        var verb = (what, hasPassed) switch
        {
            (ExpiryKind.Warranty, false) => "– la garantía termina",
            (ExpiryKind.Warranty, true) => "– la garantía terminó",
            (ExpiryKind.Support, false) => "– el soporte termina",
            (ExpiryKind.Support, true) => "– el soporte terminó",
            (_, false) => "caduca",
            (_, true) => "caducó",
        };
        return $"{verb} el {on.Day} de {Months[on.Month - 1]} de {on.Year}";
    }

    public override string ExpiryDates(int count, bool passed, bool upcoming)
    {
        var when = (passed, upcoming) switch
        {
            (true, true) => "han pasado o están próximas",
            (true, false) => "han pasado",
            _ => "están próximas",
        };
        return $"{count} fechas de vencimiento de elementos de configuración a su cargo {when}";
    }

    public override string AndMore(int count) => $"y {count} más";

    private static string Target(string? timer) => timer switch
    {
        "Response" => "respuesta",
        "Resolution" => "resolución",
        _ => "SLA",
    };
}
