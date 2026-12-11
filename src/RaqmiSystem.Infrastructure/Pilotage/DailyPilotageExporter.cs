using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Infrastructure.Documents;

namespace RaqmiSystem.Infrastructure.Pilotage;

/// <summary>
/// Les deux documents quotidiens du pilotage, portes de Hotel Metrics avec les regles de Raqmi :
/// - la MATRICE JOUR x UNITE (Excel ou PDF) : CA valide et encaissements confirmes de chaque
///   unite, jour par jour, colonnes et ligne de total, « — » pour un jour vide (legende) ;
/// - le RAPPORT QUOTIDIEN J-1 : une page A4 paysage, toujours (contenu mis a l'echelle, listes
///   bornees et comptees).
/// Les modeles recus sont DEJA calcules et DEJA filtres par droits et par perimetre : ce rendu
/// n'ajoute ni ne recalcule aucun chiffre. Excel par <see cref="SimpleXlsxWriter"/>, PDF par
/// QuestPDF (licence Community declaree par <see cref="QuestPdfInvoiceRenderer.ConfigureEngine"/>).
/// </summary>
public sealed class DailyPilotageExporter : IDailyPilotageExporter
{
    /// <summary>Rapport J-1 : au plus tant de lignes d'unites (les suivantes sont comptees).</summary>
    public const int MaxReportUnitRows = 18;

    /// <summary>Rapport J-1 : au plus tant d'alertes (les suivantes sont comptees).</summary>
    public const int MaxReportAlerts = 8;

    public const string MatrixLegend =
        "« — » : aucune recette validée (ou aucun encaissement confirmé) ce jour-là pour cette unité — ce n'est pas un zéro. "
        + "CA validé = recettes journalières au statut « Validée » ; Encaissements = encaissements au statut « Confirmé ».";

    public const string ReceiptsWithheldNote =
        "Encaissements non communiqués : ils exigent le droit de lecture de la trésorerie.";

    private const string Primary = "#073B78";
    private const string Muted = "#5B6472";
    private const string Rule = "#D5DAE1";
    private const string Zebra = "#F5F7FA";
    private const string White = "#FFFFFF";
    private const string Good = "#1E7A3E";
    private const string Bad = "#B3261E";

