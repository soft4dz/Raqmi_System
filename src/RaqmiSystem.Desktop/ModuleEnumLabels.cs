using System.Globalization;
using System.Windows.Data;
using RaqmiSystem.Domain.DataProtection;
using RaqmiSystem.Domain.Directives;
using RaqmiSystem.Domain.Marina;
using RaqmiSystem.Domain.Regulatory;
using RaqmiSystem.Domain.TimeClock;

namespace RaqmiSystem.Desktop;

/// <summary>
/// Libelles francais des enumerations exposees par l'API.
///
/// POURQUOI CETTE TABLE EXISTE. L'API serialise les enumerations par leur NOM - « Active »,
/// « ToAssess », « UnknownBadge » - et une grille qui affiche la valeur brute donne un ecran
/// mi-francais mi-anglais. La charte est explicite : « tout libelle visible est en francais
/// accentue » (docs/charte-ui-desktop.md).
///
/// UNE SEULE TABLE ET UN SEUL CONVERTISSEUR, plutot qu'une classe de conversion par enumeration :
/// les modules ajoutes par ce lot en portent onze a eux seuls, et le patron par-enumeration
/// (InventoryLabels, PosLabels) aurait produit onze classes identiques a une ligne pres.
///
/// La traduction vit ICI, cote affichage, et jamais dans le domaine : la valeur envoyee au
/// serveur reste celle du domaine.
/// </summary>
public static class ModuleEnumLabels
{
    private static readonly Dictionary<Enum, string> Labels = new()
    {
        // ---------------------------------------------------------------- PortMaster
        [BerthAssignmentStatus.Active] = "En cours",
        [BerthAssignmentStatus.Ended] = "Terminé",
        [BerthAssignmentStatus.Cancelled] = "Annulé",

        // ---------------------------------------------------- Veille réglementaire
        [RegulatoryImpact.ToAssess] = "À qualifier",
        [RegulatoryImpact.Applicable] = "Applicable",
        [RegulatoryImpact.NotApplicable] = "Non applicable",
        [ComplianceDeadlineStatus.Open] = "Ouverte",
        [ComplianceDeadlineStatus.Done] = "Faite",
        [ComplianceDeadlineStatus.Waived] = "Écartée",

        // ------------------------------------------------- Instructions de direction
        [InstructionStatus.Draft] = "Brouillon",
        [InstructionStatus.Issued] = "Diffusée",
        [InstructionStatus.Closed] = "Clôturée",
        [InstructionStatus.Cancelled] = "Annulée",
        [InstructionPriority.Normal] = "Normale",
        [InstructionPriority.Important] = "Importante",
        [InstructionPriority.Urgent] = "Urgente",

        // ------------------------------------------------------------------ Pointeuses
        [ClockingDirection.In] = "Entrée",
        [ClockingDirection.Out] = "Sortie",
        [ClockingRejection.None] = "—",
        [ClockingRejection.UnknownBadge] = "Badge inconnu",
        [ClockingRejection.InactiveEmployee] = "Collaborateur inactif",
        [ClockingRejection.OtherUnit] = "Autre unité",
        [ClockingRejection.Duplicate] = "Doublon",

        // -------------------------------------------------------- Protection des données
        [ProcessingLegalBasis.Consent] = "Consentement",
        [ProcessingLegalBasis.Contract] = "Exécution du contrat",
        [ProcessingLegalBasis.LegalObligation] = "Obligation légale",
        [ProcessingLegalBasis.LegitimateInterest] = "Intérêt légitime",

    };

    /// <summary>
    /// Libelle francais de la valeur, ou son nom brut quand la table ne la connait pas. Le repli
    /// est volontairement VISIBLE : un libelle anglais qui apparait a l'ecran signale une valeur
    /// ajoutee au domaine et oubliee ici, ce qu'un repli sur une chaine vide masquerait.
    /// </summary>
    public static string Describe(Enum value) => Labels.GetValueOrDefault(value, value.ToString());
}

/// <summary>Convertisseur d'affichage unique, adosse a <see cref="ModuleEnumLabels"/>.</summary>
public sealed class ModuleEnumLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Enum enumeration ? ModuleEnumLabels.Describe(enumeration) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Une option d'enumeration proposee dans une liste deroulante : valeur + libelle.</summary>
public sealed record EnumOption<TEnum>(TEnum Value, string Label)
    where TEnum : struct, Enum
{
    /// <summary>Toutes les valeurs declarees, dans l'ordre du domaine, avec leur libelle francais.</summary>
    public static IReadOnlyList<EnumOption<TEnum>> All { get; } = Enum.GetValues<TEnum>()
        .Select(value => new EnumOption<TEnum>(value, ModuleEnumLabels.Describe((Enum)(object)value)))
        .ToList();
}
