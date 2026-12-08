using RaqmiSystem.Domain.Ged;

namespace RaqmiSystem.Desktop;

/// <summary>Un dossier dont on veut discuter : son type GED, son identifiant et sa référence lisible.</summary>
public sealed record MessagingDossier(DocumentSubjectType Type, Guid Id, string Reference);

/// <summary>
/// « Discuter de ce dossier » (messagerie interne, module 1.10).
///
/// Les vues de module ne se connaissent pas (ModuleViewContext) : l'écran d'un dossier DÉPOSE
/// ici sa demande, puis ouvre l'onglet de la messagerie par le chemin habituel
/// (<c>ModuleViewContext.NavigateTo</c>). La messagerie la RETIRE à son chargement - elle est
/// rechargée à chaque ouverture - et ouvre la conversation du dossier, ou en prépare une.
///
/// Une seule demande à la fois, la dernière gagne : c'est un clic, pas une file d'attente.
/// Monothread comme tout le client : aucun verrou.
/// </summary>
public static class MessagingLaunch
{
    /// <summary>L'onglet de la messagerie interne.</summary>
    public const int TabIndex = 58;

    private static MessagingDossier? pending;

    public static void Request(MessagingDossier dossier) => pending = dossier;

    public static MessagingDossier? Take()
    {
        var taken = pending;
        pending = null;
        return taken;
    }

    /// <summary>Oublie la demande en cours (fermeture de session).</summary>
    public static void Clear() => pending = null;
}
