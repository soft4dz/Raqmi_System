using System.Diagnostics;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop;

// Etat d'avancement reel d'un module dans le depot .NET.
//   Disponible : ecran utilisable maintenant dans l'application.
//   ApiPrete   : backend et API livres et testes, ecran client a venir.
//   Partiel    : partiellement couvert (API seule, fonction absorbee par un
//                autre ecran, ou outillage serveur hors application).
//   Planifie   : pas encore developpe.
public enum ModuleStatus
{
    Disponible,
    ApiPrete,
    Partiel,
    Planifie
}

// Une ligne du catalogue des modules de l'ERP (leur nombre : ModuleCatalog.ExpectedTotal).
//   Order         : numero d'ordre fonctionnel ("4.5", "22.8"), non numerique.
//   PermissionKey : cle de PermissionCatalog exigee pour ouvrir le module ;
//                   null = module jamais verrouille par permission.
//   TabIndex      : index de l'onglet de MainTabs quand un ecran existe ;
//                   null = carte non cliquable.
//   StatusNote    : precision affichee en info-bulle (statut Partiel).
public sealed record ModuleCatalogEntry(
    string Order,
    string Group,
    string Name,
    string Description,
    string Priority,
    ModuleStatus Status,
    string? PermissionKey = null,
    int? TabIndex = null,
    string? StatusNote = null);

// Source unique de verite de l'ecran d'accueil : les modules de l'ERP (ExpectedTotal), leur
// groupe fonctionnel, leur priorite et leur avancement dans ce depot.
// L'ordre de la liste est l'ordre d'affichage ; le regroupement par Group est
// realise par la vue (CollectionViewSource), pas ici.
public static class ModuleCatalog
{
    // Totaux attendus - garde de coherence verifiee au chargement du type.
    public const int ExpectedTotal = 61;
    public const int ExpectedAvailable = 61;
    public const int ExpectedApiReady = 0;
    public const int ExpectedPartial = 0;
    public const int ExpectedPlanned = 0;

    // Libelles affiches des groupes fonctionnels (ordre d'apparition).
    public static class Groups
    {
        public const string Socle = "Socle";
        public const string Finance = "Finance";
        public const string Exploitation = "Exploitation";
        public const string Juridique = "Juridique & commercial";
        public const string RessourcesHumaines = "Ressources humaines";
        public const string Controle = "Contrôle";
        public const string Conformite = "Conformité & légal";
        public const string Pilotage = "Pilotage";
        public const string Specifique = "Spécifique";
        public const string Documentaire = "Système documentaire";
        public const string Systeme = "Système";
    }

