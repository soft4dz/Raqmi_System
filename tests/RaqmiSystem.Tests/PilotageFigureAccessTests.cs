using RaqmiSystem.Application.Pilotage;

namespace RaqmiSystem.Tests;

/// <summary>
/// Couverture pure du retrait des chiffres de tresorerie et de creances des deux ecrans de
/// pilotage (<see cref="PilotageFigureAccess"/>) : dashboard.read ouvre l'ecran, pas les
/// modules sources. Un chiffre retenu est null - jamais zero - et rien d'autre ne bouge.
/// </summary>
public sealed class PilotageFigureAccessTests
{
    private static GroupDashboardResponse Dashboard()
    {
        var kpis = new GroupKpiSet(1000m, 620m, 1500m, 1, 2, 3, 66.67m, 1);
        var previousKpis = new GroupKpiSet(800m, 500m, 1000m, 2, 1, 3, 33.33m, 1);

        return new GroupDashboardResponse(
            new DateOnly(2026, 4, 1),
            new DateOnly(2026, 4, 3),
            new DateOnly(2025, 4, 1),
            new DateOnly(2025, 4, 3),
            kpis,
            previousKpis,
            new GroupKpiVariations(25m, 24m, 50m, 100m),
            [
                new GroupUnitRow("H1", "Hotel 1", true, 1000m, 100m, 620m, 2, 3, 66.67m, 2, null, null, null)
            ],
            [
                new GroupAlert(GroupAlertType.UnclosedDays, "H1", "Hotel 1", 2, GroupAlertSeverity.Attention, "r1"),
                new GroupAlert(GroupAlertType.OverdueInvoices, "H1", "Hotel 1", 1, GroupAlertSeverity.Attention, "r2")
            ],
            new GroupDashboardBasis("a", "b", "c", "d", "e"));
    }

    private static DecCockpitResponse Cockpit()
    {
        return new DecCockpitResponse(
            new DateOnly(2026, 9, 1),
            new DateOnly(2026, 8, 31),
            [],
            [],
            [],
            [new DecPendingPaymentOrderItem(Guid.NewGuid(), new DateOnly(2026, 8, 28), "Fournisseur", 1200m, new DateOnly(2026, 9, 1), "BNA", 4)],
            [],
            3,
            12000m,
            2,
            1,
            1,
            1200m,
            null);
    }

    [Fact]
    public void Full_access_leaves_the_dashboard_untouched()
    {
        var dashboard = Dashboard();

        Assert.Same(dashboard, PilotageFigureAccess.Full.Apply(dashboard));
    }

    [Fact]
    public void Without_treasury_read_the_receipts_are_withheld_everywhere_and_nothing_else_moves()
    {
        var result = new PilotageFigureAccess(CanReadTreasury: false, CanReadReceivables: true).Apply(Dashboard());

        Assert.Null(result.Kpis.ConfirmedReceipts);
        Assert.Null(result.PreviousKpis.ConfirmedReceipts);
        Assert.Null(result.Variations.ReceiptsPercent);
        Assert.All(result.Units, row => Assert.Null(row.ConfirmedReceipts));

        // Le reste du tableau est intact : revenu, creances, occupation, alertes.
        Assert.Equal(1000m, result.Kpis.ValidatedRevenue);
        Assert.Equal(1500m, result.Kpis.OutstandingReceivables);
        Assert.Equal(1, result.Kpis.OutstandingInvoiceCount);
        Assert.Equal(50m, result.Variations.ReceivablesPercent);
        Assert.Equal(1000m, Assert.Single(result.Units).ValidatedRevenue);
        Assert.Equal(2, result.Alerts.Count);
    }

    [Fact]
    public void Without_receivables_read_the_outstanding_and_the_overdue_alert_are_withheld()
    {
        var result = new PilotageFigureAccess(CanReadTreasury: true, CanReadReceivables: false).Apply(Dashboard());

        Assert.Null(result.Kpis.OutstandingReceivables);
        Assert.Null(result.Kpis.OutstandingInvoiceCount);
        Assert.Null(result.PreviousKpis.OutstandingReceivables);
        Assert.Null(result.PreviousKpis.OutstandingInvoiceCount);
        Assert.Null(result.Variations.ReceivablesPercent);
        Assert.DoesNotContain(result.Alerts, alert => alert.Type == GroupAlertType.OverdueInvoices);

        Assert.Equal(620m, result.Kpis.ConfirmedReceipts);
        Assert.Equal(24m, result.Variations.ReceiptsPercent);
        Assert.Equal(620m, Assert.Single(result.Units).ConfirmedReceipts);
        Assert.Single(result.Alerts, alert => alert.Type == GroupAlertType.UnclosedDays);
    }

    [Fact]
    public void Without_treasury_read_the_cockpit_payment_order_queue_is_withheld()
    {
        var result = new PilotageFigureAccess(CanReadTreasury: false, CanReadReceivables: true).Apply(Cockpit());

        Assert.Empty(result.PendingPaymentOrders);
        Assert.Null(result.PendingPaymentOrderCount);
        Assert.Null(result.PendingPaymentOrderAmount);

        // Les files de la DEC qui ne sont pas de la tresorerie restent servies.
        Assert.Equal(3, result.PendingValidationCount);
        Assert.Equal(12000m, result.PendingValidationAmount);
        Assert.Equal(2, result.ClosingBacklogDayCount);
        Assert.Equal(1, result.RejectedCount);
    }

    [Fact]
    public void With_treasury_read_the_cockpit_is_untouched()
    {
        var cockpit = Cockpit();

        Assert.Same(cockpit, new PilotageFigureAccess(CanReadTreasury: true, CanReadReceivables: false).Apply(cockpit));
    }
}
