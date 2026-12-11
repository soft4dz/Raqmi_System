using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le grain de lecture du cockpit du PDG : le mois, le trimestre ou l'annee civils qui contiennent
/// la date de reference, lus « a date » (arretes a la veille) quand ils sont en cours.
/// </summary>
public enum CockpitPeriodKind
{
    Month = 1,

    Quarter = 2,

    Year = 3
}

/// <summary>
/// La teinte d'un chiffre du cockpit : neutre (rien a juger, ou donnee absente), bon (vert),
/// a surveiller (ambre) ou mauvais (rouge). Les seuils qui la decident sont ceux de
/// <see cref="GroupCockpitCalculator"/>, documentes dans <c>docs/modules/pilotage.md</c>.
/// </summary>
public enum CockpitTone
{
    Neutral = 0,

    Good = 1,

    Watch = 2,

    Bad = 3
}

/// <summary>Gravite d'un fait marquant : elle decide de son rang (les plus graves d'abord).</summary>
public enum CockpitSeverity
{
    Info = 1,

    Attention = 2,

    Critical = 3
}

/// <summary>
/// Le cockpit du PDG (module 24.2, route <c>pilotage/group-dashboard/v2/cockpit</c>) : le haut de
/// l'ecran de direction. Quatre chiffres-cles en barres de comparaison (realise, budget a date,
/// N-1), l'atterrissage de la periode, la carte des unites face au budget, les faits marquants
/// (regles deterministes, sans IA), les decisions qui attendent le PDG et le mix segments /
/// canaux.
///
/// La periode est arretee a la veille (jour metier d'Alger) tant qu'elle est en cours ; N-1 est la
/// meme fenetre un an plus tot. Toute valeur absente est null - jamais zero - et sa raison voyage
/// dans les notes. Les chiffres d'un module que le profil ne lit pas sont retenus par
/// <see cref="PilotageFigureAccess"/>.
/// </summary>
public sealed record GroupCockpitResponse(
    CockpitPeriodKind Period,
    DateOnly From,
    DateOnly To,
    DateOnly AnalysisTo,
    bool InProgress,
    DateOnly PreviousYearFrom,
    DateOnly PreviousYearTo,
    string? HotelUnitCode,
    bool IsGroupWide,
    int UnitCount,
    IReadOnlyCollection<CockpitHeadline> Headlines,
    CockpitLanding Landing,
    IReadOnlyCollection<CockpitHeatRow> Heatmap,
    IReadOnlyCollection<CockpitHighlight> Highlights,
    IReadOnlyCollection<CockpitDecision> Decisions,
    CockpitMix Mix);

/// <summary>Codes stables des quatre chiffres-cles, dans leur ordre d'affichage.</summary>
public static class CockpitHeadlineCodes
{
    public const string Revenue = KpiCodes.RevenueTotal;

    public const string GopPar = KpiCodes.GopPar;

    public const string RevPar = KpiCodes.RevPar;

    public const string CashDays = "CASH_DAYS";
}

/// <summary>
/// Un chiffre-cle et sa barre de comparaison : la valeur realisee (barre pleine), la cible (trait
/// noir : budget a date, objectif GOPPAR de la bibliotheque KPI, seuil de jours de tresorerie) et
/// N-1 (trait gris), sur une echelle commune <see cref="ScaleMax"/> = max(realise, cible, N-1)
/// x 1,15 pour que les traits restent dans la barre. Les champs complementaires portent la ligne
/// du bas : marge GOP, occupation et ADR, DSO.
/// </summary>
public sealed record CockpitHeadline(
    string Code,
    string Label,
    KpiUnit Unit,
    GroupFigureSource Source,
    decimal? Value,
    decimal? Target,
    string TargetLabel,
    decimal? PreviousYearValue,
    decimal? TargetGapPercent,
    decimal? PreviousYearChangePercent,
    decimal ScaleMax,
    CockpitTone Tone,
    IReadOnlyCollection<string> Notes,
    decimal? MarginPercent = null,
    decimal? OccupancyRatePercent = null,
    decimal? Adr = null,
    decimal? DsoDays = null,
    bool Withheld = false);

