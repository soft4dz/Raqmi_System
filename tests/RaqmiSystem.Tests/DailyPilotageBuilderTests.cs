using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Pilotage;

namespace RaqmiSystem.Tests;

/// <summary>
/// Les deux documents quotidiens portes de Hotel Metrics, sans base : la matrice jour x unite
/// (cases vides a null jamais a zero, totaux, perimetre, retenue des encaissements) et le rapport
/// J-1 (compose des trois lectures du tableau directionnel, une seule page).
/// </summary>
public sealed class DailyPilotageBuilderTests
{
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 3);

    // ------------------------------------------------------------------ Matrice

    [Fact]
    public void Matrix_has_one_row_per_day_cells_per_unit_and_totals_that_skip_empty_cells()
    {
        var matrix = BuildMatrix();

        Assert.Equal(3, matrix.Rows.Count);
        Assert.Equal(["H1", "H2"], matrix.Units.Select(unit => unit.Code));

        var first = matrix.Rows.First();
        Assert.Equal(From, first.Date);
        Assert.Equal(1500m, first.Cells[0].Revenue);
        Assert.Equal(700m, first.Cells[0].Receipts);
        Assert.Null(first.Cells[1].Revenue);
        Assert.Equal(1500m, first.RevenueTotal);

        // Le 2 : aucune recette nulle part -> total null, jamais zero.
        var empty = matrix.Rows.ElementAt(1);
        Assert.All(empty.Cells, cell => Assert.Null(cell.Revenue));
        Assert.Null(empty.RevenueTotal);
        Assert.Null(empty.ReceiptsTotal);

        Assert.Equal(1500m, matrix.Totals.Cells[0].Revenue);
        Assert.Equal(400m, matrix.Totals.Cells[1].Revenue);
        Assert.Equal(1900m, matrix.Totals.RevenueTotal);
        Assert.Equal(900m, matrix.Totals.ReceiptsTotal);
        Assert.Null(matrix.Totals.Date);
    }

    [Fact]
    public void Matrix_ignores_facts_outside_the_units_or_the_window()
    {
        var matrix = DailyMatrixBuilder.Build(
            From,
            To,
            null,
            false,
            [new DailyMatrixUnit("H1", "Unité H1", true)],
            [new DailyMatrixFact("H1", From, 10m), new DailyMatrixFact("HX", From, 99999m), new DailyMatrixFact("H1", To.AddDays(1), 99999m)],
            []);

        Assert.Equal(10m, matrix.Totals.RevenueTotal);
        Assert.Null(matrix.Totals.ReceiptsTotal);
    }

    [Fact]
    public void Matrix_period_defaults_to_the_month_of_yesterday_and_is_bounded_to_366_days()
    {
        Assert.Equal(new DirectionalWindow(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), DailyMatrixWindows.Default(new DateOnly(2026, 12, 1)));
        Assert.Equal(new DirectionalWindow(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10)), DailyMatrixWindows.Default(new DateOnly(2026, 12, 11)));
        Assert.Null(DailyMatrixWindows.Validate(new DateOnly(2024, 1, 1), new DateOnly(2024, 12, 31)));
        Assert.NotNull(DailyMatrixWindows.Validate(new DateOnly(2024, 1, 1), new DateOnly(2025, 1, 1)));
        Assert.NotNull(DailyMatrixWindows.Validate(To, From));
    }

    [Fact]
    public void Receipts_are_stripped_from_the_matrix_without_treasury_read()
    {
        var matrix = new PilotageFigureAccess(CanReadTreasury: false, CanReadReceivables: true).Apply(BuildMatrix());

        Assert.True(matrix.ReceiptsWithheld);
        Assert.All(matrix.Rows, row => Assert.All(row.Cells, cell => Assert.Null(cell.Receipts)));
        Assert.Null(matrix.Totals.ReceiptsTotal);
        Assert.Equal(1900m, matrix.Totals.RevenueTotal);
    }

    [Fact]
    public void Matrix_exports_render_an_xlsx_workbook_and_a_pdf()
    {
        var exporter = new DailyPilotageExporter();
        var matrix = BuildMatrix();

        var xlsx = exporter.ExportMatrix(matrix, DirectionalExportFormat.Xlsx, DateTimeOffset.UtcNow);
        Assert.Equal("matrice-jour-unite-2026-12-01-2026-12-03.xlsx", xlsx.FileName);
        var xml = XlsxText(xlsx.Content);
        Assert.Contains("CA validé", xml);
        Assert.Contains("Encaissements", xml);
        Assert.Contains("TOTAL", xml);
        Assert.Contains("—", xml);

        var withheld = exporter.ExportMatrix(new PilotageFigureAccess(false, true).Apply(matrix), DirectionalExportFormat.Xlsx, DateTimeOffset.UtcNow);
        Assert.DoesNotContain(">Encaissements<", XlsxText(withheld.Content));

        var pdf = exporter.ExportMatrix(matrix, DirectionalExportFormat.Pdf, DateTimeOffset.UtcNow);
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf.Content);
        var text = string.Concat(document.GetPages().Select(page => page.Text));
        Assert.Contains("Matrice", text);
        Assert.Contains("TOTAL", text);
    }

    // ------------------------------------------------------------------ Rapport J-1

    [Fact]
    public void Daily_report_composes_day_month_and_year_readings_on_one_page()
    {
        var recent = KpiFactSet.Empty with
        {
            Units = [new KpiUnitFact("H1", "Unité H1", true)],
            Revenues =
            [
                new KpiRevenueFact("H1", new DateOnly(2026, 12, 1), 1000m, 0m, 0m, 0m, DailyRevenueStatus.Validated),
                new KpiRevenueFact("H1", new DateOnly(2026, 12, 9), 500m, 0m, 0m, 0m, DailyRevenueStatus.Validated)
            ],
            Receipts = [new KpiReceiptFact("H1", new DateOnly(2026, 12, 9), 250m, ReceiptStatus.Confirmed)],
            BudgetTargets = [new KpiBudgetTargetFact("H1", 2026, 12, 3100m)]
        };

        var date = new DateOnly(2026, 12, 9);
        DirectionalDashboardResponse Read(DirectionalPeriod period) => new DirectionalDashboardCalculator().Calculate(
            date,
            period,
            new DateOnly(2026, 12, 10),
            null,
            new DirectionalDashboardFacts([new DirectionalUnitInfo("H1", "Unité H1", true)], recent, KpiFactSet.Empty,
                [new DirectionalEntryFact("H1", date, 500m, DailyRevenueStatus.Validated)], [], []));

        var report = DailyReportBuilder.Build(Read(DirectionalPeriod.Day), Read(DirectionalPeriod.MonthToDate), Read(DirectionalPeriod.YearToDate));

        Assert.Equal(date, report.Date);
        Assert.Equal(500m, report.DayFigures.Single(figure => figure.Code == DirectionalTileCodes.Revenue).Value);
        Assert.Equal(50m, report.DayFigures.Single(figure => figure.Code == DailyReportBuilder.CollectionRateCode).Value);

        // Mois a date : 1 500 realises contre 3 100 x 9 / 31 = 900 -> 166,67 %.
        var month = report.Cumulative.First();
        Assert.Equal(1500m, month.Revenue);
        Assert.Equal(900m, month.BudgetToDate);
        Assert.Equal(166.67m, month.AchievementPercent);

        var unit = Assert.Single(report.Units);
        Assert.Equal(DirectionalEntryState.Validated, unit.EntryState);
        Assert.Equal(500m, unit.DayRevenue);
        Assert.Equal(1500m, unit.MonthRevenue);
        Assert.Equal(166.67m, unit.MonthAchievementPercent);
        Assert.Equal(250m, unit.MonthReceipts);

        var file = new DailyPilotageExporter().RenderDailyReport(report, DateTimeOffset.UtcNow);
        Assert.Equal("rapport-quotidien-2026-12-09.pdf", file.FileName);
        using var document = UglyToad.PdfPig.PdfDocument.Open(file.Content);
        Assert.Equal(1, document.NumberOfPages);
        Assert.Contains("des performances", document.GetPage(1).Text); // ligature « ti » illisible par PdfPig

        // Sans tresorerie : encaissements et taux retenus partout.
        var access = new PilotageFigureAccess(false, true);
        var withheld = DailyReportBuilder.Build(
            access.Apply(Read(DirectionalPeriod.Day)),
            access.Apply(Read(DirectionalPeriod.MonthToDate)),
            access.Apply(Read(DirectionalPeriod.YearToDate)));
        Assert.True(withheld.ReceiptsWithheld);
        Assert.Null(withheld.DayFigures.Single(figure => figure.Code == DailyReportBuilder.CollectionRateCode).Value);
        Assert.Null(Assert.Single(withheld.Units).MonthReceipts);
        Assert.All(withheld.Cumulative, cumul => Assert.Null(cumul.Receipts));
    }

    [Fact]
    public void Daily_report_stays_on_one_page_with_many_units_and_alerts()
    {
        var units = Enumerable.Range(1, 40)
            .Select(index => new DailyReportUnitRow($"U{index:00}", "Unité très longue numéro " + index, true, DirectionalEntryState.Missing, null, 1000m * index, null, null, 10m, 1m))
            .ToArray();
        var alerts = Enumerable.Range(1, 30)
            .Select(index => new DirectionalAlert(DirectionalAlertType.MissingEntry, $"U{index:00}", "Unité " + index, "Aucune recette saisie pour la journée.", null, null))
            .ToArray();
        var report = new DailyReportResponse(new DateOnly(2026, 12, 9), null, 40, false, [], [], units, alerts);

        var file = new DailyPilotageExporter().RenderDailyReport(report, DateTimeOffset.UtcNow);

        using var document = UglyToad.PdfPig.PdfDocument.Open(file.Content);
        Assert.Equal(1, document.NumberOfPages);
        Assert.Contains("autre(s) unité(s)", document.GetPage(1).Text);
    }

    // ------------------------------------------------------------------ Aides

    private static DailyMatrixResponse BuildMatrix()
    {
        return DailyMatrixBuilder.Build(
            From,
            To,
            null,
            true,
            [new DailyMatrixUnit("H1", "Unité H1", true), new DailyMatrixUnit("H2", "Unité H2", true)],
            [new DailyMatrixFact("H1", From, 1000m), new DailyMatrixFact("H1", From, 500m), new DailyMatrixFact("H2", To, 400m)],
            [new DailyMatrixFact("H1", From, 700m), new DailyMatrixFact("H2", To, 200m)]);
    }

    private static string XlsxText(byte[] content)
    {
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(content));
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        return reader.ReadToEnd();
    }
}
