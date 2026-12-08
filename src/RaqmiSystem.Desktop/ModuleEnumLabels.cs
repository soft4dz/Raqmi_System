using System.Globalization;
using System.Windows.Data;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Assets;
using RaqmiSystem.Domain.Compliance;
using RaqmiSystem.Domain.Crm;
using RaqmiSystem.Domain.DataProtection;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Integrations;
using RaqmiSystem.Domain.Directives;
using RaqmiSystem.Domain.Marina;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Domain.Quality;
using RaqmiSystem.Domain.Regulatory;
using RaqmiSystem.Domain.TimeClock;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Application.Workspace;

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

        // ------------------------------------------------------ Journal des anomalies
        [AnomalySource.Client] = "Client",
        [AnomalySource.Collaborateur] = "Collaborateur",
        [AnomalySource.Controle] = "Contrôle",
        [AnomalySource.Maintenance] = "Maintenance",
        [AnomalySource.Autre] = "Autre",
        [AnomalySeverity.Mineure] = "Mineure",
        [AnomalySeverity.Majeure] = "Majeure",
        [AnomalySeverity.Critique] = "Critique",
        [AnomalyStatus.Declaree] = "Déclarée",
        [AnomalyStatus.Affectee] = "Affectée",
        [AnomalyStatus.Corrigee] = "Corrigée",
        [AnomalyStatus.Cloturee] = "Clôturée",
        [AnomalyStatus.SansSuite] = "Sans suite",

        // ---------------------------------------------------------- Immobilisations
        [DepreciationMethod.Lineaire] = "Linéaire",
        [FixedAssetStatus.EnService] = "En service",
        [FixedAssetStatus.Cedee] = "Cédée",
        [FixedAssetStatus.MiseAuRebut] = "Mise au rebut",

        // ----------------------------------------------------- Contrats fournisseurs
        [ContractRenewal.Aucune] = "Sans reconduction",
        [ContractRenewal.Tacite] = "Reconduction tacite",
        [ContractRenewal.Expresse] = "Reconduction expresse",
        [SupplierContractStatus.Brouillon] = "Brouillon",
        [SupplierContractStatus.EnCours] = "En cours",
        [SupplierContractStatus.Termine] = "Terminé",
        [SupplierContractStatus.Resilie] = "Résilié",

        // ------------------------------------------------- Factures fournisseurs
        [SupplierInvoiceStatus.Saisie] = "En saisie",
        [SupplierInvoiceStatus.Approuvee] = "Bon à payer",
        [SupplierInvoiceStatus.Rejetee] = "Rejetée",
        [SupplierInvoiceStatus.Annulee] = "Annulée",

        // Les libelles disent CE QUE L'ON VOIT, pas le nom technique : « conforme » se lit d'un
        // coup d'oeil dans une colonne, « EcartQuantiteEtPrix » se dechiffre.
        [MatchLineStatus.Conforme] = "Conforme",
        [MatchLineStatus.EcartQuantite] = "Écart de quantité",
        [MatchLineStatus.EcartPrix] = "Écart de prix",
        [MatchLineStatus.EcartQuantiteEtPrix] = "Quantité et prix",
        [MatchLineStatus.HorsCommande] = "Hors commande",
        [MatchLineStatus.NonFacturee] = "Non facturée",

        // ------------------------------------------------------------- Prospection
        [OpportunityStage.Nouveau] = "Nouveau",
        [OpportunityStage.Qualifie] = "Qualifié",
        [OpportunityStage.Proposition] = "Proposition",
        [OpportunityStage.Negociation] = "Négociation",
        [OpportunityStage.Gagne] = "Gagné",
        [OpportunityStage.Perdu] = "Perdu",

        // -------------------------------------------------------- Conformité hôtelière
        [IdentityDocumentKind.CarteIdentite] = "Carte d'identité",
        [IdentityDocumentKind.Passeport] = "Passeport",
        [IdentityDocumentKind.PermisConduire] = "Permis de conduire",
        [IdentityDocumentKind.TitreSejour] = "Titre de séjour",
        [IdentityDocumentKind.Autre] = "Autre",
        [HotelClassification.NonClasse] = "Non classé",
        [HotelClassification.UneEtoile] = "1 étoile",
        [HotelClassification.DeuxEtoiles] = "2 étoiles",
        [HotelClassification.TroisEtoiles] = "3 étoiles",
        [HotelClassification.QuatreEtoiles] = "4 étoiles",
        [HotelClassification.CinqEtoiles] = "5 étoiles",

        // ------------------------------------------------- Réclamations clients
        // DEUX LISTES DISTINCTES, et c'est le sujet du module : la CATÉGORIE dit ce dont le
        // client se plaint, la CAUSE dit ce qu'il faut changer pour que ça cesse.
        [ComplaintSource.Reception] = "Réception",
        [ComplaintSource.Telephone] = "Téléphone",
        [ComplaintSource.Courriel] = "Courriel",
        [ComplaintSource.AvisEnLigne] = "Avis en ligne",
        [ComplaintSource.QuestionnaireSejour] = "Questionnaire de séjour",
        [ComplaintSource.Autre] = "Autre",
        [ComplaintCategory.Chambre] = "Chambre",
        [ComplaintCategory.Proprete] = "Propreté",
        [ComplaintCategory.Restauration] = "Restauration",
        [ComplaintCategory.Bruit] = "Bruit",
        [ComplaintCategory.Accueil] = "Accueil",
        [ComplaintCategory.Facturation] = "Facturation",
        [ComplaintCategory.Equipement] = "Équipement",
        [ComplaintCategory.Autre] = "Autre",
        [ComplaintRootCause.DefautEquipement] = "Défaut d'équipement",
        [ComplaintRootCause.ErreurHumaine] = "Erreur humaine",
        [ComplaintRootCause.ProcedureAbsente] = "Procédure absente",
        [ComplaintRootCause.ProcedureNonSuivie] = "Procédure non suivie",
        [ComplaintRootCause.SousEffectif] = "Sous-effectif",
        [ComplaintRootCause.Prestataire] = "Prestataire",
        [ComplaintRootCause.AttenteNonTenue] = "Attente non tenue",
        [ComplaintRootCause.HorsControle] = "Hors contrôle",
        [ComplaintRootCause.Autre] = "Autre",
        [ComplaintStatus.Recue] = "Reçue",
        [ComplaintStatus.Affectee] = "Affectée",
        [ComplaintStatus.Resolue] = "Traitée",
        [ComplaintStatus.Cloturee] = "Clôturée",
        [ComplaintStatus.SansSuite] = "Sans suite",

        // ------------------------------------------------- Gestion documentaire
        [DocumentCategory.Contrat] = "Contrat",
        [DocumentCategory.Facture] = "Facture",
        [DocumentCategory.Courrier] = "Courrier",
        [DocumentCategory.Photo] = "Photo",
        [DocumentCategory.PieceIdentite] = "Pièce d'identité",
        [DocumentCategory.Reglementaire] = "Réglementaire",
        [DocumentCategory.Rh] = "Ressources humaines",
        [DocumentCategory.Technique] = "Technique",
        [DocumentCategory.Autre] = "Autre",
        [DocumentStatus.Active] = "Active",
        [DocumentStatus.Withdrawn] = "Retirée",
        [DocumentSubjectType.Anomaly] = "Anomalie",
        [DocumentSubjectType.Complaint] = "Réclamation",
        [DocumentSubjectType.SupplierContract] = "Contrat fournisseur",
        [DocumentSubjectType.Instruction] = "Instruction",
        [DocumentSubjectType.RegulatoryText] = "Texte réglementaire",
        [DocumentSubjectType.Employee] = "Collaborateur",
        [DocumentSubjectType.SupplierInvoice] = "Facture fournisseur",
        // QUATRE ISSUES DISTINCTES, et les libellés doivent le rester : « rien trouvé » et
        // « format non pris en charge » n'appellent pas la même suite pour l'opérateur.
        [TextExtractionOutcome.NotAttempted] = "Non analysé",
        [TextExtractionOutcome.Extracted] = "Cherchable",
        [TextExtractionOutcome.NoTextFound] = "Sans texte",
        [TextExtractionOutcome.Unsupported] = "Format non lu",
        [TextExtractionOutcome.Failed] = "Lecture impossible",

        // ------------------------------------------------- Alertes & notifications
        [AlertSeverity.Information] = "Pour information",
        [AlertSeverity.Attention] = "À traiter",
        [AlertSeverity.Urgent] = "En retard",
        [AlertSourceKind.Anomaly] = "Anomalie",
        [AlertSourceKind.Complaint] = "Réclamation",
        [AlertSourceKind.SupplierContract] = "Contrat fournisseur",
        [AlertSourceKind.RegulatoryDeadline] = "Échéance réglementaire",
        [AlertSourceKind.Instruction] = "Instruction",
        [AlertSourceKind.Opportunity] = "Affaire commerciale",
        [AlertSourceKind.Document] = "Conservation documentaire",
        [AlertSourceKind.Event] = "Signalement",
        [AlertSourceKind.Agenda] = "Rappel d'agenda",

        // ------------------------------------------------------- Appels d'offres
        [TenderStatus.Brouillon] = "Brouillon",
        [TenderStatus.Publie] = "Publiée",
        [TenderStatus.Ouvert] = "Plis ouverts",
        [TenderStatus.Attribue] = "Attribuée",
        [TenderStatus.Annule] = "Annulée",
        [TenderLotOutcome.EnAttente] = "En attente",
        [TenderLotOutcome.Attribue] = "Attribué",
        [TenderLotOutcome.Infructueux] = "Infructueux",

        // ---------------------------------------------------- Materiels declares
        [DeviceKind.Serrure] = "Serrure",
        [DeviceKind.Pbx] = "PBX",
        [DeviceKind.TerminalPaiement] = "TPE",
        [DeviceKind.Imprimante] = "Imprimante",
        [DeviceLink.Reseau] = "Réseau",
        [DeviceLink.Serie] = "Port série",
        [DeviceLink.Usb] = "USB",
        [DeviceState.Declare] = "Déclaré",
        [DeviceState.Joignable] = "Joignable",
        [DeviceState.Injoignable] = "Injoignable",
        [DeviceState.Retire] = "Retiré",
        [DeviceEventKind.Declaration] = "Déclaration",
        [DeviceEventKind.Essai] = "Essai",
        [DeviceEventKind.Observation] = "Observation",
        [DeviceEventKind.Service] = "Mise en service",

        // ------------------------------------------------------------ Mon espace
        [WorkspaceTaskKind.Anomaly] = "Anomalie",
        [WorkspaceTaskKind.Complaint] = "Réclamation",
        [WorkspaceTaskKind.Housekeeping] = "Chambre à faire",
        [WorkspaceTaskKind.DocumentCheckedOut] = "Pièce réservée"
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
