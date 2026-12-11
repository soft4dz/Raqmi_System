using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Infrastructure.Documents;

namespace RaqmiSystem.Infrastructure.Pilotage;

/// <summary>
/// Export du tableau du PDG tel que l'ecran le montre : sections d'indicateurs (valeur, N-1, budget,
/// part), classement des unites, alertes de direction et douze mois de l'annee. Le modele recu est
/// DEJA calcule et DEJA filtre par droits et par perimetre : une section retenue n'est pas ecrite,
/// un indicateur retenu s'ecrit « — » avec la mention du droit manquant. Excel par
/// <see cref="SimpleXlsxWriter"/>, PDF par QuestPDF - memes outils que le tableau directionnel.
/// </summary>
public sealed class GroupOverviewExporter : IGroupOverviewExporter
{
    private static readonly NumberFormatInfo French = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = " ",
        NumberGroupSizes = [3],
        NumberDecimalDigits = 2,
        NegativeSign = "-"
    };

    private static readonly string[] MonthNames =
        ["janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc."];

    public GroupOverviewExporter()
    {
        QuestPdfInvoiceRenderer.ConfigureEngine();
    }

    public GroupOverviewExportFile Export(GroupOverviewResponse dashboard, DirectionalExportFormat format, DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(dashboard);

        var baseName = string.Format(
            CultureInfo.InvariantCulture,
            "tableau-pdg-{0:yyyy-MM-dd}-{1:yyyy-MM-dd}{2}",
            dashboard.From.ToDateTime(TimeOnly.MinValue),
            dashboard.To.ToDateTime(TimeOnly.MinValue),
            dashboard.HotelUnitCode is null ? string.Empty : "-" + dashboard.HotelUnitCode.ToLowerInvariant());

        return format == DirectionalExportFormat.Pdf
            ? new GroupOverviewExportFile(baseName + ".pdf", DirectionalDashboardExporter.PdfContentType, RenderPdf(dashboard, generatedAt))
            : new GroupOverviewExportFile(baseName + ".xlsx", DirectionalDashboardExporter.XlsxContentType, RenderXlsx(dashboard, generatedAt));
    }

    // ------------------------------------------------------------------ Excel

    private static byte[] RenderXlsx(GroupOverviewResponse dashboard, DateTimeOffset generatedAt)
    {
        var sheet = new SimpleXlsxWriter();

        sheet.AddRow(XlsxCell.Header("Tableau de bord PDG"));
        sheet.AddRow(XlsxCell.Of(Title(dashboard)));
        sheet.AddRow(XlsxCell.Of(Comparison(dashboard)));
        sheet.AddRow(XlsxCell.Of("Périmètre : " + Scope(dashboard)));
        sheet.AddRow(XlsxCell.Of("Édité le " + generatedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + " (UTC)"));

        foreach (var section in dashboard.Sections.Where(section => !section.Withheld))
        {
            sheet.AddEmptyRow();
            sheet.AddRow(XlsxCell.Header(section.Title));
            sheet.AddRow(
                XlsxCell.Header("Indicateur"),
                XlsxCell.Header("Valeur"),
                XlsxCell.Header("Unité"),
                XlsxCell.Header("N-1"),
                XlsxCell.Header("Écart N-1 %"),
                XlsxCell.Header("Objectif"),
                XlsxCell.Header("Budget réalisé %"),
                XlsxCell.Header("Part %"),
                XlsxCell.Header("Remarque"));

            foreach (var indicator in section.Indicators)
            {
                sheet.AddRow(
                    XlsxCell.Of(indicator.Label),
                    ValueCell(indicator.Unit, indicator.Value),
                    XlsxCell.Of(UnitLabel(indicator.Unit)),
                    ValueCell(indicator.Unit, indicator.PreviousYearValue),
                    XlsxCell.Decimal(indicator.PreviousYearVariancePercent),
                    XlsxCell.Amount(indicator.BudgetTarget),
                    XlsxCell.Decimal(indicator.BudgetAchievementPercent),
                    XlsxCell.Decimal(indicator.SharePercent),
                    XlsxCell.Of(Remark(indicator)));
            }
        }

        sheet.AddEmptyRow();
        sheet.AddRow(XlsxCell.Header("Alertes de direction"));

        if (dashboard.Alerts.Count == 0)
        {
            sheet.AddRow(XlsxCell.Of("Aucune alerte."));
        }

        foreach (var alert in dashboard.Alerts)
        {
            sheet.AddRow(XlsxCell.Of(AlertScope(alert)), XlsxCell.Of(AlertTypeLabel(alert.Type)), XlsxCell.Of(alert.Message));
        }

        sheet.AddEmptyRow();
        sheet.AddRow(XlsxCell.Header("Classement des unités"));
        sheet.AddRow(
            XlsxCell.Header("Unité"),
            XlsxCell.Header("CA validé"),
            XlsxCell.Header("Part du groupe %"),
            XlsxCell.Header("CA N-1"),
            XlsxCell.Header("Écart N-1 %"),
            XlsxCell.Header("Occupation %"),
            XlsxCell.Header("ADR"),
            XlsxCell.Header("RevPAR"),
            XlsxCell.Header("TRevPAR"),
            XlsxCell.Header("Objectif"),
            XlsxCell.Header("Budget réalisé %"),
            XlsxCell.Header("Encaissements"),
            XlsxCell.Header("Taux d'encaissement %"),
            XlsxCell.Header("Jours non clôturés"));

        foreach (var unit in dashboard.Units)
        {
            sheet.AddRow(
                XlsxCell.Of(UnitLabel(unit)),
                XlsxCell.Amount(unit.ValidatedRevenue),
                XlsxCell.Decimal(unit.GroupSharePercent),
                XlsxCell.Amount(unit.PreviousYearValidatedRevenue),
                XlsxCell.Decimal(unit.PreviousYearVariancePercent),
                XlsxCell.Decimal(unit.OccupancyRatePercent),
                XlsxCell.Amount(unit.Adr),
                XlsxCell.Amount(unit.RevPar),
                XlsxCell.Amount(unit.TRevPar),
                XlsxCell.Amount(unit.BudgetTarget),
                XlsxCell.Decimal(unit.BudgetAchievementPercent),
                XlsxCell.Amount(unit.ConfirmedReceipts),
                XlsxCell.Decimal(unit.CollectionRatePercent),
                XlsxCell.Decimal(unit.UnclosedDayCount));
        }

        sheet.AddEmptyRow();
        sheet.AddRow(XlsxCell.Header("Mois de " + dashboard.Charts.Year.ToString(CultureInfo.InvariantCulture)));
        sheet.AddRow(
            XlsxCell.Header("Mois"),
            XlsxCell.Header("CA validé"),
            XlsxCell.Header("CA N-1"),
            XlsxCell.Header("Objectif"),
            XlsxCell.Header("Occupation %"),
            XlsxCell.Header("Occupation N-1 %"));

        foreach (var month in dashboard.Charts.Months)
        {
            sheet.AddRow(
                XlsxCell.Of(MonthNames[month.Month - 1] + (month.IsPartial ? " (à date)" : string.Empty)),
                XlsxCell.Amount(month.ValidatedRevenue),
                XlsxCell.Amount(month.PreviousYearValidatedRevenue),
                XlsxCell.Amount(month.BudgetTarget),
                XlsxCell.Decimal(month.OccupancyRatePercent),
                XlsxCell.Decimal(month.PreviousYearOccupancyRatePercent));
        }

        return sheet.Build("Tableau PDG");
    }

    private static XlsxCell ValueCell(KpiUnit unit, decimal? value)
    {
        return unit == KpiUnit.Currency ? XlsxCell.Amount(value) : XlsxCell.Decimal(value);
    }

    // ------------------------------------------------------------------ PDF

    private static byte[] RenderPdf(GroupOverviewResponse dashboard, DateTimeOffset generatedAt)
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
                    column.Item().Text("Tableau de bord PDG").FontSize(16).Bold();
                    column.Item().Text(Title(dashboard)).FontColor(muted);
                    column.Item().Text(Comparison(dashboard)).FontColor(muted);
                    column.Item().Text("Périmètre : " + Scope(dashboard)).FontColor(muted);
                });

                page.Content().PaddingTop(10).Column(column =>
                {
                    column.Spacing(8);

                    foreach (var section in dashboard.Sections.Where(section => !section.Withheld))
                    {
                        column.Item().Text(section.Title).FontSize(11).Bold();
                        column.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                columns.RelativeColumn(3);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(1.5f);
                                columns.RelativeColumn(2);
                                columns.RelativeColumn(5);
                            });

                            table.Header(header =>
                            {
                                foreach (var title in new[] { "Indicateur", "Valeur", "N-1", "vs N-1", "Budget / part", "Remarque" })
                                {
                                    header.Cell().BorderBottom(1).BorderColor(rule).PaddingVertical(2).Text(title).Bold();
                                }
                            });

                            foreach (var indicator in section.Indicators)
                            {
                                table.Cell().PaddingVertical(1.5f).Text(indicator.Label);
                                table.Cell().PaddingVertical(1.5f).AlignRight().Text(Format(indicator.Unit, indicator.Value)).Bold();
                                table.Cell().PaddingVertical(1.5f).AlignRight().Text(Format(indicator.Unit, indicator.PreviousYearValue)).FontColor(muted);
                                table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatVariance(indicator.PreviousYearVariancePercent));
                                table.Cell().PaddingVertical(1.5f).AlignRight().Text(BudgetOrShare(indicator));
                                table.Cell().PaddingVertical(1.5f).Text(Remark(indicator)).FontColor(muted).FontSize(7.5f);
                            }
                        });
                    }

                    column.Item().Text("Alertes de direction").FontSize(11).Bold();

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
                                    text.Span(AlertScope(alert) + " — " + AlertTypeLabel(alert.Type) + " : ").Bold();
                                    text.Span(alert.Message);
                                });
                            }
                        });
                    }

                    column.Item().Text("Classement des unités").FontSize(11).Bold();
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(4);
                            columns.RelativeColumn(2.2f);
                            columns.RelativeColumn(1.4f);
                            columns.RelativeColumn(1.6f);
                            columns.RelativeColumn(1.4f);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(2);
                            columns.RelativeColumn(1.6f);
                            columns.RelativeColumn(2.2f);
                            columns.RelativeColumn(1.4f);
                        });

                        table.Header(header =>
                        {
                            foreach (var title in new[] { "Unité", "CA validé", "Part", "vs N-1", "Occ.", "ADR", "RevPAR", "Budget", "Encaissements", "Taux enc." })
                            {
                                header.Cell().BorderBottom(1).BorderColor(rule).PaddingVertical(2).Text(title).Bold();
                            }
                        });

                        foreach (var unit in dashboard.Units)
                        {
                            table.Cell().PaddingVertical(1.5f).Text(UnitLabel(unit));
                            table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatAmount(unit.ValidatedRevenue));
                            table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatPercent(unit.GroupSharePercent));
                            table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatVariance(unit.PreviousYearVariancePercent));
                            table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatPercent(unit.OccupancyRatePercent));
                            table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatAmount(unit.Adr));
                            table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatAmount(unit.RevPar));
                            table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatPercent(unit.BudgetAchievementPercent));
                            table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatAmount(unit.ConfirmedReceipts));
                            table.Cell().PaddingVertical(1.5f).AlignRight().Text(FormatPercent(unit.CollectionRatePercent));
                        }
                    });

                    column.Item().Text("Mois de " + dashboard.Charts.Year.ToString(CultureInfo.InvariantCulture) + " (CA validé, N-1, objectif)").FontSize(11).Bold();
                    column.Item().Table(table =>
                    {
                        table.ColumnsDefinition(columns =>
                        {
                            columns.RelativeColumn(2);

                            foreach (var _ in dashboard.Charts.Months)
                            {
                                columns.RelativeColumn(2);
                            }
                        });

                        table.Cell().Text(string.Empty);

                        foreach (var month in dashboard.Charts.Months)
                        {
                            table.Cell().BorderBottom(1).BorderColor(rule).AlignRight().Text(MonthNames[month.Month - 1]).Bold();
                        }

                        table.Cell().Text("CA validé");

                        foreach (var month in dashboard.Charts.Months)
                        {
                            table.Cell().AlignRight().Text(FormatCompact(month.ValidatedRevenue)).FontSize(7.5f);
                        }

                        table.Cell().Text("N-1").FontColor(muted);

                        foreach (var month in dashboard.Charts.Months)
                        {
                            table.Cell().AlignRight().Text(FormatCompact(month.PreviousYearValidatedRevenue)).FontSize(7.5f).FontColor(muted);
                        }

                        table.Cell().Text("Objectif").FontColor(muted);

                        foreach (var month in dashboard.Charts.Months)
                        {
                            table.Cell().AlignRight().Text(FormatCompact(month.BudgetTarget)).FontSize(7.5f).FontColor(muted);
                        }
                    });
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

    private static string Title(GroupOverviewResponse dashboard)
    {
        var title = string.Format(
            CultureInfo.InvariantCulture,
            "Période du {0:dd/MM/yyyy} au {1:dd/MM/yyyy}",
            dashboard.From.ToDateTime(TimeOnly.MinValue),
            dashboard.To.ToDateTime(TimeOnly.MinValue));

        return dashboard.InProgress
            ? title + string.Format(CultureInfo.InvariantCulture, " — en cours, chiffres arrêtés au {0:dd/MM/yyyy}", dashboard.AnalysisTo.ToDateTime(TimeOnly.MinValue))
            : title;
    }

    private static string Comparison(GroupOverviewResponse dashboard)
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "Comparé à N-1 du {0:dd/MM/yyyy} au {1:dd/MM/yyyy} et au budget des mois entiers ({2} jour(s) sur {3}, {4} % du temps écoulé)",
            dashboard.PreviousYearFrom.ToDateTime(TimeOnly.MinValue),
            dashboard.PreviousYearTo.ToDateTime(TimeOnly.MinValue),
            dashboard.Budget.ElapsedDays,
            dashboard.Budget.BudgetDays,
            dashboard.Budget.ElapsedSharePercent.ToString("N1", French));
    }

    private static string Scope(GroupOverviewResponse dashboard)
    {
        if (dashboard.HotelUnitCode is not null)
        {
            return "unité " + dashboard.HotelUnitCode;
        }

        return dashboard.IsGroupWide
            ? "groupe, " + dashboard.UnitCount + " unité(s)"
            : dashboard.UnitCount + " unité(s) de votre périmètre";
    }

    private static string Remark(GroupIndicator indicator)
    {
        return string.Join(" ", indicator.Notes);
    }

    private static string BudgetOrShare(GroupIndicator indicator)
    {
        if (indicator.BudgetAchievementPercent is { } achievement)
        {
            return FormatPercent(achievement) + " du budget";
        }

        return indicator.SharePercent is { } share ? FormatPercent(share) + " du CA" : string.Empty;
    }

    internal static string AlertTypeLabel(GroupOverviewAlertType type)
    {
        return type switch
        {
            GroupOverviewAlertType.UnclosedDays => "Journées non clôturées",
            GroupOverviewAlertType.PendingValidation => "Recettes en attente de validation",
            GroupOverviewAlertType.OverdueInvoices => "Factures de plus de 60 jours",
            GroupOverviewAlertType.BudgetBehind => "Budget en retard",
            GroupOverviewAlertType.RevenueDecline => "CA en baisse contre N-1",
            GroupOverviewAlertType.DsoAboveThreshold => "DSO au-dessus du seuil",
            GroupOverviewAlertType.CommittedOutflowAboveInflow => "Trésorerie sous tension",
            _ => type.ToString()
        };
    }

    private static string AlertScope(GroupOverviewAlert alert)
    {
        return alert.HotelUnitCode is null ? "Périmètre" : alert.HotelUnitCode + " · " + alert.HotelUnitName;
    }

    private static string UnitLabel(GroupOverviewUnitRow unit)
    {
        return unit.HotelUnitCode + " · " + unit.HotelUnitName + (unit.IsActive ? string.Empty : " (désactivée)");
    }

    private static string UnitLabel(KpiUnit unit)
    {
        return unit switch
        {
            KpiUnit.Currency => "DA",
            KpiUnit.Percentage => "%",
            KpiUnit.Nights => "nuitées",
            KpiUnit.Days => "jours",
            KpiUnit.Count => "nombre",
            KpiUnit.Score => "score",
            _ => string.Empty
        };
    }

    private static string Format(KpiUnit unit, decimal? value)
    {
        if (value is null)
        {
            return "—";
        }

        return unit switch
        {
            KpiUnit.Percentage => FormatPercent(value),
            KpiUnit.Count or KpiUnit.Nights => value.Value.ToString("N0", French),
            KpiUnit.Days => value.Value.ToString("N1", French) + " j",
            KpiUnit.Score or KpiUnit.Hours or KpiUnit.Ratio => value.Value.ToString("N1", French),
            _ => FormatAmount(value)
        };
    }

    private static string FormatAmount(decimal? value) => value is null ? "—" : value.Value.ToString("N2", French);

    private static string FormatCompact(decimal? value) => value is null ? "—" : value.Value.ToString("N0", French);

    private static string FormatPercent(decimal? value) => value is null ? "—" : value.Value.ToString("N1", French) + " %";

    private static string FormatVariance(decimal? value)
    {
        return value is null
            ? "—"
            : (value.Value > 0 ? "+" : string.Empty) + value.Value.ToString("N1", French) + " %";
    }
}