    private static readonly NumberFormatInfo French = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberGroupSizes = [3],
        NumberDecimalDigits = 2,
        NegativeSign = "-"
    };

    private static readonly CultureInfo FrenchCulture = CultureInfo.GetCultureInfo("fr-FR");

    public DailyPilotageExporter()
    {
        QuestPdfInvoiceRenderer.ConfigureEngine();
    }

    // ================================================================== Matrice

    public DirectionalExportFile ExportMatrix(DailyMatrixResponse matrix, DirectionalExportFormat format, DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        var baseName = string.Format(
            CultureInfo.InvariantCulture,
            "matrice-jour-unite-{0:yyyy-MM-dd}-{1:yyyy-MM-dd}{2}",
            matrix.From.ToDateTime(TimeOnly.MinValue),
            matrix.To.ToDateTime(TimeOnly.MinValue),
            matrix.HotelUnitCode is null ? string.Empty : "-" + matrix.HotelUnitCode.ToLowerInvariant());

        return format == DirectionalExportFormat.Pdf
            ? new DirectionalExportFile(baseName + ".pdf", DirectionalDashboardExporter.PdfContentType, RenderMatrixPdf(matrix, generatedAt))
            : new DirectionalExportFile(baseName + ".xlsx", DirectionalDashboardExporter.XlsxContentType, RenderMatrixXlsx(matrix, generatedAt));
    }

    private static byte[] RenderMatrixXlsx(DailyMatrixResponse matrix, DateTimeOffset generatedAt)
    {
        var sheet = new SimpleXlsxWriter();
        var units = matrix.Units.ToArray();
        var withReceipts = !matrix.ReceiptsWithheld;

        sheet.AddRow(XlsxCell.Header("Matrice journalière jour × unité — CA validé et encaissements"));
        sheet.AddRow(XlsxCell.Of(MatrixPeriod(matrix)));
        sheet.AddRow(XlsxCell.Of("Périmètre : " + MatrixScope(matrix)));
        sheet.AddRow(XlsxCell.Of(Generated(generatedAt)));
        sheet.AddRow(XlsxCell.Of("Légende : " + MatrixLegend));

        if (!withReceipts)
        {
            sheet.AddRow(XlsxCell.Of(ReceiptsWithheldNote));
        }

        sheet.AddEmptyRow();

        var unitHeader = new List<XlsxCell> { XlsxCell.Header("Jour") };
        var measureHeader = new List<XlsxCell> { XlsxCell.Header(string.Empty) };

        foreach (var unit in units.Select(unit => unit.Code + " · " + unit.Name).Append("TOTAL"))
        {
            unitHeader.Add(XlsxCell.Header(unit));
            measureHeader.Add(XlsxCell.Header("CA validé"));

            if (withReceipts)
            {
                unitHeader.Add(XlsxCell.Header(string.Empty));
                measureHeader.Add(XlsxCell.Header("Encaissements"));
            }
        }

        sheet.AddRow([.. unitHeader]);
        sheet.AddRow([.. measureHeader]);

        foreach (var row in matrix.Rows.Append(matrix.Totals))
        {
            var cells = new List<XlsxCell>
            {
                row.Date is { } date ? XlsxCell.Of(DayLabel(date)) : XlsxCell.Header("TOTAL")
            };

            foreach (var cell in row.Cells.Append(new DailyMatrixCell(row.RevenueTotal, row.ReceiptsTotal)))
            {
                cells.Add(XlsxCell.Amount(cell.Revenue));

                if (withReceipts)
                {
                    cells.Add(XlsxCell.Amount(cell.Receipts));
                }
            }

            sheet.AddRow([.. cells]);
        }

        return sheet.Build("Suivi quotidien");
    }

    private static byte[] RenderMatrixPdf(DailyMatrixResponse matrix, DateTimeOffset generatedAt)
    {
        var units = matrix.Units.ToArray();
        var withReceipts = !matrix.ReceiptsWithheld;
        var perUnit = withReceipts ? 2 : 1;
        var dataColumns = (units.Length + 1) * perUnit;
        var fontSize = dataColumns > 16 ? 5.5f : dataColumns > 10 ? 6.5f : 7.5f;

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(20);
                page.DefaultTextStyle(style => style.FontSize(fontSize).FontColor("#1F2733"));

                page.Header().PaddingBottom(6).Column(column =>
                {
                    column.Item().Text("Matrice journalière jour × unité — CA validé et encaissements").FontSize(13).Bold().FontColor(Primary);
                    column.Item().Text(MatrixPeriod(matrix) + " · Périmètre : " + MatrixScope(matrix)).FontSize(8).FontColor(Muted);
                });

                page.Content().Column(column =>
                {
                    column.Spacing(6);
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.ConstantColumn(58);

                            for (var index = 0; index < dataColumns; index++)
                            {
                                columns.RelativeColumn();
                            }
                        });

                        table.Header(header =>
                        {
                            header.Cell().RowSpan(withReceipts ? 2u : 1u).Background(Primary).Padding(2).AlignMiddle().Text("Jour").FontColor(White).Bold();

                            foreach (var label in units.Select(unit => unit.Code).Append("TOTAL"))
                            {
                                header.Cell().ColumnSpan((uint)perUnit).Background(Primary).Padding(2).AlignCenter()
                                    .Text(withReceipts ? label : label + " — CA validé").FontColor(White).Bold();
                            }

                            if (withReceipts)
                            {
                                for (var index = 0; index <= units.Length; index++)
                                {
                                    header.Cell().Background("#24538F").Padding(2).AlignRight().Text("CA").FontColor(White);
                                    header.Cell().Background("#24538F").Padding(2).AlignRight().Text("Enc.").FontColor(White);
                                }
                            }
                        });

                        var stripe = false;

                        foreach (var row in matrix.Rows)
                        {
                            var background = stripe ? Zebra : White;
                            stripe = !stripe;
                            table.Cell().Background(background).Padding(1.5f).Text(ShortDayLabel(row.Date!.Value));
                            MatrixCells(table, row, background, withReceipts, bold: false);
                        }

                        table.Cell().BorderTop(1).BorderColor(Primary).Padding(1.5f).Text("TOTAL").Bold();
                        MatrixCells(table, matrix.Totals, White, withReceipts, bold: true);
                    });

                    column.Item().Text("Légende : " + MatrixLegend).FontSize(7).FontColor(Muted);

                    if (!withReceipts)
                    {
                        column.Item().Text(ReceiptsWithheldNote).FontSize(7).FontColor(Muted);
                    }
                });

                page.Footer().Row(row =>
                {
                    row.RelativeItem().Text(Generated(generatedAt) + " · Raqmi System").FontSize(7).FontColor(Muted);
                    row.ConstantItem(80).AlignRight().Text(text =>
                    {
                        text.DefaultTextStyle(style => style.FontSize(7).FontColor(Muted));
                        text.Span("Page ");
                        text.CurrentPageNumber();
                        text.Span(" / ");
                        text.TotalPages();
                    });
                });
            });
        }).GeneratePdf();
    }

    private static void MatrixCells(TableDescriptor table, DailyMatrixRow row, string background, bool withReceipts, bool bold)
    {
        foreach (var cell in row.Cells.Append(new DailyMatrixCell(row.RevenueTotal, row.ReceiptsTotal)))
        {
            AmountCell(table, cell.Revenue, background, bold);

            if (withReceipts)
            {
                AmountCell(table, cell.Receipts, background, bold);
            }
        }
    }

    private static void AmountCell(TableDescriptor table, decimal? value, string background, bool bold)
    {
        var text = table.Cell()
            .Background(background)
            .BorderTop(bold ? 1 : 0)
            .BorderColor(Primary)
            .PaddingVertical(1.5f)
            .PaddingHorizontal(3)
            .AlignRight()
            .Text(value is null ? "—" : value.Value.ToString("N0", French));

        if (bold)
        {
            text.Bold();
        }

        if (value is null)
        {
            text.FontColor(Muted);
        }
    }

    private static string MatrixPeriod(DailyMatrixResponse matrix) => string.Format(
        CultureInfo.InvariantCulture,
        "Du {0:dd/MM/yyyy} au {1:dd/MM/yyyy} ({2} jours)",
        matrix.From.ToDateTime(TimeOnly.MinValue),
        matrix.To.ToDateTime(TimeOnly.MinValue),
        matrix.To.DayNumber - matrix.From.DayNumber + 1);

    private static string MatrixScope(DailyMatrixResponse matrix) =>
        matrix.HotelUnitCode is not null
            ? "unité " + matrix.HotelUnitCode
            : (matrix.IsGroupWide ? "groupe entier, " : "périmètre du compte, ") + matrix.Units.Count + " unité(s)";

    private static string ShortDayLabel(DateOnly date) =>
        date.ToDateTime(TimeOnly.MinValue).ToString("ddd dd/MM", FrenchCulture);

    private static string DayLabel(DateOnly date) =>
        date.ToDateTime(TimeOnly.MinValue).ToString("ddd dd/MM/yyyy", FrenchCulture);

    // ================================================================== Rapport J-1

    public DirectionalExportFile RenderDailyReport(DailyReportResponse report, DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(report);

        var bytes = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(22);
                page.DefaultTextStyle(style => style.FontSize(8.5f).FontColor("#1F2733"));

                page.Content().ScaleToFit().Column(column =>
                {
                    column.Spacing(8);
                    column.Item().Element(header => ReportHeader(header, report));
                    column.Item().Row(row =>
                    {
                        row.Spacing(10);
                        row.RelativeItem(1f).Element(block => DayFigures(block, report));
                        row.RelativeItem(1.25f).Element(block => Cumulative(block, report));
                    });
                    column.Item().Element(block => UnitTable(block, report));
                    column.Item().Element(block => Alerts(block, report));
                });

                page.Footer().Row(row =>
                {
                    row.RelativeItem().Text(string.Format(
                        FrenchCulture,
                        "Raqmi System · Rapport quotidien J-1 · généré le {0:dd/MM/yyyy à HH:mm} (heure d'Alger)",
                        BusinessClock.ToBusinessTime(generatedAt))).FontSize(7).FontColor(Muted);
                    row.ConstantItem(60).AlignRight().Text("Page 1 / 1").FontSize(7).FontColor(Muted);
                });
            });
        }).GeneratePdf();

        var fileName = string.Format(
            CultureInfo.InvariantCulture,
            "rapport-quotidien-{0:yyyy-MM-dd}{1}.pdf",
            report.Date.ToDateTime(TimeOnly.MinValue),
            report.HotelUnitCode is null ? string.Empty : "-" + report.HotelUnitCode.ToLowerInvariant());

        return new DirectionalExportFile(fileName, DirectionalDashboardExporter.PdfContentType, bytes);
    }

    private static void ReportHeader(IContainer container, DailyReportResponse report)
    {
        container.BorderBottom(1.2f).BorderColor(Primary).PaddingBottom(5).Row(row =>
        {
            row.RelativeItem().Column(column =>
            {
                column.Item().Text("Rapport quotidien des performances").FontSize(15).Bold().FontColor(Primary);
                column.Item().Text(string.Format(
                    FrenchCulture,
                    "Situation de la journée du {0:dddd dd MMMM yyyy} (J-1)",
                    report.Date.ToDateTime(TimeOnly.MinValue))).FontSize(9.5f);
                column.Item().Text("Chiffres VALIDÉS uniquement (recettes au statut « Validée », encaissements « Confirmés ») ; réalisation = CA validé / budget à date de la période ; « — » = donnée absente, jamais zéro.")
                    .FontSize(7).Italic().FontColor(Muted);
            });
            row.ConstantItem(200).AlignRight().AlignMiddle().Text(ReportScope(report)).FontColor(Muted);
        });
    }

    private static string ReportScope(DailyReportResponse report) =>
        report.HotelUnitCode is not null ? "Unité " + report.HotelUnitCode : "Périmètre : " + report.UnitCount + " unité(s)";

    private static void DayFigures(IContainer container, DailyReportResponse report)
    {
        container.Column(column =>
        {
            column.Item().Text("1. Indicateurs du jour").FontSize(10.5f).Bold().FontColor(Primary);
            column.Item().PaddingTop(3).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2.4f);
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(1.8f);
                    columns.RelativeColumn(1.4f);
                    columns.RelativeColumn(1.8f);
                    columns.RelativeColumn(1.4f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Indicateur", "Jour", "J-7", "Écart", "N-1", "Écart" })
                    {
                        HeaderCell(header.Cell(), title);
                    }
                });

                foreach (var figure in report.DayFigures)
                {
                    var percent = figure.Kind == DirectionalValueKind.Percent;
                    table.Cell().PaddingVertical(2).Text(figure.Label);

                    if (figure.Withheld)
                    {
                        table.Cell().ColumnSpan(5).PaddingVertical(2).Text("Non communiqué (droit de lecture de la trésorerie requis)").FontColor(Muted);
                        continue;
                    }

                    table.Cell().PaddingVertical(2).AlignRight().Text(Value(figure.Value, figure.Kind)).Bold();
                    table.Cell().PaddingVertical(2).AlignRight().Text(Value(figure.WeekBeforeValue, figure.Kind)).FontColor(Muted);
                    ChangeCell(table.Cell(), figure.WeekBeforeChange, percent);
                    table.Cell().PaddingVertical(2).AlignRight().Text(Value(figure.PreviousYearValue, figure.Kind)).FontColor(Muted);
                    ChangeCell(table.Cell(), figure.PreviousYearChange, percent);
                }
            });

            var notes = report.DayFigures.Where(figure => figure.Value is null && !figure.Withheld && figure.Notes.Count > 0)
                .Select(figure => figure.Label + " : " + figure.Notes.First())
                .ToArray();

            foreach (var note in notes.Take(3))
            {
                column.Item().Text("— " + note).FontSize(6.5f).FontColor(Muted);
            }
        });
    }

    private static void Cumulative(IContainer container, DailyReportResponse report)
    {
        container.Column(column =>
        {
            column.Item().Text("2. Cumuls à date face au budget et à N-1").FontSize(10.5f).Bold().FontColor(Primary);
            column.Item().PaddingTop(3).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2f);
                    columns.RelativeColumn(2.8f);
                    columns.RelativeColumn(2.4f);
                    columns.RelativeColumn(1.4f);
                    columns.RelativeColumn(2.4f);
                    columns.RelativeColumn(1.4f);
                    columns.RelativeColumn(2.4f);
                    columns.RelativeColumn(1.4f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Période", "CA validé", "Budget à date", "Réalis.", "CA N-1", "vs N-1", "Encaissements", "Taux enc." })
                    {
                        HeaderCell(header.Cell(), title);
                    }
                });

                foreach (var cumul in report.Cumulative)
                {
                    table.Cell().PaddingVertical(2).Column(cell =>
                    {
                        cell.Item().Text(cumul.Label).Bold();
                        cell.Item().Text(string.Format(
                            CultureInfo.InvariantCulture,
                            "{0:dd/MM} → {1:dd/MM}",
                            cumul.From.ToDateTime(TimeOnly.MinValue),
                            cumul.To.ToDateTime(TimeOnly.MinValue))).FontSize(6.5f).FontColor(Muted);
                    });
                    table.Cell().PaddingVertical(2).AlignRight().Text(Amount(cumul.Revenue) + (cumul.RevenuePartial && cumul.Revenue is not null ? " *" : string.Empty)).Bold();
                    table.Cell().PaddingVertical(2).AlignRight().Text(Amount(cumul.BudgetToDate)).FontColor(Muted);
                    table.Cell().PaddingVertical(2).AlignRight().Text(Percent(cumul.AchievementPercent)).Bold()
                        .FontColor(cumul.AchievementPercent is null ? Muted : cumul.AchievementPercent >= 100m ? Good : Bad);
                    table.Cell().PaddingVertical(2).AlignRight().Text(Amount(cumul.PreviousYearRevenue)).FontColor(Muted);
                    ChangeCell(table.Cell(), cumul.PreviousYearChangePercent, false);
                    table.Cell().PaddingVertical(2).AlignRight().Text(report.ReceiptsWithheld ? "n.c." : Amount(cumul.Receipts));
                    table.Cell().PaddingVertical(2).AlignRight().Text(report.ReceiptsWithheld ? "n.c." : Percent(cumul.CollectionRatePercent));
                }
            });

            if (report.Cumulative.Any(cumul => cumul.RevenuePartial))
            {
                column.Item().Text("* CA partiel : des journées d'unités actives n'ont pas encore de recette validée.").FontSize(6.5f).FontColor(Muted);
            }

            if (report.Cumulative.Any(cumul => cumul.BudgetToDate is null))
            {
                column.Item().Text("— " + PilotageBudgetToDate.NoBudget).FontSize(6.5f).FontColor(Muted);
            }

            if (report.ReceiptsWithheld)
            {
                column.Item().Text("n.c. : " + ReceiptsWithheldNote).FontSize(6.5f).FontColor(Muted);
            }
        });
    }

    private static void UnitTable(IContainer container, DailyReportResponse report)
    {
        container.Column(column =>
        {
            column.Item().Text("3. Synthèse par unité").FontSize(10.5f).Bold().FontColor(Primary);
            column.Item().PaddingTop(3).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(4);
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(2.2f);
                    columns.RelativeColumn(2.2f);
                    columns.RelativeColumn(1.5f);
                    columns.RelativeColumn(2.2f);
                    columns.RelativeColumn(1.5f);
                });

                table.Header(header =>
                {
                    foreach (var title in new[] { "Unité", "Saisie J-1", "CA du jour", "Cumul du mois", "Budget à date", "Réalis. mois", "Encaissements mois", "Taux enc." })
                    {
                        HeaderCell(header.Cell(), title);
                    }
                });

                var stripe = false;

                foreach (var unit in report.Units.Take(MaxReportUnitRows))
                {
                    var background = stripe ? Zebra : White;
                    stripe = !stripe;

                    table.Cell().Background(background).PaddingVertical(1.5f).PaddingLeft(2).Text(unit.HotelUnitCode + " · " + unit.HotelUnitName + (unit.IsActive ? string.Empty : " (désactivée)"));
                    table.Cell().Background(background).PaddingVertical(1.5f).Text(DirectionalDashboardExporter.EntryStateLabel(unit.EntryState))
                        .FontColor(unit.EntryState == DirectionalEntryState.Validated ? Good : unit.EntryState is DirectionalEntryState.Missing or DirectionalEntryState.Rejected ? Bad : Muted);
                    table.Cell().Background(background).PaddingVertical(1.5f).AlignRight().Text(Amount(unit.DayRevenue));
                    table.Cell().Background(background).PaddingVertical(1.5f).AlignRight().Text(Amount(unit.MonthRevenue));
                    table.Cell().Background(background).PaddingVertical(1.5f).AlignRight().Text(Amount(unit.MonthBudgetToDate)).FontColor(Muted);
                    table.Cell().Background(background).PaddingVertical(1.5f).AlignRight().Text(Percent(unit.MonthAchievementPercent))
                        .FontColor(unit.MonthAchievementPercent is null ? Muted : unit.MonthAchievementPercent >= 100m ? Good : Bad);
                    table.Cell().Background(background).PaddingVertical(1.5f).AlignRight().Text(report.ReceiptsWithheld ? "n.c." : Amount(unit.MonthReceipts));
                    table.Cell().Background(background).PaddingVertical(1.5f).AlignRight().PaddingRight(2).Text(report.ReceiptsWithheld ? "n.c." : Percent(unit.MonthCollectionRatePercent));
                }
            });

            if (report.Units.Count > MaxReportUnitRows)
            {
                column.Item().Text(string.Format(FrenchCulture, "… et {0} autre(s) unité(s) : voir la matrice jour × unité.", report.Units.Count - MaxReportUnitRows))
                    .FontSize(7).FontColor(Muted);
            }
        });
    }

    private static void Alerts(IContainer container, DailyReportResponse report)
    {
        container.Column(column =>
        {
            column.Item().Text("4. Alertes du jour").FontSize(10.5f).Bold().FontColor(Primary);

            if (report.Alerts.Count == 0)
            {
                column.Item().PaddingTop(2).Text("Aucune alerte pour cette journée.").FontColor(Muted);
                return;
            }

            foreach (var alert in report.Alerts.Take(MaxReportAlerts))
            {
                column.Item().PaddingTop(2).Text(text =>
                {
                    text.Span("• " + (alert.HotelUnitCode is null ? "Périmètre" : alert.HotelUnitCode + " · " + alert.HotelUnitName) + " — ").Bold();
                    text.Span(alert.Message);
                });
            }

            if (report.Alerts.Count > MaxReportAlerts)
            {
                column.Item().Text(string.Format(FrenchCulture, "… et {0} autre(s) alerte(s) dans le tableau de bord directionnel.", report.Alerts.Count - MaxReportAlerts))
                    .FontSize(7).FontColor(Muted);
            }
        });
    }

    // ================================================================== Communs

    private static void HeaderCell(IContainer cell, string title)
    {
        cell.BorderBottom(1).BorderColor(Rule).PaddingVertical(2).Text(title).Bold().FontColor(Muted).FontSize(7.5f);
    }

    private static void ChangeCell(IContainer cell, decimal? change, bool points)
    {
        var text = cell.PaddingVertical(2).AlignRight().Text(Change(change, points));
        text.FontColor(change is null || change == 0m ? Muted : change > 0m ? Good : Bad);
    }

    private static string Value(decimal? value, DirectionalValueKind kind) => kind switch
    {
        DirectionalValueKind.Percent => Percent(value),
        DirectionalValueKind.Days => value is null ? "—" : value.Value.ToString("N1", French) + " j",
        _ => Amount(value)
    };

    private static string Amount(decimal? value) => value is null ? "—" : value.Value.ToString("N2", French);

    private static string Percent(decimal? value) => value is null ? "—" : value.Value.ToString("N1", French) + " %";

    private static string Change(decimal? value, bool points)
    {
        if (value is null)
        {
            return "—";
        }

        var sign = value.Value > 0m ? "+" : string.Empty;
        return sign + value.Value.ToString("N1", French) + (points ? " pt" : " %");
    }

    private static string Generated(DateTimeOffset generatedAt) => string.Format(
        FrenchCulture,
        "Édité le {0:dd/MM/yyyy à HH:mm} (heure d'Alger)",
        BusinessClock.ToBusinessTime(generatedAt));
}
