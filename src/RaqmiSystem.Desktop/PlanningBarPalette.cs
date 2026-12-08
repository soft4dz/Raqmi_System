using System.Windows;
using System.Windows.Media;

namespace RaqmiSystem.Desktop;

// Correspondance (nature du bloc, statut, surreservation) -> couleur de barre du planning.
//
// ELLE A REMPLACE UNE COULEUR QUE LE SERVEUR ENVOYAIT. LodgingService.Forecast renvoyait un
// hexadecimal par statut et la legende du client en gardait une copie manuelle : deux exemplaires
// de la meme decision de design, dans deux couches, qu'aucune verification ne tenait ensemble. Et
// surtout, un serveur ne sait pas quelle apparence est choisie sur le poste - le planning restait
// donc en couleurs claires sur un ecran de nuit, seul ecran du produit dans ce cas.
//
// Le serveur envoie desormais ce qu'il sait (Kind, Status, IsOverbooking) et cette table decide
// de l'apparence. LES BARRES ET LA LEGENDE LA LISENT TOUTES LES DEUX : une seule source, elles ne
// peuvent plus diverger.
//
// Les clefs sont resolues a CHAQUE appel plutot que memorisees : ThemeManager remplace les
// entrees du dictionnaire de ressources quand l'apparence change, et une reference gardee
// pointerait sur le brush de l'ancienne apparence (voir l'en-tete de ThemeManager).
public static class PlanningBarPalette
{
    /// <summary>L'ordre de la legende, qui est celui de la vie d'un dossier puis des indisponibilites.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Legend =
    [
        ("PlanningBarOptionBrush", "Option"),
        ("PlanningBarConfirmedBrush", "Confirmée"),
        ("PlanningBarGuaranteedBrush", "Garantie"),
        ("PlanningBarCheckedInBrush", "En cours"),
        ("PlanningBarCheckedOutBrush", "Partie"),
        ("PlanningBarOverbookingBrush", "Surréservation"),
        ("PlanningBarOutOfOrderBrush", "Hors service technique"),
        ("PlanningBarOutOfServiceBrush", "Hors service exploitation")
    ];

    /// <summary>
    /// La barre d'un bloc du planning. <paramref name="kind"/> et <paramref name="status"/> sont
    /// les valeurs du domaine telles que l'API les envoie ; une valeur inconnue retombe sur le
    /// gris neutre plutot que de lever - un statut ajoute au domaine ne doit pas vider le plan.
    /// </summary>
    public static Brush Resolve(string? kind, string? status, bool isOverbooking)
    {
        // La surreservation prime sur le statut : c'est ce qu'un receptionniste doit voir d'abord.
        if (isOverbooking)
        {
            return Lookup("PlanningBarOverbookingBrush");
        }

        var key = kind switch
        {
            "OutOfOrder" => "PlanningBarOutOfOrderBrush",
            "OutOfService" => "PlanningBarOutOfServiceBrush",
            _ => StatusKey(status)
        };

        return Lookup(key);
    }

    // Qualifiee jusqu'au bout : « Application » seul se resout sur l'espace de noms
    // RaqmiSystem.Application du projet metier, pas sur celui de WPF.
    public static Brush Lookup(string key) =>
        System.Windows.Application.Current?.TryFindResource(key) as Brush ?? Brushes.SlateGray;

    private static string StatusKey(string? status) => status switch
    {
        "Option" => "PlanningBarOptionBrush",
        "Confirmed" => "PlanningBarConfirmedBrush",
        "Guaranteed" => "PlanningBarGuaranteedBrush",
        "CheckedIn" => "PlanningBarCheckedInBrush",
        "CheckedOut" => "PlanningBarCheckedOutBrush",
        _ => "PlanningBarUnknownBrush"
    };
}
