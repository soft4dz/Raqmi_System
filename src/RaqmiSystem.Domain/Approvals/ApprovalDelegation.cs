using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Approvals;

/// <summary>
/// Où en est une délégation au jour dit. C'est un état CALCULÉ (période et révocation), jamais
/// stocké : une délégation passe d'« à venir » à « active » puis à « terminée » sans que
/// personne n'écrive en base, et une colonne de statut finirait par mentir.
/// </summary>
public enum ApprovalDelegationStatus
{
    Upcoming = 1,
    Active = 2,
    Expired = 3,
    Revoked = 4
}

/// <summary>
/// « Mes délégations » (module 1.9, docs/reorganisation/14 § 5) : pendant une absence, le
/// DÉLÉGANT confie au DÉLÉGATAIRE le droit de décider les étapes de validation qui exigent un de
/// ses rôles, sur une période en journées d'Alger.
///
/// Ce que la délégation NE fait PAS compte autant que ce qu'elle fait :
/// <list type="bullet">
///   <item>elle ne donne aucune autre permission - ni lecture, ni saisie. Le délégataire décide
///         avec ses propres droits d'accès, et seule l'étape lui devient décidable ;</item>
///   <item>elle ne se propage pas. Elle porte sur les rôles que le délégant détient EN PROPRE, et
///         c'est encore en propre qu'on les vérifie au moment de décider : un délégataire ne
///         détient pas le rôle reçu, il ne peut donc pas le déléguer à son tour ;</item>
///   <item>elle ne survit pas au délégant : s'il perd le rôle, la délégation cesse de l'ouvrir
///         sans qu'on ait à la révoquer.</item>
/// </list>
///
/// Une délégation n'est jamais supprimée ni modifiée après coup : on la révoque, et la ligne
/// reste comme trace de qui a pu décider pour qui, et quand.
/// </summary>
public sealed class ApprovalDelegation : AuditableEntity
{
    /// <summary>Durée maximale, bornes comprises (décision 3 du cahier des charges).</summary>
    public const int MaxDays = 90;

    public const int ReasonMaxLength = 200;

    private ApprovalDelegation()
    {
    }

    /// <param name="role">Le rôle délégué, ou nul pour « tous mes rôles de validation ».</param>
    /// <param name="today">Le jour d'Alger de la création : une délégation ne commence pas dans le passé.</param>
    public ApprovalDelegation(
        Guid delegatorUserId,
        Guid delegateUserId,
        string? role,
        DateOnly startsOn,
        DateOnly endsOn,
        string? reason,
        DateOnly today)
    {
        if (delegatorUserId == Guid.Empty || delegateUserId == Guid.Empty)
        {
            throw new ArgumentException("Le délégant et le délégataire sont obligatoires.");
        }

        if (delegatorUserId == delegateUserId)
        {
            throw new ArgumentException("On ne se délègue pas ses validations à soi-même : choisissez un collègue.");
        }

        if (startsOn < today)
        {
            throw new ArgumentException("Une délégation ne peut pas commencer dans le passé.", nameof(startsOn));
        }

        if (endsOn < startsOn)
        {
            throw new ArgumentException("La fin de la délégation précède son début.", nameof(endsOn));
        }

        if (endsOn.DayNumber - startsOn.DayNumber + 1 > MaxDays)
        {
            throw new ArgumentException(
                $"Une délégation dure {MaxDays} jours au plus : au-delà, c'est une affectation de rôle, pas une absence.",
                nameof(endsOn));
        }

        DelegatorUserId = delegatorUserId;
        DelegateUserId = delegateUserId;
        Role = NormalizeRole(role);
        StartsOn = startsOn;
        EndsOn = endsOn;
        Reason = NormalizeReason(reason);
    }

    public Guid DelegatorUserId { get; private set; }

    public Guid DelegateUserId { get; private set; }

    /// <summary>Le rôle délégué, ou nul quand tous les rôles de validation du délégant le sont.</summary>
    public string? Role { get; private set; }

    /// <summary>Premier jour (heure d'Alger), compris.</summary>
    public DateOnly StartsOn { get; private set; }

    /// <summary>Dernier jour (heure d'Alger), compris.</summary>
    public DateOnly EndsOn { get; private set; }

    public string? Reason { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevokedBy { get; private set; }

    public ApprovalDelegationStatus StatusOn(DateOnly day)
    {
        if (RevokedAt is not null)
        {
            return ApprovalDelegationStatus.Revoked;
        }

        if (day < StartsOn)
        {
            return ApprovalDelegationStatus.Upcoming;
        }

        return day > EndsOn ? ApprovalDelegationStatus.Expired : ApprovalDelegationStatus.Active;
    }

    public bool IsActiveOn(DateOnly day) => StatusOn(day) == ApprovalDelegationStatus.Active;

    /// <summary>La délégation porte-t-elle sur ce rôle ? Toujours vrai pour « tous mes rôles ».</summary>
    public bool Covers(string role) =>
        Role is null || string.Equals(Role, role, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Deux délégations du même délégant au même délégataire se recouvrent si leurs périodes se
    /// chevauchent et qu'un même rôle est délégué par les deux. Les accepter n'ouvrirait rien de
    /// plus, mais la liste montrerait deux lignes pour un seul droit - et révoquer l'une
    /// laisserait l'autre ouvrir encore ce que le délégant croit avoir repris.
    /// </summary>
    public bool Overlaps(string? role, DateOnly startsOn, DateOnly endsOn) =>
        RevokedAt is null
        && startsOn <= EndsOn
        && StartsOn <= endsOn
        && (Role is null || role is null || string.Equals(Role, role, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Reprend la délégation. Une délégation terminée n'a plus rien à reprendre, et une
    /// délégation révoquée l'est une fois : les deux refus disent l'état à celui qui croit encore
    /// pouvoir agir.
    /// </summary>
    public void Revoke(string revokedBy, DateTimeOffset utcNow, DateOnly today)
    {
        switch (StatusOn(today))
        {
            case ApprovalDelegationStatus.Revoked:
                throw new InvalidOperationException("Cette délégation est déjà révoquée.");
            case ApprovalDelegationStatus.Expired:
                throw new InvalidOperationException("Cette délégation est terminée : il n'y a plus rien à révoquer.");
        }

        RevokedAt = utcNow;
        RevokedBy = string.IsNullOrWhiteSpace(revokedBy) ? "system" : revokedBy.Trim();
        MarkUpdated(RevokedBy, utcNow);
    }

    private static string? NormalizeRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return null;
        }

        // Les rôles délégables sont exactement ceux qu'une étape peut exiger : déléguer un rôle
        // qu'aucune étape ne demande n'ouvrirait rien, et le laisser passer ferait croire le
        // contraire. La casse du catalogue est stockée, comme pour les étapes.
        var canonical = ApprovalStep.AllowedRoles
            .FirstOrDefault(allowed => string.Equals(allowed, role.Trim(), StringComparison.OrdinalIgnoreCase));

        return canonical
            ?? throw new ArgumentException(
                "Ce rôle ne décide aucune étape de validation : il n'y a rien à déléguer.", nameof(role));
    }

    private static string? NormalizeReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        var trimmed = reason.Trim();

        if (trimmed.Length > ReasonMaxLength)
        {
            throw new ArgumentException($"Le motif tient en {ReasonMaxLength} caractères au plus.", nameof(reason));
        }

        return trimmed;
    }
}
