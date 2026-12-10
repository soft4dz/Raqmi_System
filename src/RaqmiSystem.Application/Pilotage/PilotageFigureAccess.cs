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
public sealed record PilotageFigureAccess(bool CanReadTreasury, bool CanReadReceivables)
{
    /// <summary>Acces complet - pour les appels internes et les tests.</summary>
    public static PilotageFigureAccess Full { get; } = new(true, true);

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
                .ToArray()
        };
    }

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
