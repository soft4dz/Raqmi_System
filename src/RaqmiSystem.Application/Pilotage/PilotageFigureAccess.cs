namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Ce que l'appelant a le droit de lire, au-dela de dashboard.read, parmi les chiffres que les
/// deux ecrans de pilotage AGREGENT depuis d'autres modules.
///
/// LE PRINCIPE (le meme que KpiAccessContext) : dashboard.read ouvre l'ecran, il n'ouvre pas
/// les modules sources. Un profil sans lecture de la tresorerie ne voit ni les encaissements
/// confirmes ni la file des ordres de paiement ; un profil sans lecture des creances ne voit ni
/// l'encours clients ni l'alerte des factures impayees de plus de 60 jours. Sinon le tableau de
/// bord serait un chemin detourne vers des donnees que la route du module refuserait.
///
/// Les chiffres retenus sont mis a null (jamais a zero : zero est une valeur, et elle serait
/// fausse) ; une liste retenue est vide et son compteur null. Le retrait est fait APRES le
/// calcul, en code pur : les calculateurs restent inchanges et testables sans profil.
/// </summary>
public sealed record PilotageFigureAccess(
    bool CanReadTreasury,
    bool CanReadReceivables,
    bool CanReadAccounting = true,
    bool CanReadHumanResources = true,
    bool CanReadInventory = true,
    bool CanReadCrm = true,
    bool CanReadBudget = true,
    bool CanReadApprovals = true)
{
    private const string WithheldReason =
        "Non communiqué : ce chiffre exige le droit de lecture du module source ({0}).";

    /// <summary>Acces complet - pour les appels internes et les tests.</summary>
    public static PilotageFigureAccess Full { get; } = new(true, true);

    /// <summary>Le profil lit-il le module source de cet indicateur ?</summary>
    public bool CanRead(GroupFigureSource source)
    {
        return source switch
        {
            GroupFigureSource.Treasury => CanReadTreasury,
            GroupFigureSource.Receivables => CanReadReceivables,
            GroupFigureSource.Accounting => CanReadAccounting,
            GroupFigureSource.HumanResources => CanReadHumanResources,
            GroupFigureSource.Inventory => CanReadInventory,
            GroupFigureSource.Crm => CanReadCrm,
            _ => true
        };
    }

    /// <summary>
    /// Retire du tableau du PDG ce que le profil ne lit pas : chaque indicateur d'un module source
    /// non lisible est retenu (valeur, N-1, budget et notes a null, la raison dite) ; une section
    /// dont tout est retenu est marquee retenue et l'ecran la masque ; la colonne encaissements
    /// des unites tombe sans tresorerie ; les alertes de creances (factures de plus de 60 jours,
    /// DSO) et de tresorerie (sorties engagees) disparaissent sans le droit correspondant.
    /// </summary>
    public GroupOverviewResponse Apply(GroupOverviewResponse dashboard)
    {
        ArgumentNullException.ThrowIfNull(dashboard);

        var sections = dashboard.Sections
            .Select(section =>
            {
                var indicators = section.Indicators
                    .Select(indicator => CanRead(indicator.Source) ? indicator : Withhold(indicator))
                    .ToArray();

                return section with
                {
                    Indicators = indicators,
                    Withheld = indicators.Length > 0 && indicators.All(indicator => indicator.Withheld)
                };
            })
            .ToArray();

        return dashboard with
        {
            Sections = sections,
            Units = CanReadTreasury
                ? dashboard.Units
                : dashboard.Units.Select(row => row with { ConfirmedReceipts = null, CollectionRatePercent = null }).ToArray(),
            Alerts = dashboard.Alerts
                .Where(alert => alert.Type switch
                {
                    GroupOverviewAlertType.OverdueInvoices or GroupOverviewAlertType.DsoAboveThreshold => CanReadReceivables,
                    GroupOverviewAlertType.CommittedOutflowAboveInflow or GroupOverviewAlertType.CollectionGap => CanReadTreasury,
                    _ => true
                })
                .ToArray()
        };
    }

    private static GroupIndicator Withhold(GroupIndicator indicator)
    {
        var module = indicator.Source switch
        {
            GroupFigureSource.Treasury => "trésorerie",
            GroupFigureSource.Receivables => "créances",
            GroupFigureSource.Accounting => "comptabilité",
            GroupFigureSource.HumanResources => "ressources humaines",
            GroupFigureSource.Inventory => "stocks",
            GroupFigureSource.Crm => "CRM",
            _ => "exploitation"
        };

        return indicator with
        {
            Value = null,
            Quality = Domain.Kpi.KpiQuality.NotApplicable,
            Notes = [string.Format(System.Globalization.CultureInfo.InvariantCulture, WithheldReason, module)],
            PreviousYearValue = null,
            PreviousYearVariancePercent = null,
            BudgetTarget = null,
            BudgetAchievementPercent = null,
            SharePercent = null,
            Withheld = true
        };
    }

    /// <summary>
    /// Retire du cockpit du PDG ce que le profil ne lit pas :
    /// - GOPPAR sans lecture de la comptabilite, jours de tresorerie sans lecture de la tresorerie
    ///   ET de la comptabilite (le solde vient des comptes financiers) : valeur, cible, N-1 et
    ///   ecarts a null, la carte reste affichee « — » avec la raison ;
    /// - le DSO (ligne de la tresorerie, colonne Cash de la carte, fait marquant des creances) sans
    ///   lecture des creances ;
    /// - les decisions des ordres de paiement sans tresorerie, des budgets sans budget, des
    ///   demandes de validation sans le module des validations.
    /// </summary>
    public GroupCockpitResponse Apply(GroupCockpitResponse cockpit)
    {
        ArgumentNullException.ThrowIfNull(cockpit);

        var headlines = cockpit.Headlines
            .Select(headline => headline.Code switch
            {
                CockpitHeadlineCodes.GopPar when !CanReadAccounting => Withhold(headline, "comptabilité"),
                CockpitHeadlineCodes.CashDays when !CanReadTreasury => Withhold(headline, "trésorerie"),
                CockpitHeadlineCodes.CashDays when !CanReadAccounting => Withhold(headline, "comptabilité"),
                CockpitHeadlineCodes.CashDays when !CanReadReceivables => headline with { DsoDays = null },
                _ => headline
            })
            .ToArray();

        var heatmap = CanReadReceivables
            ? cockpit.Heatmap
            : cockpit.Heatmap
                .Select(row => row with
                {
                    Cash = new CockpitHeatCell(
                        "—",
                        null,
                        CockpitTone.Neutral,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture, WithheldReason, "créances"))
                })
                .ToArray();

        return cockpit with
        {
            Headlines = headlines,
            Heatmap = heatmap,
            Highlights = cockpit.Highlights.Where(highlight => CanRead(highlight.Source)).ToArray(),
            Decisions = cockpit.Decisions
                .Where(decision => decision.Kind switch
                {
                    CockpitDecisionKinds.PaymentOrders => CanReadTreasury,
                    CockpitDecisionKinds.BudgetPlans => CanReadBudget,
                    CockpitDecisionKinds.Approvals => CanReadApprovals,
                    _ => true
                })
                .ToArray()
        };
    }

    private static CockpitHeadline Withhold(CockpitHeadline headline, string module)
    {
        return headline with
        {
            Value = null,
            Target = null,
            PreviousYearValue = null,
            TargetGapPercent = null,
            PreviousYearChangePercent = null,
            ScaleMax = 0m,
            Tone = CockpitTone.Neutral,
            Notes = [string.Format(System.Globalization.CultureInfo.InvariantCulture, WithheldReason, module)],
            MarginPercent = null,
            OccupancyRatePercent = null,
            Adr = null,
            DsoDays = null,
            Withheld = true
        };
    }

    /// <summary>Retire du dashboard PDG les chiffres des modules que l'appelant ne lit pas.</summary>
    public GroupDashboardResponse Apply(GroupDashboardResponse dashboard)
    {
        ArgumentNullException.ThrowIfNull(dashboard);

        if (CanReadTreasury && CanReadReceivables)
        {
            return dashboard;
        }

        return dashboard with
        {
            Kpis = Apply(dashboard.Kpis),
            PreviousKpis = Apply(dashboard.PreviousKpis),
            Variations = dashboard.Variations with
            {
                ReceiptsPercent = CanReadTreasury ? dashboard.Variations.ReceiptsPercent : null,
                ReceivablesPercent = CanReadReceivables ? dashboard.Variations.ReceivablesPercent : null
            },
            Units = CanReadTreasury
                ? dashboard.Units
                : dashboard.Units.Select(row => row with { ConfirmedReceipts = null }).ToArray(),
            Alerts = CanReadReceivables
                ? dashboard.Alerts
                : dashboard.Alerts.Where(alert => alert.Type != GroupAlertType.OverdueInvoices).ToArray()
        };
    }

    /// <summary>Retire du cockpit DEC la file des ordres de paiement si la tresorerie n'est pas lisible.</summary>
    public DecCockpitResponse Apply(DecCockpitResponse cockpit)
    {
        ArgumentNullException.ThrowIfNull(cockpit);

        if (CanReadTreasury)
        {
            return cockpit;
        }

        return cockpit with
        {
            PendingPaymentOrders = Array.Empty<DecPendingPaymentOrderItem>(),
            PendingPaymentOrderCount = null,
            PendingPaymentOrderAmount = null
        };
    }

    /// <summary>
    /// Retire du tableau directionnel la tuile Encaissements sans lecture de la tresorerie et la
    /// tuile DSO sans lecture des creances : valeurs, comparaisons et notes a null, la tuile reste
    /// affichee « — » avec la mention du droit manquant.
    /// </summary>
    public DirectionalDashboardResponse Apply(DirectionalDashboardResponse dashboard)
    {
        ArgumentNullException.ThrowIfNull(dashboard);

        if (CanReadTreasury && CanReadReceivables)
        {
            return dashboard;
        }

        return dashboard with
        {
            Tiles = dashboard.Tiles
                .Select(tile => tile.Code switch
                {
                    DirectionalTileCodes.CashIn when !CanReadTreasury => Withhold(tile),
                    DirectionalTileCodes.Dso when !CanReadReceivables => Withhold(tile),
                    _ => tile
                })
                .ToArray(),

            // Le taux d'encaissement et l'alerte d'ecart lisent les encaissements : tresorerie.
            CollectionRate = CanReadTreasury ? dashboard.CollectionRate : dashboard.CollectionRate?.Withhold(TreasuryWithheld),
            Units = CanReadTreasury
                ? dashboard.Units
                : dashboard.Units.Select(row => row with { ConfirmedReceipts = null, CollectionRatePercent = null }).ToArray(),
            Alerts = CanReadTreasury
                ? dashboard.Alerts
                : dashboard.Alerts.Where(alert => alert.Type != DirectionalAlertType.CollectionGap).ToArray()
        };
    }

    /// <summary>
    /// Retire de la matrice jour x unite les encaissements sans lecture de la tresorerie : les
    /// cellules d'encaissement passent a null et la matrice le dit (l'export omet les colonnes).
    /// </summary>
    public DailyMatrixResponse Apply(DailyMatrixResponse matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        if (CanReadTreasury)
        {
            return matrix;
        }

        static DailyMatrixCell Strip(DailyMatrixCell cell) => cell with { Receipts = null };

        return matrix with
        {
            ReceiptsWithheld = true,
            Rows = matrix.Rows
                .Select(row => row with { Cells = row.Cells.Select(Strip).ToArray(), ReceiptsTotal = null })
                .ToArray(),
            Totals = matrix.Totals with { Cells = matrix.Totals.Cells.Select(Strip).ToArray(), ReceiptsTotal = null }
        };
    }

    private static readonly string TreasuryWithheld =
        string.Format(System.Globalization.CultureInfo.InvariantCulture, WithheldReason, "trésorerie");

    private static DirectionalTile Withhold(DirectionalTile tile)
    {
        return tile with
        {
            Value = null,
            Quality = Domain.Kpi.KpiQuality.NotApplicable,
            Notes = [],
            ComparisonValue = null,
            ComparisonVariancePercent = null,
            PreviousYearValue = null,
            PreviousYearVariancePercent = null,
            Withheld = true
        };
    }

    private GroupKpiSet Apply(GroupKpiSet kpis)
    {
        return kpis with
        {
            ConfirmedReceipts = CanReadTreasury ? kpis.ConfirmedReceipts : null,
            OutstandingReceivables = CanReadReceivables ? kpis.OutstandingReceivables : null,
            OutstandingInvoiceCount = CanReadReceivables ? kpis.OutstandingInvoiceCount : null
        };
    }
}