/// <summary>
/// L'atterrissage de la periode : le realise (CA valide jusqu'a la veille), le deja reserve
/// (hebergement seul : nuits restantes des reservations fermes, aux tarifs figes), le reste a
/// capter (rythme des 28 derniers jours sur les jours restants, moins le deja reserve), le budget
/// de la periode entiere, l'atterrissage probable et son ecart au budget, et le rythme de
/// reservation compare a N-1 a la meme date.
/// </summary>
public sealed record CockpitLanding(
    decimal? Realised,
    decimal? OnTheBooks,
    decimal? ToCapture,
    decimal? Budget,
    decimal? Landing,
    decimal? LandingGapPercent,
    decimal? PacePercent,
    decimal? PreviousYearOnTheBooks,
    int OnTheBooksRoomNights,
    int RemainingDays,
    decimal? RunRateDailyRevenue,
    int PreviousYear,
    IReadOnlyCollection<string> Notes);

/// <summary>Une ligne de la carte des unites : cinq cases (CA, RevPAR, GOP, Cash, Saisie).</summary>
public sealed record CockpitHeatRow(
    string HotelUnitCode,
    string HotelUnitName,
    CockpitHeatCell Revenue,
    CockpitHeatCell RevPar,
    CockpitHeatCell Gop,
    CockpitHeatCell Cash,
    CockpitHeatCell Entry);

/// <summary>
/// Une case de la carte : le texte affiche (« +4 % », « 58 j », « ok »), la valeur brute, la teinte
/// et l'explication en info-bulle (dont la raison d'un « — »).
/// </summary>
public sealed record CockpitHeatCell(string Text, decimal? Value, CockpitTone Tone, string Tooltip);

/// <summary>Codes stables des regles de faits marquants.</summary>
public static class CockpitHighlightRules
{
    public const string UnitBudgetGap = "UNIT_BUDGET_GAP";

    public const string OtaShift = "OTA_SHIFT";

    public const string Receivables = "RECEIVABLES_OVER_90";

    public const string Pace = "PACE";

    public const string LandingRisk = "LANDING_RISK";
}

/// <summary>Un fait marquant : une phrase qui nomme l'unite et les chiffres, et sa gravite.</summary>
public sealed record CockpitHighlight(
    string Rule,
    CockpitSeverity Severity,
    GroupFigureSource Source,
    string? HotelUnitCode,
    string Text);

/// <summary>Codes stables des decisions et des modules ou elles se prennent.</summary>
public static class CockpitDecisionKinds
{
    public const string PaymentOrders = "PAYMENT_ORDERS";

    public const string Approvals = "APPROVALS";

    public const string BudgetPlans = "BUDGET_PLANS";

    public const string UnclosedDays = "UNCLOSED_DAYS";

    public const string PendingRevenues = "PENDING_REVENUES";
}

/// <summary>Le module ou se prend une decision (le poste client en deduit l'onglet a ouvrir).</summary>
public static class CockpitTargetModules
{
    public const string Treasury = "TREASURY";

    public const string Approvals = "APPROVALS";

    public const string Budget = "BUDGET";

    public const string Closing = "CLOSING";

    public const string Revenue = "REVENUE";
}

/// <summary>
/// Une decision en attente du PDG : un libelle court, le nombre d'elements, le montant quand il a
/// un sens, l'unite concernee, le libelle du bouton et le module ou agir.
/// </summary>
public sealed record CockpitDecision(
    string Kind,
    string Label,
    int Count,
    decimal? Amount,
    string? HotelUnitCode,
    string ActionLabel,
    string TargetModule);

/// <summary>
/// Le mix des nuitees realisees de la fenetre d'analyse par segment de marche et par canal : nuits,
/// CA hebergement (tarifs figes), parts et evolution en points contre N-1 ; la part OTA est
/// signalee.
/// </summary>
public sealed record CockpitMix(
    IReadOnlyCollection<CockpitMixRow> Segments,
    IReadOnlyCollection<CockpitMixRow> Channels,
    int RoomNights,
    int PreviousYearRoomNights,
    decimal? OtaSharePercent,
    decimal? PreviousYearOtaSharePercent,
    decimal? OtaShareChangePoints,
    IReadOnlyCollection<string> Notes);

public sealed record CockpitMixRow(
    string Code,
    string Label,
    int RoomNights,
    decimal RoomRevenue,
    decimal? SharePercent,
    decimal? RevenueSharePercent,
    decimal? PreviousYearSharePercent,
    decimal? ShareChangePoints,
    bool IsOta);

/// <summary>La note du comite (PDF d'une page) du cockpit.</summary>
public sealed record GroupCockpitNoteFile(string FileName, string ContentType, byte[] Content);
