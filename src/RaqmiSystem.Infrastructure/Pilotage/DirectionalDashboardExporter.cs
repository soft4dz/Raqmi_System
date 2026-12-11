using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Infrastructure.Documents;

namespace RaqmiSystem.Infrastructure.Pilotage;

/// <summary>
/// Export du tableau directionnel tel que l'ecran le montre : tuiles (valeur, comparaison courte,
/// N-1), alertes et tableau des unites. Le modele recu est DEJA calcule et DEJA filtre par droits
/// et par perimetre : ce rendu n'ajoute ni ne recalcule aucun chiffre, il les ecrit.
/// Excel par <see cref="SimpleXlsxWriter"/> (aucune dependance), PDF par QuestPDF (deja employe
/// par les factures, licence Community declaree par <see cref="QuestPdfInvoiceRenderer.ConfigureEngine"/>).
/// </summary>
public sealed class DirectionalDashboardExporter : IDirectionalDashboardExporter
{
    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string PdfContentType = "application/pdf";

    // Separateurs francais explicites, comme le gabarit de facture : le rendu ne depend pas de la
    // culture du serveur ni d'une espace fine que la police ne couvrirait pas.
    private static readonly NumberFormatInfo French = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberGroupSizes = [3],
        NumberDecimalDigits = 2,
        NegativeSign = "-"
    };

    public DirectionalDashboardExporter()
    {
        QuestPdfInvoiceRenderer.ConfigureEngine();
    }

    public DirectionalExportFile Export(
        DirectionalDashboardResponse dashboard,
        DirectionalExportFormat format,
        DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(dashboard);

        var baseName = string.Format(
            CultureInfo.InvariantCulture,
            "tableau-directionnel-{0:yyyy-MM-dd}-{1}{2}",
            dashboard.BusinessDate.ToDateTime(TimeOnly.MinValue),
            DirectionalWindows.ToQueryValue(dashboard.Period),
            dashboard.HotelUnitCode is null ? string.Empty : "-" + dashboard.HotelUnitCode.ToLowerInvariant());

        return format == DirectionalExportFormat.Pdf
            ? new DirectionalExportFile(baseName + ".pdf", PdfContentType, RenderPdf(dashboard, generatedAt))
            : new DirectionalExportFile(baseName + ".xlsx", XlsxContentType, RenderXlsx(dashboard, generatedAt));
    }

    // ------------------------------------------------------------------ Excel

    private static byte[] RenderXlsx(DirectionalDashboardResponse dashboard, DateTimeOffset generatedAt)
    {
        var sheet = new SimpleXlsxWriter();

        sheet.AddRow(XlsxCell.Header("Tableau de bord directionnel"));
        sheet.AddRow(XlsxCell.Of(Title(dashboard)));
        sheet.AddRow(XlsxCell.Of(Comparisons(dashboard)));
        sheet.AddRow(XlsxCell.Of("Périmètre : " + Scope(dashboard)));
        sheet.AddRow(XlsxCell.Of("Édité le " + generatedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + " (UTC)"));
        sheet.AddEmptyRow();

        sheet.AddRow(
            XlsxCell.Header("Indicateur"),
            XlsxCell.Header("Valeur"),
            XlsxCell.Header(dashboard.ComparisonLabel),
            XlsxCell.Header("Écart " + dashboard.ComparisonLabel + " %"),
            XlsxCell.Header("N-1"),
            XlsxCell.Header("Écart N-1 %"),
            XlsxCell.Header("Remarque"));

        foreach (var tile in dashboard.Tiles)
        {
            sheet.AddRow(
                XlsxCell.Of(TileLabel(tile)),
                TileCell(tile, tile.Value),
                TileCell(tile, tile.ComparisonValue),
                XlsxCell.Decimal(tile.ComparisonVariancePercent),
                TileCell(tile, tile.PreviousYearValue),
                XlsxCell.Decimal(tile.PreviousYearVariancePercent),
                XlsxCell.Of(TileRemark(tile)));
        }

        if (dashboard.CollectionRate is { } collection)
        {
            sheet.AddRow(
                XlsxCell.Of("Taux d'encaissement %"),
                XlsxCell.Decimal(collection.Value),
                XlsxCell.Decimal(collection.ComparisonValue),
                XlsxCell.Of(string.Empty),
                XlsxCell.Decimal(collection.PreviousYearValue),
                XlsxCell.Of(string.Empty),
                XlsxCell.Of(CollectionRemark(collection)));
        }

        sheet.AddEmptyRow();
        sheet.AddRow(XlsxCell.Header("Alertes du jour"));

        if (dashboard.Alerts.Count == 0)
        {
            sheet.AddRow(XlsxCell.Of("Aucune alerte."));
        }

        foreach (var alert in dashboard.Alerts)
        {
            sheet.AddRow(XlsxCell.Of(AlertSubject(alert)), XlsxCell.Of(alert.Message));
        }

        sheet.AddEmptyRow();
        sheet.AddRow(
            XlsxCell.Header("Unité"),
            XlsxCell.Header("Saisie"),
            XlsxCell.Header("CA validé"),
            XlsxCell.Header("Provisoire (soumis)"),
            XlsxCell.Header("Occupation %"),
            XlsxCell.Header("ADR"),
            XlsxCell.Header("RevPAR"),
            XlsxCell.Header("CA " + dashboard.ComparisonLabel),
            XlsxCell.Header("Écart " + dashboard.ComparisonLabel + " %"),
            XlsxCell.Header("Objectif du mois"),
            XlsxCell.Header("CA du mois"),
            XlsxCell.Header("Budget réalisé %"),
            XlsxCell.Header("Encaissements"),
            XlsxCell.Header("Taux d'encaissement %"));

        foreach (var unit in dashboard.Units)
        {
            sheet.AddRow(
                XlsxCell.Of(unit.HotelUnitCode + " · " + unit.HotelUnitName),
                XlsxCell.Of(EntryStateLabel(unit.EntryState)),
                XlsxCell.Amount(unit.ValidatedRevenue),
                XlsxCell.Amount(unit.SubmittedRevenue),
                XlsxCell.Decimal(unit.OccupancyRatePercent),
                XlsxCell.Amount(unit.Adr),
                XlsxCell.Amount(unit.RevPar),
                XlsxCell.Amount(unit.ComparisonValidatedRevenue),
                XlsxCell.Decimal(unit.ComparisonVariancePercent),
                XlsxCell.Amount(unit.BudgetMonthTarget),
                XlsxCell.Amount(unit.BudgetMonthRevenue),
                XlsxCell.Decimal(unit.BudgetAchievementPercent),
                XlsxCell.Amount(unit.ConfirmedReceipts),
                XlsxCell.Decimal(unit.CollectionRatePercent));
        }

        if (!dashboard.BudgetMonth.IsComplete)
        {
            sheet.AddEmptyRow();
            sheet.AddRow(XlsxCell.Of(BudgetNote(dashboard)));
        }

        return sheet.Build("Tableau directionnel");
    }

    private static XlsxCell TileCell(DirectionalTile tile, decimal? value)
    {
        return tile.Kind == DirectionalValueKind.Amount ? XlsxCell.Amount(value) : XlsxCell.Decimal(value);
    }

    // ------------------------------------------------------------------ PDF

    private static byte[] RenderPdf(DirectionalDashboardResponse dashboard, DateTimeOffset generatedAt)
    {
        var muted = Colors.Grey.Darken2;
        var rule = Colors.Grey.Lighten2;

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(28);
                page.DefaultTextStyle(style => style.FontSize(9));

                page.Header().Column(column =>
                {
                    column.Item().Text("Tableau de bord directionnel").FontSize(16).Bold();
                    column.Item().Text(Title(dashboard)).FontColor(muted);
                    column.Item().Text(Comparisons(dashboard)).FontColor(muted);
                    column.Item().Text("Périmètre : " + Scope(dashboard)).FontColor(muted);
                });

                page.Content().PaddingTop(10).Column(column =>
                {
                    column.Spacing(10);

                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(4);
                        });

                        table.Header(header =>
                        {
                            foreach (var title in new[] { "Indicateur", "Valeur", "vs " + dashboard.ComparisonLabel, "vs N-1", "Remarque" })
                            {
                                header.Cell().BorderBottom(1).BorderColor(rule).PaddingVertical(3).Text(title).Bold();
                            }
                        });

                        foreach (var tile in dashboard.Tiles)
                        {
                            table.Cell().PaddingVertical(2).Text(TileLabel(tile));
                            table.Cell().PaddingVertical(2).Text(FormatTileValue(tile, tile.Value)).Bold();
                            table.Cell().PaddingVertical(2).Text(FormatVariance(tile.ComparisonVariancePercent));
                            table.Cell().PaddingVertical(2).Text(FormatVariance(tile.PreviousYearVariancePercent)).FontColor(muted);
                            table.Cell().PaddingVertical(2).Text(TileRemark(tile)).FontColor(muted).FontSize(8);
                        }

                        if (dashboard.CollectionRate is { } collection)
                        {
                            table.Cell().PaddingVertical(2).Text("Taux d'encaissement");
                            table.Cell().PaddingVertical(2).Text(FormatPercent(collection.Value)).Bold();
                            table.Cell().PaddingVertical(2).Text(FormatPercent(collection.ComparisonValue));
                            table.Cell().PaddingVertical(2).Text(FormatPercent(collection.PreviousYearValue)).FontColor(muted);
                            table.Cell().PaddingVertical(2).Text(CollectionRemark(collection)).FontColor(muted).FontSize(8);
                        }
                    });

                    column.Item().Text("Alertes du jour").FontSize(11).Bold();

                    if (dashboard.Alerts.Count == 0)
                    {
                        column.Item().Text("Aucune alerte.").FontColor(muted);
                    }
                    else
                    {
                        column.Item().Column(alerts =>
                        {
                            foreach (var alert in dashboard.Alerts)
                            {
                                alerts.Item().Text(text =>
                                {
                                    text.Span(AlertSubject(alert) + " — ").Bold();
                                    text.Span(alert.Message);
                                });
                            }
                        });
                    }

                    column.Item().Text("Unités").FontSize(11).Bold();

                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(4);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(1.5f);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(1.5f);
                        });

                        table.Header(header =>
                        {
                            foreach (var title in new[] { "Unité", "Saisie", "CA validé", "Occ.", "ADR", "RevPAR", "Écart " + dashboard.ComparisonLabel, "Budget du mois", "Taux enc." })
                            {
                                header.Cell().BorderBottom(1).BorderColor(rule).PaddingVertical(3).Text(title).Bold();
                            }
                        });

                        foreach (var unit in dashboard.Units)
                        {
                            table.Cell().PaddingVertical(2).Text(unit.HotelUnitCode + " · " + unit.HotelUnitName);
                            table.Cell().PaddingVertical(2).Text(EntryStateLabel(unit.EntryState));
                            table.Cell().PaddingVertical(2).AlignRight().Text(FormatAmount(unit.ValidatedRevenue));
                            table.Cell().PaddingVertical(2).AlignRight().Text(FormatPercent(unit.OccupancyRatePercent));
                            table.Cell().PaddingVertical(2).AlignRight().Text(FormatAmount(unit.Adr));
                            table.Cell().PaddingVertical(2).AlignRight().Text(FormatAmount(unit.RevPar));
                            table.Cell().PaddingVertical(2).AlignRight().Text(FormatVariance(unit.ComparisonVariancePercent));
                            table.Cell().PaddingVertical(2).AlignRight().Text(FormatPercent(unit.BudgetAchievementPercent));
                            table.Cell().PaddingVertical(2).AlignRight().Text(FormatPercent(unit.CollectionRatePercent));
                        }
                    });

                    if (!dashboard.BudgetMonth.IsComplete)
                    {
                        column.Item().Text(BudgetNote(dashboard)).FontColor(muted).FontSize(8);
                    }
                });

                page.Footer().Row(row =>
                {
                    row.RelativeItem().Text("Édité le " + generatedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + " (UTC) · Raqmi System")
                        .FontColor(muted).FontSize(8);
                    row.ConstantItem(80).AlignRight().Text(text =>
                    {
                        text.DefaultTextStyle(style => style.FontSize(8).FontColor(muted));
                        text.CurrentPageNumber();
                        text.Span(" / ");
                        text.TotalPages();
                    });
                });
            });
        }).GeneratePdf();
    }

    // ------------------------------------------------------------------ Textes communs

    private static string Title(DirectionalDashboardResponse dashboard)
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0} au {1:dd/MM/yyyy} — du {2:dd/MM/yyyy} au {3:dd/MM/yyyy}",
            DirectionalWindows.ToFrench(dashboard.Period),
            dashboard.BusinessDate.ToDateTime(TimeOnly.MinValue),
            dashboard.From.ToDateTime(TimeOnly.MinValue),
            dashboard.To.ToDateTime(TimeOnly.MinValue));
    }

    private static string Comparisons(DirectionalDashboardResponse dashboard)
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "Comparé à {0} (du {1:dd/MM/yyyy} au {2:dd/MM/yyyy}) et à N-1 (du {3:dd/MM/yyyy} au {4:dd/MM/yyyy})",
            dashboard.ComparisonLabel,
            dashboard.ComparisonFrom.ToDateTime(TimeOnly.MinValue),
            dashboard.ComparisonTo.ToDateTime(TimeOnly.MinValue),
            dashboard.PreviousYearFrom.ToDateTime(TimeOnly.MinValue),
            dashboard.PreviousYearTo.ToDateTime(TimeOnly.MinValue));
    }

    private static string Scope(DirectionalDashboardResponse dashboard)
    {
        return dashboard.HotelUnitCode is null
            ? dashboard.UnitCount + " unité(s)"
            : "unité " + dashboard.HotelUnitCode;
    }

    private static string BudgetNote(DirectionalDashboardResponse dashboard)
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "Budget : mois en cours ({0} jour(s) écoulé(s) sur {1}). Le CA validé s'arrête à la date ; l'objectif est celui du mois entier.",
            dashboard.BudgetMonth.DaysElapsed,
            dashboard.BudgetMonth.DaysInMonth);
    }

    private static string TileLabel(DirectionalTile tile)
    {
        return tile.Kind == DirectionalValueKind.Days ? tile.Label + " (jours)" : tile.Label;
    }

    private static string AlertSubject(DirectionalAlert alert) =>
        alert.HotelUnitCode is null ? "Périmètre" : alert.HotelUnitCode + " · " + alert.HotelUnitName;

    private static string CollectionRemark(PilotageRatio collection)
    {
        return collection.Withheld
            ? "Non communiqué : droit de lecture de la trésorerie requis."
            : "Encaissements confirmés / CA validé. " + string.Join(" ", collection.Notes);
    }

    private static string TileRemark(DirectionalTile tile)
    {
        if (tile.Withheld)
        {
            return "Non communiqué : droit de lecture du module source requis.";
        }

        return string.Join(" ", tile.Notes);
    }

    private static string FormatTileValue(DirectionalTile tile, decimal? value)
    {
        return tile.Kind switch
        {
            DirectionalValueKind.Percent => FormatPercent(value),
            DirectionalValueKind.Days => value is null ? "—" : value.Value.ToString("N1", French) + " j",
            _ => FormatAmount(value)
        };
    }

    private static string FormatAmount(decimal? value) => value is null ? "—" : value.Value.ToString("N2", French);

    private static string FormatPercent(decimal? value) => value is null ? "—" : value.Value.ToString("N1", French) + " %";

    private static string FormatVariance(decimal? value)
    {
        return value is null
            ? "—"
            : (value.Value > 0 ? "+" : string.Empty) + value.Value.ToString("N1", French) + " %";
    }

    internal static string EntryStateLabel(DirectionalEntryState state)
    {
        return state switch
        {
            DirectionalEntryState.Draft => "Brouillon",
            DirectionalEntryState.Submitted => "Soumise — à valider",
            DirectionalEntryState.Validated => "Validée",
            DirectionalEntryState.Rejected => "Rejetée",
            _ => "Non saisie"
        };
    }
}