    // Cle ASCII du groupe -> icone vectorielle "ModuleGroupIcon.<cle>" declaree
    // dans Themes/RaqmiTheme.xaml. Evite de manipuler des libelles accentues
    // dans les cles de ressources.
    private static readonly IReadOnlyDictionary<string, string> IconKeys =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Groups.Socle] = "Socle",
            [Groups.Finance] = "Finance",
            [Groups.Exploitation] = "Exploitation",
            [Groups.Juridique] = "Juridique",
            [Groups.RessourcesHumaines] = "RessourcesHumaines",
            [Groups.Controle] = "Controle",
            [Groups.Conformite] = "Conformite",
            [Groups.Pilotage] = "Pilotage",
            [Groups.Specifique] = "Specifique",
            [Groups.Documentaire] = "Documentaire",
            [Groups.Systeme] = "Systeme"
        };

    static ModuleCatalog()
    {
        // Garde de coherence : le tableau de verite du depot compte 50 modules,
        // repartis en 31 Disponible / 0 API prete / 0 Partiel / 19 Planifie.
        // Plus aucun module partiel : le 10.6 (Groupes & MICE) a recu son volet
        // groupes - allotements et rooming lists - qui manquait a l'appel.
        // La vague E1 fait passer trois modules d'exploitation de Planifie a
        // Disponible : Stocks (11), Cuisine (11.5) et Achats (12).
        // Le module 29 passe Disponible en supervision seule, et change de nom au
        // passage : il tient un registre des postes, il ne synchronise rien.
        // La bibliotheque KPI (onglet 29) fait passer le 25.4 (Comparatif inter-unites)
        // de Planifie a Disponible : tableau de bord d'indicateurs, comparatif et alertes.
        // Le module 5.4 (Fiscalite DGI & SIFEC) passe Disponible : registres TVA ventes/achats,
        // declaration mensuelle, G50, retenue a la source, liasse fiscale et connecteur SIFEC
        // (mode sandbox uniquement - la production n'a pas d'integration DGI reelle).
        // Le PMS front office (10.1, onglet 30) ajoute la 50e ligne, et c'est la premiere fois
        // que ce catalogue compte plus de modules que le tableau source. C'est assume : le
        // module 10 a desormais DEUX ecrans, le parametrage et la vente d'un cote,
        // l'exploitation quotidienne de l'autre, et une entree ne pouvant porter qu'un seul
        // onglet, le second ecran serait sinon absent de la barre laterale - donc introuvable
        // pour une reception qui ne connait pas la bande d'onglets.
        // Le lot « modules autonomes » fait passer CINQ entrees de Planifie a Disponible d'un
        // coup (35 -> 40 Disponible, 15 -> 10 Planifie), onglets 35 a 39 : 26 PortMaster,
        // 23.6 Veille juridique, 22.8 Decisions & instructions, 21.2 Pointeuses,
        // 23.2 Protection des donnees. Trois de leurs DESCRIPTIONS ont ete reduites au meme
        // moment - « sans facturation », « n'alimente pas la paie », « n'execute aucune purge » -
        // parce que la carte du module est ce qu'un exploitant lit avant d'ouvrir l'ecran, et
        // qu'un module annonce plus large qu'il n'est laisse un trou que personne ne comble.
        // Le lot « registres autonomes » fait passer QUATRE entrees de Planifie a Disponible
        // (40 -> 44 Disponible, 10 -> 6 Planifie), onglets 40 a 43 : 22.6 Journal des anomalies,
        // 23.4 Immobilisations, 20 Contrats fournisseurs, 20.2 Pipeline de prospection. DEUX
        // d'entre elles ont ete RENOMMEES et trois ont vu leur description reduite : 20 ne
        // couvre plus que le contrat fournisseur - conventions, allotements et echeances
        // existaient deja ailleurs - et 23.4 ne couvre que les immobilisations. Le catalogue dit
        // ce qui est livre, pas ce que le tableau source annoncait.
        // L'alimentation comptable (5.6, onglet 44) ajoute la 51e ligne : jusqu'ici AUCUN module
        // n'ecrivait en comptabilite, et un exploitant qui facturait devait ressaisir l'ecriture a
        // la main. Elle est en P1 et non P2 - c'est le chainon qui manquait au produit, pas un
        // module de plus.
        // La conformite hoteliere (23, onglet 45) passe Disponible : registre des voyageurs,
        // taxe de sejour posee sur la note du client, frequentation par nationalite. Elle est en
        // P1 - une fiche de police n'est pas optionnelle pour un hotel.
        // La qualite et les reclamations clients (18, onglet 46) passe Disponible (46 -> 47
        // Disponible, 5 -> 4 Planifie). Sa description a ete REDUITE au passage : elle annonce
        // desormais que le geste commercial est ENREGISTRE et non pose sur la note, parce qu'un
        // exploitant qui lit « reclamations » suppose qu'une remise s'y accorde, et qu'un module
        // annonce plus large qu'il n'est laisse un trou que personne ne comble.
        // La gestion documentaire (27, onglet 47) passe Disponible (47 -> 48 Disponible, 4 -> 3
        // Planifie). Sa description a ete REDUITE : le mot « signature » en est retire, parce
        // qu'une signature electronique au sens legal suppose un certificat qualifie et une
        // autorite de certification, dont le produit ne dispose pas. Le module SCELLE - il
        // atteste que ces octets etaient la a cette date sous ce nom - et rien de plus.
        // Les alertes et notifications (25.2, onglet 48) passent Disponible (48 -> 49
        // Disponible, 3 -> 2 Planifie). Passees en P1 et non P2 : NEUF modules livres
        // portaient « aucun canal de diffusion » comme limite ecrite, et ce module les
        // debloque tous. Sa description dit ce qu'il NE fait PAS - ni courriel, ni SMS - parce
        // qu'un exploitant qui croit avoir ete prevenu par courriel ne viendra jamais ouvrir
        // l'ecran.
        // Mon espace (1.5, onglet 49) ajoute la 52e ligne (49 -> 50 Disponible, 2 Planifie
        // inchange). C'est le SEUL ecran qui regroupe par PERSONNE ce que tous les autres
        // rangent par objet : anomalies, reclamations, chambres, pieces reservees, demandes
        // d'approbation et activite. Il n'a AUCUNE table et n'ecrit rien - il lit six modules,
        // filtre chacun par la cle de lecture de son module d'origine, et mene a leur ecran.
        //
        // Factures fournisseurs (12.2, onglet 50) ajoute la 53e ligne (50 -> 51 Disponible,
        // 2 Planifie inchange). C'est le CHAINON qui manquait au module 12 : la commande et la
        // reception existaient, la facture n'existait nulle part - et son absence bloquait a
        // elle seule le rapprochement a trois voies, les echeances de paiement et le volet
        // achats de l'alimentation comptable.
        //
        // Toute edition qui casse ces totaux doit etre volontaire et reportee ici.
        EnsureCount("total", Entries.Count, ExpectedTotal);
        EnsureCount("Disponible", CountOf(ModuleStatus.Disponible), ExpectedAvailable);
        EnsureCount("API prete", CountOf(ModuleStatus.ApiPrete), ExpectedApiReady);
        EnsureCount("Partiel", CountOf(ModuleStatus.Partiel), ExpectedPartial);
        EnsureCount("Planifie", CountOf(ModuleStatus.Planifie), ExpectedPlanned);
    }

    public static IReadOnlyList<ModuleCatalogEntry> Entries { get; } = new[]
    {
        // ---------------------------------------------------------------- Socle
        new ModuleCatalogEntry("1", Groups.Socle, "Administration & utilisateurs",
            "Comptes, rôles, permissions et périmètres",
            "P0", ModuleStatus.Disponible, PermissionCatalog.UsersRead, 10),
        // 1.2 n'existe pas dans le tableau source : entree AJOUTEE, comme 1.5, 10.1 et 5.6 avant
        // elle. Le module 1 AFFECTE des roles a des comptes ; il n'a jamais permis d'en FABRIQUER
        // un - les huit roles du produit etaient semes, et rien d'autre. Les clefs roles.read et
        // roles.write existaient au catalogue sans qu'aucune route ne les porte : ce module leur
        // donne leur emploi, et la separation d'avec users.write est tout son interet - confier
        // l'affectation a un responsable d'unite ne lui donne pas de quoi se tailler un role qui
        // contourne ses propres limites. Une entree ne pouvant porter qu'un seul onglet, il
        // fallait la sienne.
        new ModuleCatalogEntry("1.2", Groups.Socle, "Rôles & permissions",
            "Rôles personnalisés, permissions accordées et mise en service (les rôles système restent en lecture seule)",
            "P1", ModuleStatus.Disponible, PermissionCatalog.RolesRead, 51),
        // 1.5 n'existe pas dans le tableau source : c'est une entree AJOUTEE, comme 10.1 et 5.6
        // avant elle. Le domaine « Mon Espace » avait deux ecrans (validations, alertes) et
        // aucun qui reponde a « qu'attend-on de moi ? » - une entree ne pouvant porter qu'un
        // seul onglet, il fallait la sienne.
        new ModuleCatalogEntry("1.5", Groups.Socle, "Mon espace",
            "Ce qui m'est confié, mes demandes, mes pièces et mon activité — regroupés par personne",
            "P1", ModuleStatus.Disponible, PermissionCatalog.WorkspaceRead, 49),
        // 1.6, entree AJOUTEE comme 1.5 : le premier des six sous-modules planifies de « Mon
        // espace » (docs/reorganisation/14). Meme cle que 1.5, semee dans tous les profils : voir
        // ses connexions et fermer ses postes ne doit dependre d'aucun role.
        new ModuleCatalogEntry("1.6", Groups.Socle, "Ma sécurité",
            "Mes connexions, mes postes connectés et mon mot de passe",
            "P1", ModuleStatus.Disponible, PermissionCatalog.WorkspaceRead, 54),
        // 1.7, deuxieme sous-module livre : meme cle, memes raisons - choisir son ecran d'accueil
        // ou couper une nature d'alerte ne doit dependre d'aucun role.
        new ModuleCatalogEntry("1.7", Groups.Socle, "Mes préférences",
            "Écran d'accueil, unité par défaut, apparence, format des nombres et alertes",
            "P1", ModuleStatus.Disponible, PermissionCatalog.WorkspaceRead, 55),
        // 1.8, troisieme sous-module livre : meme cle. Epingler les ecrans qu'on ouvre tous les
        // jours ne doit dependre d'aucun role ; chaque favori reste garde par la cle de son ecran.
        new ModuleCatalogEntry("1.8", Groups.Socle, "Mes favoris",
            "Les écrans épinglés en tête de la barre latérale et de l'accueil, sur tous vos postes",
            "P1", ModuleStatus.Disponible, PermissionCatalog.WorkspaceRead, 56),
        // 1.9, quatrieme sous-module livre : meme cle. Se deleguer ses propres validations est un
        // geste en libre-service ; l'ecran le refuse a qui n'a aucun role de validation en propre.
        new ModuleCatalogEntry("1.9", Groups.Socle, "Mes délégations",
            "Confier ses validations pendant une absence, et celles qu'on vous confie",
            "P1", ModuleStatus.Disponible, PermissionCatalog.WorkspaceRead, 57),
        // 1.10, cinquieme sous-module livre : sa propre cle, semee dans tous les profils. Elle
        // n'ouvre que ses propres conversations, administrateur compris (decision 5).
        new ModuleCatalogEntry("1.10", Groups.Socle, "Messagerie interne",
            "Échanger entre collègues, de préférence à propos d'un dossier",
            "P1", ModuleStatus.Disponible, PermissionCatalog.MessagingUse, 58),
        // 1.11, sixieme et dernier sous-module de Mon espace : sa propre cle, semee dans tous les
        // profils. Les echeances de l'ERP qu'il montre restent bornees par les droits d'origine.
        new ModuleCatalogEntry("1.11", Groups.Socle, "Mon agenda",
            "Mes rendez-vous et les échéances qui m'attendent, au jour, à la semaine, au mois",
            "P1", ModuleStatus.Disponible, PermissionCatalog.AgendaUse, 59),
        new ModuleCatalogEntry("2", Groups.Socle, "Paramétrage global",
            "Identité de l'établissement, réglages du poste et santé du système",
            "P0", ModuleStatus.Disponible, PermissionCatalog.SettingsRead, 9),
        new ModuleCatalogEntry("3", Groups.Socle, "Unités hôtelières",
            "Référentiel des unités et des établissements",
            "P0", ModuleStatus.Disponible, PermissionCatalog.UnitsRead, 1),

        // -------------------------------------------------------------- Finance
        new ModuleCatalogEntry("4", Groups.Finance, "CA journalier (ERP)",
            "Saisie du jour, validation unité et DEC",
            "P0", ModuleStatus.Disponible, PermissionCatalog.RevenueRead, 2),
        new ModuleCatalogEntry("4.5", Groups.Finance, "Clôture journalière & Night Audit",
            "Clôture de la date métier et Night Audit",
            "P1", ModuleStatus.Disponible, PermissionCatalog.ClosingRead, 5),
        new ModuleCatalogEntry("5", Groups.Finance, "Encaissements & trésorerie",
            "Caisses, banques et ordres de paiement",
            "P1", ModuleStatus.Disponible, PermissionCatalog.TreasuryRead, 6),
        // 5.1 - sessions de caisse (P1-13) : sous-module de la tresorerie, avec son propre onglet
        // parce que le caissier qui ouvre sa caisse n'a pas la lecture de la tresorerie.
        new ModuleCatalogEntry("5.1", Groups.Finance, "Sessions de caisse",
            "Ouverture avec fond, clôture avec comptage par mode, validation et état de caisse",
            "P1", ModuleStatus.Disponible, PermissionCatalog.CashSessionRead, 60),
        new ModuleCatalogEntry("5.2", Groups.Finance, "Comptabilité SCF",
            "Plan de comptes, journaux, écritures en partie double et balance",
            "P1", ModuleStatus.Disponible, PermissionCatalog.AccountingRead, 11),
        new ModuleCatalogEntry("5.4", Groups.Finance, "Fiscalité DGI & SIFEC",
            "TVA, déclarations, liasse et lien SIFEC",
            "P2", ModuleStatus.Disponible, PermissionCatalog.FinanceFiscalRead, 31),
        // 51e entree, et la SECONDE fois que ce catalogue depasse le tableau source - meme raison
        // que le PMS front office : le module 5.2 tient deja l'onglet 11, et une entree ne peut
        // porter qu'un seul onglet. Le versement de l'exploitation vers les livres serait sinon
        // absent de la barre laterale, donc introuvable pour le comptable qui le cherche.
        new ModuleCatalogEntry("5.6", Groups.Finance, "Alimentation comptable",
            "Centralisation des ventes en écritures de brouillon",
            "P1", ModuleStatus.Disponible, PermissionCatalog.PostingRead, 44),
        new ModuleCatalogEntry("6", Groups.Finance, "Budget & prévisions",
            "Objectifs, budgets mensuels et écarts",
            "P1", ModuleStatus.Disponible, PermissionCatalog.BudgetRead, 12),
        new ModuleCatalogEntry("8", Groups.Finance, "Facturation",
            "Factures clients, avoirs et registre des ventes",
            "P1", ModuleStatus.Disponible, PermissionCatalog.InvoicesRead, 8),
        new ModuleCatalogEntry("9", Groups.Finance, "Créances & recouvrement",
            "Balance âgée, relances et risque client",
            "P1", ModuleStatus.Disponible, PermissionCatalog.ReceivablesRead, 13),
        new ModuleCatalogEntry("9.2", Groups.Finance, "Clients",
            "Fichier clients et historique commercial",
            "P1", ModuleStatus.Disponible, PermissionCatalog.CustomersRead, 7),

        // --------------------------------------------------------- Exploitation
        new ModuleCatalogEntry("10", Groups.Exploitation, "Hébergement & occupation",
            "Types de chambre, réservations, folios et taux d'occupation",
            "P1", ModuleStatus.Disponible, PermissionCatalog.LodgingRead, 15),
        // Le PMS front office complete le module 10 plutot que de le remplacer : le 10 tient le
        // parametrage du parc et la vente, celui-ci tient l'exploitation quotidienne - planning,
        // arrivees, departs, presents, previsionnel, hors service et night audit. Deux ecrans, un
        // seul moteur : tout ce qui touche a l'inventaire vient du meme calcul serveur.
        new ModuleCatalogEntry("10.1", Groups.Exploitation, "PMS front office",
            "Planning, arrivées, départs, clients présents, prévisionnel, hors service et night audit",
            "P1", ModuleStatus.Disponible, PermissionCatalog.LodgingRead, 30),
        new ModuleCatalogEntry("10.2", Groups.Exploitation, "Housekeeping & chambres",
            "Planning des équipes, inspection, minibar",
            "P2", ModuleStatus.Disponible, PermissionCatalog.HousekeepingRead, 21),
        new ModuleCatalogEntry("10.4", Groups.Exploitation, "CRM & expérience client",
            "Vue client 360°, segmentation, fidélité, campagnes et NPS",
            "P2", ModuleStatus.Disponible, PermissionCatalog.CrmRead, 23),
        // Les six fonctions annoncees au catalogue sont livrees. Le volet groupes touche le coeur
        // du PMS : un allotement est soustrait A LA FOIS de la recherche de disponibilite et du
        // garde de creation de reservation, par un calcul unique partage - les laisser diverger
        // ferait survendre l'hotel en silence.
        new ModuleCatalogEntry("10.6", Groups.Exploitation, "Groupes & MICE",
            "Salles, événements, devis, BEO, allotements et rooming lists",
            "P2", ModuleStatus.Disponible, PermissionCatalog.MiceRead, 28),
        new ModuleCatalogEntry("11", Groups.Exploitation, "Stocks & consommations",
            "Magasins, articles, mouvements valorisés au PMP et inventaires physiques",
            "P2", ModuleStatus.Disponible, PermissionCatalog.InventoryRead, 24),
        // Perimetre livre, dit tel quel : fiches techniques avec cout matiere lu du stock,
        // points de controle HACCP et releves de temperature. Le menu engineering et la
        // tracabilite complete des lots ne sont PAS developpes - la description ne les
        // annonce donc pas.
        new ModuleCatalogEntry("11.5", Groups.Exploitation, "Cuisine, production & qualité",
            "Fiches techniques, coût matière et relevés de température HACCP",
            "P2", ModuleStatus.Disponible, PermissionCatalog.KitchenRead, 26),
        // Perimetre livre, dit tel quel : plan de salle, tickets, preparation, encaissement especes
        // et carte (encaissement REEL en tresorerie), transfert sur note de chambre, sortie de
        // stock des articles suivis, et session de caisse avec cloture Z. Ce que le module ne fait
        // PAS est dit a l'ecran et dans docs/modules/pos.md : aucune ecriture comptable, aucune
        // alimentation du CA journalier, pas de remise, pas d'impression de bon ni de ticket, pas
        // de mode hors connexion, pas de TPE integre.
        new ModuleCatalogEntry("11.6", Groups.Exploitation, "Points de vente (POS)",
            "Plan de salle, tickets, encaissement, transfert au folio et caisse",
            "P2", ModuleStatus.Disponible, PermissionCatalog.PosRead, 32),
        // Perimetre livre, dit tel quel : fournisseurs, bons de commande numerotes a
        // l'approbation et receptions qui alimentent le stock. Les demandes d'achat et les
        // demandes de prix restent HORS perimetre - la description ne les annonce donc pas.
        // La facture fournisseur, elle, a desormais son module : 12.2.
        new ModuleCatalogEntry("12", Groups.Exploitation, "Achats & approvisionnements",
            "Fournisseurs, bons de commande et réceptions entrées en stock",
            "P2", ModuleStatus.Disponible, PermissionCatalog.PurchasingRead, 25),
        // LE CHAINON QUI MANQUAIT. La description dit ce que le module NE FAIT PAS - il ne paie
        // pas, et l'ecriture comptable ne vient pas de lui mais de l'alimentation comptable (5.6,
        // P1-6) - parce que « bon a payer » se confond facilement avec
        // « paye » quand on lit vite.
        new ModuleCatalogEntry("12.2", Groups.Exploitation, "Factures fournisseurs",
            "Factures reçues et rapprochement à trois voies commandé / reçu / facturé (ne règle rien ; l'écriture vient de l'alimentation comptable)",
            "P1", ModuleStatus.Disponible, PermissionCatalog.SupplierInvoiceRead, 50),
        // Le DERNIER MAILLON du domaine 12 : la commande, la reception et la facture existaient
        // depuis des mois, la MISE EN CONCURRENCE qui les precede n'existait nulle part. Le secret
        // des plis est porte par le serveur, pas par l'ecran - aucun montant n'est envoye avant
        // l'ouverture, quelle que soit la permission detenue.
        new ModuleCatalogEntry("12.5", Groups.Exploitation, "Appels d'offres",
            "Lots, plis scellés jusqu'à l'ouverture, attribution avec motif hors moins-disant (ne génère aucun bon de commande)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.TenderRead, 52),
        new ModuleCatalogEntry("13", Groups.Exploitation, "Maintenance & interventions",
            "Équipements, ordres de travail et préventif",
            "P2", ModuleStatus.Disponible, PermissionCatalog.TechnicalMaintenanceRead, 33),
        // DESCRIPTION REDUITE A CE QUI EST LIVRE, et c'est la decision la plus importante de cette
        // entree : le module ne PILOTE aucun equipement - aucun pilote de serrure, aucun protocole
        // PBX, aucun ordre d'impression, chacun supposant le protocole proprietaire d'un
        // constructeur sous licence. Il tient le registre, eprouve la joignabilite reseau et garde
        // la main courante. Un exploitant qui lirait « integrations materielles » sans cette
        // precision ne commanderait pas le logiciel de serrure dont il a besoin.
        new ModuleCatalogEntry("13.5", Groups.Exploitation, "Matériels déclarés",
            "Registre des serrures, PBX, TPE et imprimantes, essais de joignabilité et main courante (ne pilote aucun équipement)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.DeviceRead, 53),
        new ModuleCatalogEntry("14.5", Groups.Exploitation, "Tarifs & conventions",
            "Plans tarifaires, périodes de tarif et conventions clients",
            "P1", ModuleStatus.Disponible, PermissionCatalog.TariffsRead, 14),
        new ModuleCatalogEntry("18", Groups.Exploitation, "Qualité & réclamations clients",
            "Réclamations, délais de première réponse et de traitement, analyse des causes (geste commercial enregistré, pas posé sur la note)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.ComplaintRead, 46),

        // ------------------------------------------------- Juridique & commercial
        // PERIMETRE REDUIT A CE QUI MANQUAIT VRAIMENT. Les conventions clients vivent en 14.5,
        // les allotements en 10.6, les echeances en 23.6 : les redevelopper aurait fait trois
        // doublons. Le contrat FOURNISSEUR, lui, n'existait nulle part.
        new ModuleCatalogEntry("20", Groups.Juridique, "Contrats fournisseurs",
            "Contrats, échéances et préavis de dénonciation (sans facturation)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.SupplierContractRead, 42),
        // Le chainon AMONT du CRM (10.4), qui ne tient que les clients acquis : rien n'y
        // representait une affaire non encore gagnee.
        new ModuleCatalogEntry("20.2", Groups.Juridique, "Pipeline de prospection",
            "Affaires en cours, étapes, relances et motifs de perte",
            "P2", ModuleStatus.Disponible, PermissionCatalog.OpportunityRead, 43),

        // -------------------------------------------------- Ressources humaines
        new ModuleCatalogEntry("21", Groups.RessourcesHumaines, "RH & paie",
            "Collaborateurs, contrats, temps et absences, paie algérienne",
            "P2", ModuleStatus.Disponible, PermissionCatalog.HrRead, 22),
        // L'import de fichier et le rapprochement des badges sont livres ; le REPORT vers les
        // temps et absences de la paie ne l'est pas, et la description le dit. Le module
        // constitue la matiere des heures, il ne les paie pas.
        new ModuleCatalogEntry("21.2", Groups.RessourcesHumaines, "Pointeuses & badgeuses",
            "Import des pointages et rapprochement des badges (n'alimente pas la paie)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.ClockingRead, 38),

        // ------------------------------------------------------------- Contrôle
        new ModuleCatalogEntry("22", Groups.Controle, "Audit & contrôle interne",
            "Consultation des traces et piste d'audit",
            "P0", ModuleStatus.Disponible, PermissionCatalog.AuditRead, 4),
        new ModuleCatalogEntry("22.2", Groups.Controle, "Workflows & validations",
            "Circuits d'approbation par type de sujet et décisions étape par étape",
            "P1", ModuleStatus.Disponible, PermissionCatalog.ApprovalsRead, 16),
        new ModuleCatalogEntry("22.4", Groups.Controle, "Checklists de contrôle",
            "Modèles, exécution et suivi des écarts",
            "P2", ModuleStatus.Disponible, PermissionCatalog.ChecklistsRead, 34),
        // Complete les checklists (22.4) au lieu de les doubler : une checklist ne voit que ce
        // qu'elle inspecte, quand elle est jouee. Ce registre recoit aussi ce qu'un client
        // rapporte et ce qu'un collaborateur remonte - l'essentiel de ce qui se signale.
        new ModuleCatalogEntry("22.6", Groups.Controle, "Journal des anomalies",
            "Signalement, affectation, correction et clôture par un tiers",
            "P2", ModuleStatus.Disponible, PermissionCatalog.AnomalyRead, 40),
        new ModuleCatalogEntry("22.8", Groups.Controle, "Décisions & instructions",
            "Instructions de direction, diffusion et accusés de réception",
            "P2", ModuleStatus.Disponible, PermissionCatalog.InstructionRead, 37),

        // --------------------------------------------------- Conformité & légal
        // La description a PERDU « tourisme » au sens de la DECLARATION : la frequentation par
        // nationalite est rendue, le formulaire du ministere ne l'est pas. Et rien n'est transmis
        // automatiquement - ni a la police, ni au tourisme.
        new ModuleCatalogEntry("23", Groups.Conformite, "Conformité hôtelière",
            "Registre des voyageurs, taxe de séjour et fréquentation (sans transmission)",
            "P1", ModuleStatus.Disponible, PermissionCatalog.PoliceRegisterRead, 45),
        // Le module ENREGISTRE et rend compte ; il ne purge rien a l'echeance de la duree de
        // conservation et n'empeche techniquement aucun traitement apres un retrait. La
        // description le dit, parce qu'un exploitant qui croirait ses purges automatiques ne les
        // ferait pas.
        new ModuleCatalogEntry("23.2", Groups.Conformite, "Protection des données",
            "Registre des traitements et des consentements (n'exécute aucune purge)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.PrivacyRead, 39),
        // La description a PERDU « CASNOS » et « inventaire legal » : seules les immobilisations
        // et leur plan d'amortissement sont livrees. Annoncer les trois ferait chercher deux
        // ecrans qui n'existent pas (voir docs/modules/immobilisations.md).
        new ModuleCatalogEntry("23.4", Groups.Conformite, "Modules légaux",
            "Immobilisations et plan d'amortissement (hors CASNOS et inventaire légal)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.FixedAssetRead, 41),
        // « Registre » et non « veille » : aucun texte n'est collecte automatiquement, quelqu'un
        // les saisit. Le mot est dans la description parce que la confusion inverse laisserait un
        // exploitant croire sa veille assuree.
        new ModuleCatalogEntry("23.6", Groups.Conformite, "Veille juridique & réglementaire",
            "Registre des textes suivis, qualification et échéances (saisie manuelle)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.RegulatoryRead, 36),

        // ------------------------------------------------------------- Pilotage
        new ModuleCatalogEntry("24", Groups.Pilotage, "Tableaux de bord directionnels",
            "Indicateurs consolidés par période et unité",
            "P0", ModuleStatus.Disponible, PermissionCatalog.DashboardRead, 3),
        // Les deux ecrans de direction ont desormais leur onglet dedie (19 et 20).
        // Agregation pure des modules existants : aucune table, aucune migration,
        // aucune permission nouvelle - ils lisent sous la cle dashboard.read deja
        // semee, comme le tableau de bord unifie.
        new ModuleCatalogEntry("24.2", Groups.Pilotage, "Dashboard PDG",
            "Vision groupe et alertes de direction",
            "P0", ModuleStatus.Disponible, PermissionCatalog.DashboardRead, 19),
        new ModuleCatalogEntry("24.4", Groups.Pilotage, "Cockpit DEC",
            "Pilotage exploitation et contrôles quotidiens",
            "P0", ModuleStatus.Disponible, PermissionCatalog.DashboardRead, 20),
        new ModuleCatalogEntry("25", Groups.Pilotage, "Rapports automatiques",
            "Catalogue de rapports paramétrables, export CSV et journal des exécutions",
            "P1", ModuleStatus.Disponible, PermissionCatalog.ReportsRead, 17),
        new ModuleCatalogEntry("25.2", Groups.Pilotage, "Alertes & notifications",
            "Boîte d'alertes dans l'application : échéances calculées et faits signalés (aucun courriel ni SMS)",
            "P1", ModuleStatus.Disponible, PermissionCatalog.AlertRead, 48),
        new ModuleCatalogEntry("25.4", Groups.Pilotage, "Comparatif inter-unités",
            "Bibliothèque KPI, classement des unités et comparaisons N/N-1",
            "P2", ModuleStatus.Disponible, PermissionCatalog.DashboardRead, 29),

        // ------------------------------------------------------------ Spécifique
        // La description a PERDU le mot « facturation », et ce n'est pas un oubli : le referentiel
        // du port et les contrats avec leur tarif fige sont livres, aucune facture n'est emise et
        // aucun prorata n'est calcule au depart anticipe. Le dire ici plutot que de laisser un
        // exploitant le decouvrir en fin de mois (voir docs/modules/portmaster.md).
        new ModuleCatalogEntry("26", Groups.Specifique, "PortMaster",
            "Emplacements, bateaux et contrats d'amarrage (sans facturation)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.MarinaRead, 35),

        // -------------------------------------------------- Système documentaire
        new ModuleCatalogEntry("27", Groups.Documentaire, "Gestion documentaire",
            "Pièces déposées, versions, scellement et recherche dans le contenu (scellement, pas signature électronique)",
            "P2", ModuleStatus.Disponible, PermissionCatalog.DocumentRead, 47),

        // -------------------------------------------------------------- Système
        // La RESTAURATION reste volontairement hors ecran (voir IBackupService) : restaurer
        // la base de production est un acte d'administration serveur, execute selon la
        // procedure documentee. La description dit donc exactement ce que l'ecran fait.
        new ModuleCatalogEntry("28", Groups.Systeme, "Sauvegarde & restauration",
            "État des sauvegardes, déclenchement à la demande et paliers de rétention",
            "P1", ModuleStatus.Disponible, PermissionCatalog.MaintenanceRead, 18),
        // Renomme en connaissance de cause. Le titre d'origine "Synchronisation multi-postes"
        // vient de l'ancien produit Electron, ou chaque poste portait sa propre base SQLite et ou
        // une file de synchronisation avait donc un sens. Ici tous les postes ecrivent dans la
        // meme base PostgreSQL : il n'y a rien a synchroniser, et annoncer une file qui n'existe
        // pas induirait l'exploitant en erreur sur ce que le produit sait faire.
        new ModuleCatalogEntry("29", Groups.Systeme, "Registre des postes & erreurs clients",
            "Postes déclarés, dernier contact et erreurs remontées par les clients",
            "P1", ModuleStatus.Disponible, PermissionCatalog.SyncRead, 27),
        new ModuleCatalogEntry("30", Groups.Systeme, "Journalisation & traçabilité",
            "Journal d'audit, recherche et export",
            "P0", ModuleStatus.Disponible, PermissionCatalog.AuditRead, 4)
    };

    // Libelle francais affiche sur la pastille de statut.
    public static string StatusLabel(ModuleStatus status) => status switch
    {
        ModuleStatus.Disponible => "Disponible",
        ModuleStatus.ApiPrete => "API prête",
        ModuleStatus.Partiel => "Partiel",
        _ => "Planifié"
    };

    public static int CountOf(ModuleStatus status) => Entries.Count(entry => entry.Status == status);

    // Cle d'icone du groupe ; repli sur "Systeme" pour un groupe inconnu, afin
    // qu'une carte ne se retrouve jamais sans icone.
    public static string GroupIconKey(string group) =>
        IconKeys.TryGetValue(group, out var key) ? key : "Systeme";

    // Debug.Assert et non une exception : une derive de ces totaux est une erreur
    // d'edition du catalogue, connue des la compilation. La faire remonter en
    // TypeInitializationException fermerait l'application au demarrage chez le
    // client, sans message exploitable, pour un probleme purement editorial.
    // En Debug elle arrete le developpeur ; en Release l'ecran s'affiche avec
    // les compteurs reels, qui restent justes carte par carte.
    private static void EnsureCount(string label, int actual, int expected)
    {
        Debug.Assert(
            actual == expected,
            $"ModuleCatalog incoherent : {label} = {actual}, attendu {expected}.");
    }
}
