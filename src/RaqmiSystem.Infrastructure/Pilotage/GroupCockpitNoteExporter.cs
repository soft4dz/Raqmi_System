using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Kpi;
using RaqmiSystem.Infrastructure.Documents;

namespace RaqmiSystem.Infrastructure.Pilotage;

/// <summary>
/// La « Note du comité » : le cockpit du PDG rendu sur UNE page A4 paysage (QuestPDF) - les quatre
/// chiffres-cles avec leurs barres de comparaison dessinees, l'atterrissage, la carte des unites,
/// les faits marquants, les decisions en attente, la periode et le perimetre. Le modele recu est
/// DEJA filtre par droits et par perimetre : l'exporteur n'ajoute ni ne recalcule rien.
///
/// UNE PAGE, toujours : le contenu est mis a l'echelle de la page (ScaleToFit) et la carte des
/// unites est limitee a <see cref="MaxHeatRows"/> lignes (les suivantes sont comptees).
/// </summary>
public sealed class GroupCockpitNoteExporter : IGroupCockpitNoteExporter
{
    public const int MaxHeatRows = 14;

    private const string Primary = "#073B78";
    private const string Accent = "#07767D";
    private const string AccentSoft = "#8CC4C7";
    private const string Track = "#E6E9EE";
    private const string Muted = "#5B6472";
    private const string Rule = "#D5DAE1";
    private const string GoodFill = "#DCF2E3";
    private const string GoodText = "#1E7A3E";
    private const string WatchFill = "#FCEFD2";
    private const string WatchText = "#9A6200";
    private const string BadFill = "#F9DEDC";
    private const string BadText = "#B3261E";
    private const string NeutralFill = "#EEF0F3";

    public GroupCockpitNoteExporter()
    {
        QuestPdfInvoiceRenderer.ConfigureEngine();
    }

