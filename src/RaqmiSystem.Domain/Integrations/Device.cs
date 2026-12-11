using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Integrations;

public enum DeviceKind
{
    /// <summary>Serrure ou controleur de porte.</summary>
    Serrure,

    /// <summary>Autocommutateur telephonique.</summary>
    Pbx,

    /// <summary>Terminal de paiement electronique.</summary>
    TerminalPaiement,

    /// <summary>Imprimante (bon de cuisine, ticket, document).</summary>
    Imprimante
}

public enum DeviceLink
{
    /// <summary>Joignable par le reseau : une adresse et un port.</summary>
    Reseau,

    /// <summary>Port serie local au poste.</summary>
    Serie,

    /// <summary>Branche en USB sur le poste.</summary>
    Usb
}

public enum DeviceState
{
    /// <summary>Declare, jamais eprouve.</summary>
    Declare,

    /// <summary>Dernier essai concluant.</summary>
    Joignable,

    /// <summary>Dernier essai en echec.</summary>
    Injoignable,

    /// <summary>Retire du service : il reste au registre, il n'est plus attendu.</summary>
    Retire
}

/// <summary>
/// Un materiel declare : serrure, PBX, terminal de paiement ou imprimante.
///
/// CE MODULE NE PILOTE RIEN, ET C'EST ECRIT ICI PARCE QUE C'EST LA PREMIERE CHOSE A SAVOIR. Il ne
/// contient aucun pilote, n'encode aucune carte, n'ouvre aucune porte, ne compose aucun numero et
/// n'envoie aucun ticket. Chacun de ces gestes suppose le protocole proprietaire d'un constructeur
/// donne, sous licence, et le produit n'en detient aucun.
///
/// Ce qu'il fait, et qui manquait : il tient le REGISTRE de ce qui est installe - ou, de quelle
/// marque, joignable a quelle adresse - il EPROUVE la joignabilite des materiels reseau, et il
/// garde la MAIN COURANTE de ces essais. Un exploitant qui doit dire a un installateur « la
/// serrure du 204 ne repond plus depuis mardi 14 h » a aujourd'hui de quoi le dire.
///
/// La difference avec un module qui piloterait vraiment est enorme, et la description du catalogue
/// la porte : annoncer « integrations materielles » sans la dire laisserait croire qu'ouvrir une
/// porte depuis la reception fonctionne, ce qui est faux.
/// </summary>
public sealed class Device : AuditableEntity
{
    public const int CodeMaxLength = 40;
    public const int LabelMaxLength = 160;
    public const int LocationMaxLength = 160;
    public const int EndpointMaxLength = 200;
    public const int VendorMaxLength = 120;
    public const int ReasonMaxLength = 500;

    private Device()
    {
    }

    public Device(
        string code,
        string hotelUnitCode,
        DeviceKind kind,
        string label,
        string? vendor,
        string? location,
        DeviceLink link,
        string endpoint,
        DateTimeOffset now,
        string actor)
    {
        Code = DomainText.RequireCode(code, nameof(code), CodeMaxLength);
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Kind = DomainText.RequireDefined(kind, nameof(kind));
        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        Vendor = DomainText.Optional(vendor, nameof(vendor), VendorMaxLength);
        Location = DomainText.Optional(location, nameof(location), LocationMaxLength);
        Link = DomainText.RequireDefined(link, nameof(link));
        Endpoint = RequireEndpoint(link, endpoint);
        MarkCreated(actor, now);
    }

    public string Code { get; private set; } = string.Empty;

    public string HotelUnitCode { get; private set; } = string.Empty;

    public DeviceKind Kind { get; private set; }

    public string Label { get; private set; } = string.Empty;

    public string? Vendor { get; private set; }

    /// <summary>Ou il se trouve physiquement : « chambre 204 », « comptoir », « cuisine chaude ».</summary>
    public string? Location { get; private set; }

    public DeviceLink Link { get; private set; }

