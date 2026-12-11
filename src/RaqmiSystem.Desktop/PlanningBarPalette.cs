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
// La table rend des NOMS de couleurs du theme, jamais des couleurs : l'ecran les pose par
// reference (SetResourceReference, ou ThemeKey dans un modele XAML). ThemeManager remplace les
// entrees du dictionnaire quand l'apparence change ; une couleur copiee resterait celle de
// l'ancienne apparence, une reference suit la bascule sans que le planning soit reconstruit.
public static class PlanningBarPalette
{
    /// <summary>Texte des barres : blanc sur chacune des teintes, en clair comme en sombre.</summary>
    public const string ForegroundKey = "PlanningBarForegroundBrush";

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
    /// La couleur (nom de ressource du theme) d'un bloc du planning. <paramref name="kind"/> et
    /// <paramref name="status"/> sont les valeurs du domaine telles que l'API les envoie ; une
    /// valeur inconnue retombe sur le gris neutre plutot que de lever - un statut ajoute au
    /// domaine ne doit pas vider le plan.
    /// </summary>
    public static string ResolveKey(string? kind, string? status, bool isOverbooking)
    {
        // La surreservation prime sur le statut : c'est ce qu'un receptionniste doit voir d'abord.
        if (isOverbooking)
        {
            return "PlanningBarOverbookingBrush";
        }

        return kind switch
        {
            "OutOfOrder" => "PlanningBarOutOfOrderBrush",
            "OutOfService" => "PlanningBarOutOfServiceBrush",
            _ => StatusKey(status)
        };
    }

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