    public GroupCockpitNoteFile Render(GroupCockpitResponse cockpit, DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(cockpit);

        var bytes = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(22);
                page.DefaultTextStyle(style => style.FontSize(8.5f).FontColor("#1F2733"));

                page.Content().ScaleToFit().Column(column =>
                {
                    column.Spacing(9);
                    column.Item().Element(header => Header(header, cockpit));
                    column.Item().Text("L'essentiel — réalisé vs budget (trait noir) et N-1 (trait gris)").FontSize(8).FontColor(Muted);
                    column.Item().Row(row =>
                    {
                        row.Spacing(8);

                        foreach (var headline in cockpit.Headlines)
                        {
                            row.RelativeItem().Element(card => HeadlineCard(card, headline, cockpit.PreviousYearFrom.Year));
                        }
                    });

                    column.Item().Row(row =>
                    {
                        row.Spacing(8);
                        row.RelativeItem(1.35f).Element(card => LandingCard(card, cockpit));
                        row.RelativeItem(1f).Element(card => HeatmapCard(card, cockpit));
                    });

                    column.Item().Row(row =>
                    {
                        row.Spacing(8);
                        row.RelativeItem().Element(card => HighlightsCard(card, cockpit));
                        row.RelativeItem().Element(card => DecisionsCard(card, cockpit));
                    });
                });

                page.Footer().Row(row =>
                {
                    row.RelativeItem().Text(string.Format(
                        CockpitFormat.French,
                        "Raqmi System · Note du comité · {0} · généré le {1:dd/MM/yyyy à HH:mm} (heure d'Alger)",
                        Scope(cockpit),
                        Application.Common.BusinessClock.ToBusinessTime(generatedAt))).FontSize(7).FontColor(Muted);
                    row.ConstantItem(60).AlignRight().Text("Page 1 / 1").FontSize(7).FontColor(Muted);
                });
            });
        }).GeneratePdf();

        var fileName = string.Format(
            CultureInfo.InvariantCulture,
            "note-comite-{0}-{1:yyyy-MM-dd}{2}.pdf",
            cockpit.Period switch { CockpitPeriodKind.Quarter => "trimestre", CockpitPeriodKind.Year => "annee", _ => "mois" },
            cockpit.From.ToDateTime(TimeOnly.MinValue),
            cockpit.HotelUnitCode is null ? string.Empty : "-" + cockpit.HotelUnitCode.ToLowerInvariant());

        return new GroupCockpitNoteFile(fileName, "application/pdf", bytes);
    }

    // ------------------------------------------------------------------ En-tete

    private static void Header(IContainer container, GroupCockpitResponse cockpit)
    {
        container.Row(row =>
        {
            row.RelativeItem().Column(column =>
            {
                column.Item().Text("Note du comité — " + Title(cockpit)).FontSize(15).Bold().FontColor(Primary);
                column.Item().Text(Subtitle(cockpit)).FontColor(Muted);
            });
            row.ConstantItem(220).AlignRight().AlignMiddle().Text(Scope(cockpit)).FontColor(Muted);
        });
    }

    /// <summary>« Groupe — Décembre 2026 », ou l'unite filtree.</summary>
    public static string Title(GroupCockpitResponse cockpit)
    {
        ArgumentNullException.ThrowIfNull(cockpit);

        var who = cockpit.HotelUnitCode ?? (cockpit.IsGroupWide ? "Groupe" : "Périmètre");
        return who + " — " + CockpitFormat.MonthTitle(cockpit.Period, cockpit.From);
    }

    public static string Subtitle(GroupCockpitResponse cockpit)
    {
        ArgumentNullException.ThrowIfNull(cockpit);

        return string.Format(
            CockpitFormat.French,
            "{0} au {1:dd/MM} · {2} unité{3} · comparé au budget et à {4}",
            cockpit.InProgress ? "Arrêté" : "Clos",
            cockpit.AnalysisTo.ToDateTime(TimeOnly.MinValue),
            cockpit.UnitCount,
            cockpit.UnitCount > 1 ? "s" : string.Empty,
            cockpit.PreviousYearFrom.Year);
    }

    private static string Scope(GroupCockpitResponse cockpit) =>
        cockpit.HotelUnitCode is not null
            ? "Unité " + cockpit.HotelUnitCode
            : cockpit.IsGroupWide ? "Groupe entier" : "Périmètre du compte";

    // ------------------------------------------------------------------ Chiffres-cles

    private static void HeadlineCard(IContainer container, CockpitHeadline headline, int previousYear)
    {
        Card(container).Column(column =>
        {
            column.Spacing(3);
            column.Item().Text(headline.Code == CockpitHeadlineCodes.CashDays ? headline.Label + " (en jours)" : headline.Label).FontColor(Muted);
            column.Item().Text(FormatValue(headline)).FontSize(16).Bold().FontColor(Primary);
            column.Item().PaddingVertical(2).Element(bar => BulletBar(bar, headline));
            column.Item().Text(text =>
            {
                foreach (var (part, color) in DetailLine(headline, previousYear))
                {
                    text.Span(part).FontColor(color).FontSize(7.5f);
                }
            });
        });
    }

    /// <summary>
    /// La barre de comparaison : piste grise, part pleine = realise, trait noir = cible, trait gris =
    /// N-1, sur l'echelle commune rendue par le serveur.
    /// </summary>
    private static void BulletBar(IContainer container, CockpitHeadline headline)
    {
        container.Height(12).Layers(layers =>
        {
            layers.PrimaryLayer().AlignMiddle().Height(8).Background(Track);

            if (headline.ScaleMax <= 0m)
            {
                return;
            }

            var fill = headline.Code == CockpitHeadlineCodes.CashDays && headline.Tone is CockpitTone.Watch or CockpitTone.Bad
                ? "#D99A1E"
                : Accent;

            if (headline.Value is { } value && value > 0m)
            {
                layers.Layer().AlignMiddle().Height(8).Element(bar => Segment(bar, Ratio(value, headline.ScaleMax), fill));
            }

            if (headline.PreviousYearValue is { } before)
            {
                layers.Layer().Element(tick => Tick(tick, Ratio(before, headline.ScaleMax), "#9AA3AF"));
            }

            if (headline.Target is { } target)
            {
                layers.Layer().Element(tick => Tick(tick, Ratio(target, headline.ScaleMax), "#111111"));
            }
        });
    }

    private static void Segment(IContainer container, float ratio, string color)
    {
        container.Row(row =>
        {
            if (ratio > 0f)
            {
                row.RelativeItem(ratio).Background(color);
            }

            if (ratio < 1f)
            {
                row.RelativeItem(1f - ratio);
            }
        });
    }

    private static void Tick(IContainer container, float ratio, string color)
    {
        container.Row(row =>
        {
            if (ratio > 0f)
            {
                row.RelativeItem(ratio);
            }

            row.ConstantItem(2).Background(color);

            if (ratio < 1f)
            {
                row.RelativeItem(1f - ratio);
            }
        });
    }

    private static float Ratio(decimal value, decimal scale) =>
        scale <= 0m ? 0f : (float)Math.Clamp(value / scale, 0m, 1m);

    private static string FormatValue(CockpitHeadline headline)
    {
        if (headline.Value is null)
        {
            return "—";
        }

        return headline.Unit switch
        {
            KpiUnit.Days => CockpitFormat.Days(headline.Value),
            _ when headline.Code == CockpitHeadlineCodes.Revenue => CockpitFormat.Amount(headline.Value),
            _ => CockpitFormat.Number(headline.Value)
        };
    }

    /// <summary>La ligne du bas d'une carte : l'ecart a la cible (teinte) puis le complement.</summary>
    public static IReadOnlyList<(string Text, string Color)> DetailLine(CockpitHeadline headline, int previousYear)
    {
        ArgumentNullException.ThrowIfNull(headline);

        if (headline.Withheld || headline.Value is null)
        {
            return [(headline.Notes.FirstOrDefault() ?? "Donnée manquante.", Muted)];
        }

        var parts = new List<(string, string)>();

        if (headline.Code == CockpitHeadlineCodes.CashDays)
        {
            parts.Add(("de charges couvertes", Muted));
            parts.Add((" · DSO " + CockpitFormat.Days(headline.DsoDays), Muted));
            return parts;
        }

        if (headline.TargetGapPercent is { } gap)
        {
            parts.Add((CockpitFormat.SignedPercent(gap, 1) + " vs budget", gap >= 0m ? GoodText : BadText));
        }
        else
        {
            parts.Add(("pas de cible", Muted));
        }

        if (headline.Code == CockpitHeadlineCodes.GopPar && headline.MarginPercent is { } margin)
        {
            parts.Add((" · marge " + CockpitFormat.Percent(margin), Muted));
        }
        else if (headline.Code == CockpitHeadlineCodes.RevPar)
        {
            parts.Add((string.Format(CockpitFormat.French, " · Occ. {0} × ADR {1}", CockpitFormat.Percent(headline.OccupancyRatePercent), CockpitFormat.Number(headline.Adr)), Muted));
        }
        else
        {
            parts.Add((string.Format(CockpitFormat.French, " · {0} vs {1}", CockpitFormat.SignedPercent(headline.PreviousYearChangePercent), previousYear), Muted));
        }

        return parts;
    }

    // ------------------------------------------------------------------ Atterrissage

    private static void LandingCard(IContainer container, GroupCockpitResponse cockpit)
    {
        var landing = cockpit.Landing;
        var bars = new (string Label, decimal? Value, string Style)[]
        {
            ("Réalisé", landing.Realised, "solid"),
            ("Déjà réservé", landing.OnTheBooks, "soft"),
            ("À capter", landing.ToCapture, "outline"),
            ("Budget", landing.Budget, "budget")
        };

        var max = bars.Select(bar => bar.Value ?? 0m).DefaultIfEmpty(0m).Max();

        Card(container).Column(column =>
        {
            column.Spacing(4);
            column.Item().Text(PeriodNoun(cockpit.Period) + " — où finira-t-on ?").Bold().FontColor(Primary);
            column.Item().Height(92).Row(row =>
            {
                row.Spacing(14);

                foreach (var bar in bars)
                {
                    row.RelativeItem().Column(item =>
                    {
                        var height = max <= 0m || bar.Value is null ? 0f : (float)Math.Max(1m, 70m * bar.Value.Value / max);

                        item.Item().Height(72).AlignBottom().Height(Math.Max(height, 0.5f)).Element(shape => bar.Style switch
                        {
                            "solid" => shape.Background(Accent),
                            "soft" => shape.Background(AccentSoft),
                            "outline" => shape.Border(1).BorderColor(Accent),
                            _ => shape.Background(NeutralFill).Border(1).BorderColor("#8A93A0")
                        });
                        item.Item().AlignCenter().Text(CockpitFormat.Amount(bar.Value)).Bold().FontSize(8);
                        item.Item().AlignCenter().Text(bar.Label).FontColor(Muted).FontSize(7);
                    });
                }
            });

            column.Item().Text(text =>
            {
                text.Span("Atterrissage probable ").FontColor(Muted);
                text.Span(CockpitFormat.Amount(landing.Landing)).Bold();
                text.Span(" (" + CockpitFormat.SignedPercent(landing.LandingGapPercent, 1) + " vs budget)")
                    .FontColor(landing.LandingGapPercent is null ? Muted : landing.LandingGapPercent >= 0m ? GoodText : BadText);
                text.Span(" · rythme de réservation " + CockpitFormat.SignedPercent(landing.PacePercent, 1) + " vs " + landing.PreviousYear.ToString(CultureInfo.InvariantCulture)).FontColor(Muted);
            });
            column.Item().Text("Déjà réservé : hébergement seul (réservations fermes, tarifs figés). À capter : rythme des 28 derniers jours sur les jours restants, moins le déjà réservé.")
                .FontSize(6.5f).FontColor(Muted);
        });
    }

    private static string PeriodNoun(CockpitPeriodKind period) => period switch
    {
        CockpitPeriodKind.Quarter => "Atterrissage du trimestre",
        CockpitPeriodKind.Year => "Atterrissage de l'année",
        _ => "Atterrissage du mois"
    };

    // ------------------------------------------------------------------ Carte des unites

    private static void HeatmapCard(IContainer container, GroupCockpitResponse cockpit)
    {
        var rows = cockpit.Heatmap.Take(MaxHeatRows).ToArray();

        Card(container).Column(column =>
        {
            column.Spacing(4);
            column.Item().Text("Carte des unités — écart au budget").Bold().FontColor(Primary);
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(1.3f);

                    for (var index = 0; index < 5; index++)
                    {
                        columns.RelativeColumn();
                    }
                });

                table.Header(header =>
                {
                    header.Cell().Text(string.Empty);

                    foreach (var title in new[] { "CA", "RevPAR", "GOP", "Cash", "Saisie" })
                    {
                        header.Cell().AlignCenter().Text(title).FontSize(7).FontColor(Muted);
                    }
                });

                foreach (var row in rows)
                {
                    table.Cell().AlignMiddle().Text(row.HotelUnitCode).Bold().FontSize(7.5f);

                    foreach (var cell in new[] { row.Revenue, row.RevPar, row.Gop, row.Cash, row.Entry })
                    {
                        var (fill, color) = ToneColors(cell.Tone);
                        table.Cell().Padding(1.5f).Background(fill).PaddingVertical(2).AlignCenter().Text(cell.Text).FontSize(7.5f).FontColor(color);
                    }
                }
            });

            if (cockpit.Heatmap.Count > rows.Length)
            {
                column.Item().Text(string.Format(CockpitFormat.French, "… et {0} autre(s) unité(s).", cockpit.Heatmap.Count - rows.Length)).FontSize(7).FontColor(Muted);
            }

            if (rows.Length == 0)
            {
                column.Item().Text("Aucune unité dans le périmètre.").FontColor(Muted);
            }

            column.Item().Text("Vert ≥ 0 % · ambre de 0 à −10 % · rouge < −10 %. Cash = DSO de l'unité ; Saisie = journées non clôturées. GOP non attribuable à une unité.")
                .FontSize(6.5f).FontColor(Muted);
        });
    }

    private static (string Fill, string Text) ToneColors(CockpitTone tone) => tone switch
    {
        CockpitTone.Good => (GoodFill, GoodText),
        CockpitTone.Watch => (WatchFill, WatchText),
        CockpitTone.Bad => (BadFill, BadText),
        _ => (NeutralFill, Muted)
    };

    // ------------------------------------------------------------------ Faits et decisions

    private static void HighlightsCard(IContainer container, GroupCockpitResponse cockpit)
    {
        Card(container).Column(column =>
        {
            column.Spacing(3);
            column.Item().Text("Faits marquants").Bold().FontColor(Primary);

            if (cockpit.Highlights.Count == 0)
            {
                column.Item().Text("Aucun fait marquant sur la période.").FontColor(Muted);
            }

            foreach (var highlight in cockpit.Highlights)
            {
                var color = highlight.Severity switch
                {
                    CockpitSeverity.Critical => BadText,
                    CockpitSeverity.Attention => WatchText,
                    _ => Accent
                };

                column.Item().Row(row =>
                {
                    row.ConstantItem(9).Text("●").FontColor(color).FontSize(7);
                    row.RelativeItem().Text(highlight.Text);
                });
            }
        });
    }

    private static void DecisionsCard(IContainer container, GroupCockpitResponse cockpit)
    {
        Card(container).Column(column =>
        {
            column.Spacing(3);
            column.Item().Text("Décisions en attente").Bold().FontColor(Primary);

            if (cockpit.Decisions.Count == 0)
            {
                column.Item().Text("Rien n'attend de décision.").FontColor(Muted);
            }

            foreach (var decision in cockpit.Decisions.Take(8))
            {
                column.Item().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(2).Row(row =>
                {
                    row.RelativeItem().Text(decision.Label);
                    row.ConstantItem(70).AlignRight().Text(decision.ActionLabel + " →").FontColor(Accent);
                });
            }

            if (cockpit.Decisions.Count > 8)
            {
                column.Item().Text(string.Format(CockpitFormat.French, "… et {0} autre(s).", cockpit.Decisions.Count - 8)).FontColor(Muted).FontSize(7);
            }
        });
    }

    private static IContainer Card(IContainer container) =>
        container.Border(0.75f).BorderColor(Rule).Background(Colors.White).Padding(8);
}