    /// <summary>« 192.168.1.40:4370 » en reseau, « COM3 » en serie, un nom de peripherique en USB.</summary>
    public string Endpoint { get; private set; } = string.Empty;

    public DeviceState State { get; private set; } = DeviceState.Declare;

    public DateTimeOffset? LastProbedAt { get; private set; }

    /// <summary>Ce que le dernier essai a repondu, en clair. Null tant qu'aucun essai n'a eu lieu.</summary>
    public string? LastProbeMessage { get; private set; }

    public DateTimeOffset? RetiredAt { get; private set; }

    public string? RetirementReason { get; private set; }

    public bool IsActive => State is not DeviceState.Retire;

    public void Amend(
        string label,
        string? vendor,
        string? location,
        DeviceLink link,
        string endpoint,
        DateTimeOffset now,
        string actor)
    {
        RequireActive();

        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        Vendor = DomainText.Optional(vendor, nameof(vendor), VendorMaxLength);
        Location = DomainText.Optional(location, nameof(location), LocationMaxLength);
        Link = DomainText.RequireDefined(link, nameof(link));
        Endpoint = RequireEndpoint(link, endpoint);
        MarkUpdated(actor, now);
    }

    /// <summary>
    /// Enregistre le resultat d'un essai de joignabilite. L'essai lui-meme est fait par
    /// l'infrastructure - le domaine ne connait pas le reseau - mais c'est lui qui decide ce que le
    /// resultat veut dire pour l'etat du materiel.
    /// </summary>
    public void RecordProbe(bool reachable, string message, DateTimeOffset now, string actor)
    {
        RequireActive();

        State = reachable ? DeviceState.Joignable : DeviceState.Injoignable;
        LastProbedAt = now;
        LastProbeMessage = DomainText.Require(message, nameof(message), ReasonMaxLength);
        MarkUpdated(actor, now);
    }

    /// <summary>
    /// Retire le materiel du service. IL N'EST PAS SUPPRIME : sa main courante reste lisible, et
    /// c'est souvent elle qu'on relit - « depuis quand cette serrure posait-elle probleme ? » se
    /// demande justement apres l'avoir remplacee.
    /// </summary>
    public void Retire(string reason, DateTimeOffset now, string actor)
    {
        RequireActive();

        State = DeviceState.Retire;
        RetiredAt = now;
        RetirementReason = DomainText.Require(reason, nameof(reason), ReasonMaxLength);
        MarkUpdated(actor, now);
    }

    public void Restore(DateTimeOffset now, string actor)
    {
        if (State is not DeviceState.Retire)
        {
            throw new InvalidOperationException("Ce matériel est déjà en service.");
        }

        State = DeviceState.Declare;
        RetiredAt = null;
        RetirementReason = null;
        LastProbedAt = null;
        LastProbeMessage = null;
        MarkUpdated(actor, now);
    }

    private void RequireActive()
    {
        if (!IsActive)
        {
            throw new InvalidOperationException(
                "Ce matériel est retiré du service. Remettez-le en service avant de le modifier.");
        }
    }

    /// <summary>
    /// UN MATERIEL RESEAU PORTE UN PORT, LES AUTRES NON. Sans cette garde, « 192.168.1.40 » sans
    /// port serait accepte et l'essai de joignabilite echouerait plus tard avec un message que
    /// personne ne saurait relier a la saisie.
    /// </summary>
    private static string RequireEndpoint(DeviceLink link, string endpoint)
    {
        var value = DomainText.Require(endpoint, nameof(endpoint), EndpointMaxLength);

        if (link is not DeviceLink.Reseau)
        {
            return value;
        }

        var separator = value.LastIndexOf(':');

        if (separator <= 0
            || separator == value.Length - 1
            || !int.TryParse(value[(separator + 1)..], out var port)
            || port is < 1 or > 65535)
        {
            throw new ArgumentException(
                "Une adresse réseau s'écrit « hôte:port », le port entre 1 et 65535 (exemple : 192.168.1.40:4370).",
                nameof(endpoint));
        }

        return value;
    }
}
