using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Integrations;

public enum DeviceEventKind
{
    /// <summary>Le materiel vient d'etre declare au registre.</summary>
    Declaration,

    /// <summary>Essai de joignabilite, concluant ou non.</summary>
    Essai,

    /// <summary>Observation saisie a la main par un exploitant ou un technicien.</summary>
    Observation,

    /// <summary>Retrait du service, ou remise en service.</summary>
    Service
}

/// <summary>
/// Une ligne de la main courante d'un materiel.
///
/// ELLE S'AJOUTE, ELLE NE SE MODIFIE JAMAIS. C'est ce qui en fait une main courante et non un
/// champ de commentaire : « la serrure du 204 ne repond plus depuis mardi 14 h » ne vaut que si
/// personne n'a pu reecrire mardi. Aucune methode de mutation n'existe sur ce type, et la
/// configuration ne pose aucun chemin de mise a jour.
/// </summary>
public sealed class DeviceEvent
{
    public const int MessageMaxLength = 1000;

    private DeviceEvent()
    {
    }

    public DeviceEvent(Guid deviceId, DeviceEventKind kind, bool success, string message, DateTimeOffset occurredAt, string actor)
    {
        Id = Guid.NewGuid();
        DeviceId = deviceId;
        Kind = DomainText.RequireDefined(kind, nameof(kind));
        Success = success;
        Message = DomainText.Require(message, nameof(message), MessageMaxLength);
        OccurredAt = occurredAt;
        RecordedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public Guid Id { get; private set; }

    public Guid DeviceId { get; private set; }

    public DeviceEventKind Kind { get; private set; }

    /// <summary>Faux pour un essai en echec ou une observation d'incident : c'est ce qu'on filtre.</summary>
    public bool Success { get; private set; }

    public string Message { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;
}
