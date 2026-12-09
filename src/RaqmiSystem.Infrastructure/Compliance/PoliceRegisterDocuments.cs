using System.Globalization;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RaqmiSystem.Application.Compliance;
using RaqmiSystem.Domain.Compliance;
using RaqmiSystem.Infrastructure.Documents;

namespace RaqmiSystem.Infrastructure.Compliance;

/// <summary>Une fiche, telle qu'elle s'imprime : la fiche de police et ce qui la situe.</summary>
internal sealed record PoliceFormLine(PoliceRecord Record, string? RoomNumber);

/// <summary>
/// Les pieces que produit le registre des voyageurs : la fiche individuelle imprimable, le
/// registre d'une journee (PDF et CSV) et l'etat recapitulatif de la taxe de sejour (CSV).
///
/// AUCUN CALCUL ICI : on imprime ce que le service a lu. Les seuls traitements sont de mise en
/// forme (dates jj/mm/aaaa, montants a deux decimales) et la neutralisation des cellules CSV qui
/// commenceraient par un signe de formule - un nom de famille « =HYPERLINK(...) » ne doit pas
/// s'executer dans le tableur de la direction.
/// </summary>
internal static class PoliceRegisterDocuments
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    private static readonly string MutedText = Colors.Grey.Darken2;

    private static readonly string RuleColor = Colors.Grey.Lighten1;

    // ------------------------------------------------------------- Fiche individuelle

    public static byte[] RenderForm(string establishment, PoliceFormLine line, DateTimeOffset printedAt)
    {
        QuestPdfInvoiceRenderer.ConfigureEngine();
        var record = line.Record;

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Margin(12, Unit.Millimetre);
                page.DefaultTextStyle(style => style.FontSize(9).FontFamily(Fonts.Lato));

                page.Header().Column(header =>
                {
                    header.Item().Text(establishment).FontSize(11).SemiBold();
                    header.Item().Text("FICHE INDIVIDUELLE DE POLICE").FontSize(14).Bold();
                    header.Item().Text($"Séjour {record.ReservationNumber}"
                        + (line.RoomNumber is null ? string.Empty : $" — chambre {line.RoomNumber}"))
                        .FontColor(MutedText);
                    header.Item().PaddingTop(4).LineHorizontal(0.75f).LineColor(RuleColor);
                });

                page.Content().PaddingTop(6).Column(column =>
                {
                    column.Spacing(3);

                    Field(column, "Nom", record.LastName.ToUpperInvariant());
                    Field(column, "Prénom(s)", record.FirstName);
                    Field(column, "Date de naissance", FormatDate(record.BirthDate));
                    Field(column, "Lieu de naissance", record.BirthPlace);
                    Field(column, "Nationalité", record.Nationality);
                    Field(column, "Profession", record.Profession);
                    Field(column, "Adresse habituelle", record.Residence);

                    column.Item().PaddingTop(4).Text("Pièce d'identité").SemiBold();
                    Field(column, "Nature", DescribeDocument(record.DocumentKind));
                    Field(column, "Numéro", record.DocumentNumber);
                    Field(column, "Délivrée le", record.DocumentIssuedOn is { } issued ? FormatDate(issued) : null);
                    Field(column, "Délivrée à / par", record.DocumentIssuedPlace);

                    column.Item().PaddingTop(4).Text("Séjour").SemiBold();
                    Field(column, "Venant de", record.ComingFrom);
                    Field(column, "Se rendant à", record.GoingTo);
                    Field(column, "Date d'arrivée", FormatDate(record.ArrivedOn));
                    Field(column, "Date de départ", record.DepartedOn is { } departed ? FormatDate(departed) : null);

                    if (record.IsCancelled)
                    {
                        column.Item().PaddingTop(6).Text($"FICHE ANNULÉE — {record.CancellationReason}")
                            .Bold().FontColor(Colors.Red.Darken2);
                    }

                    column.Item().PaddingTop(18).Row(row =>
                    {
                        row.RelativeItem().Text("Signature du voyageur :");
                        row.RelativeItem().Text("Cachet de l'établissement :");
                    });
                });

                page.Footer().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontSize(7).FontColor(MutedText));
                    text.Span($"Imprimée le {FormatDate(DateOnly.FromDateTime(printedAt.UtcDateTime))}");

                    if (record.AmendmentCount > 0)
                    {
                        text.Span($" — fiche rectifiée {record.AmendmentCount} fois");
                    }
                });
            });
        }).WithMetadata(new DocumentMetadata
        {
            Title = $"Fiche de police — séjour {record.ReservationNumber}",
            Creator = "Raqmi System",
            Producer = "Raqmi System"
        }).GeneratePdf();
    }

    // ------------------------------------------------------------ Registre du jour

    public static byte[] RenderDailyRegister(
        string establishment,
        string hotelUnitCode,
        DateOnly day,
        IReadOnlyList<PoliceFormLine> lines,
        DateTimeOffset printedAt)
    {
        QuestPdfInvoiceRenderer.ConfigureEngine();

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(10, Unit.Millimetre);
                page.DefaultTextStyle(style => style.FontSize(7.5f).FontFamily(Fonts.Lato));

                page.Header().Column(header =>
                {
                    header.Item().Text($"{establishment} ({hotelUnitCode})").FontSize(11).SemiBold();
                    header.Item().Text($"REGISTRE DES VOYAGEURS — arrivées du {FormatDate(day)}").FontSize(13).Bold();
                    header.Item().Text($"{lines.Count(line => !line.Record.IsCancelled)} fiche(s) valide(s)"
                        + $", {lines.Count(line => line.Record.IsCancelled)} annulée(s)").FontColor(MutedText);
                    header.Item().PaddingTop(3).LineHorizontal(0.75f).LineColor(RuleColor);
                });

                page.Content().PaddingTop(4).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(22);
                        columns.RelativeColumn(1.1f);
                        columns.RelativeColumn(2.2f);
                        columns.RelativeColumn(1.8f);
                        columns.RelativeColumn(1.1f);
                        columns.RelativeColumn(1.6f);
                        columns.RelativeColumn(2f);
                        columns.RelativeColumn(1.6f);
                        columns.RelativeColumn(1.6f);
                        columns.RelativeColumn(0.9f);
                    });

                    table.Header(row =>
                    {
                        foreach (var title in new[]
                                 {
                                     "N°", "Chambre", "Nom et prénom(s)", "Naissance (date, lieu)", "Nationalité",
                                     "Pièce (nature, n°)", "Adresse habituelle", "Venant de", "Se rendant à", "Départ"
                                 })
                        {
                            row.Cell().Background(Colors.Grey.Lighten3).Padding(2).Text(title).SemiBold();
                        }
                    });

                    var index = 0;

                    foreach (var line in lines)
                    {
                        index++;
                        var record = line.Record;
                        var name = $"{record.LastName.ToUpperInvariant()} {record.FirstName}";

                        if (record.IsCancelled)
                        {
                            name += " (ANNULÉE)";
                        }

                        Cell(table, index.ToString(CultureInfo.InvariantCulture));
                        Cell(table, line.RoomNumber);
                        Cell(table, name);
                        Cell(table, $"{FormatDate(record.BirthDate)}, {record.BirthPlace ?? "—"}");
                        Cell(table, record.Nationality);
                        Cell(table, $"{DescribeDocument(record.DocumentKind)} {record.DocumentNumber}");
                        Cell(table, record.Residence);
                        Cell(table, record.ComingFrom);
                        Cell(table, record.GoingTo);
                        Cell(table, record.DepartedOn is { } departed ? FormatDate(departed) : null);
                    }
                });

                page.Footer().Row(row =>
                {
                    row.RelativeItem().Text($"Édité le {FormatDate(DateOnly.FromDateTime(printedAt.UtcDateTime))}")
                        .FontSize(7).FontColor(MutedText);
                    row.RelativeItem().AlignRight().Text(text =>
                    {
                        text.DefaultTextStyle(style => style.FontSize(7).FontColor(MutedText));
                        text.Span("Page ");
                        text.CurrentPageNumber();
                        text.Span(" / ");
                        text.TotalPages();
                    });
                });
            });
        }).WithMetadata(new DocumentMetadata
        {
            Title = $"Registre des voyageurs {hotelUnitCode} {day:yyyy-MM-dd}",
            Creator = "Raqmi System",
            Producer = "Raqmi System"
        }).GeneratePdf();
    }

    public static byte[] DailyRegisterCsv(IReadOnlyList<PoliceFormLine> lines)
    {
        var csv = new StringBuilder();
        Row(csv,
            "Séjour", "Chambre", "Nom", "Prénom(s)", "Date de naissance", "Lieu de naissance", "Nationalité",
            "Profession", "Pièce", "Numéro de pièce", "Délivrée le", "Délivrée à / par", "Adresse habituelle",
            "Venant de", "Se rendant à", "Arrivée", "Départ", "Exonération taxe", "Annulée", "Motif d'annulation");

        foreach (var line in lines)
        {
            var record = line.Record;
            Row(csv,
                record.ReservationNumber, line.RoomNumber, record.LastName, record.FirstName,
                FormatDate(record.BirthDate), record.BirthPlace, record.Nationality, record.Profession,
                DescribeDocument(record.DocumentKind), record.DocumentNumber,
                record.DocumentIssuedOn is { } issued ? FormatDate(issued) : null, record.DocumentIssuedPlace,
                record.Residence, record.ComingFrom, record.GoingTo, FormatDate(record.ArrivedOn),
                record.DepartedOn is { } departed ? FormatDate(departed) : null, record.TaxExemptionReason,
                record.IsCancelled ? "oui" : "non", record.CancellationReason);
        }

        return Encode(csv);
    }

    // --------------------------------------------------- Etat de la taxe de sejour

    public static byte[] DeclarationCsv(TouristTaxDeclarationResponse declaration)
    {
        var csv = new StringBuilder();
        Row(csv, "État récapitulatif de la taxe de séjour");
        Row(csv, "Période", $"{FormatDate(declaration.From)} au {FormatDate(declaration.To)}");
        Row(csv, "Fondement", declaration.LegalReference);
        Row(csv);
        Row(csv,
            "Unité", "Mois de collecte", "Classement", "Séjours", "Personnes taxées", "Personnes exonérées",
            "Nuitées taxées", "Montant brut (DA)", "Réduction familiale (DA)", "Taxe collectée (DA)",
            "À reverser au plus tard le");

        foreach (var row in declaration.Rows)
        {
            Row(csv,
                row.HotelUnitCode,
                $"{row.Month:00}/{row.Year}",
                row.Classification is { } classification ? AlgerianTouristTaxScale.Describe(classification) : null,
                Count(row.Stays), Count(row.TaxablePersons), Count(row.ExemptPersons), Count(row.PersonNights),
                Money(row.GrossAmount), Money(row.ReductionAmount), Money(row.Amount),
                FormatDate(row.PaymentDueOn));
        }

        Row(csv,
            "TOTAL", null, null, Count(declaration.Stays), null, null, Count(declaration.PersonNights),
            Money(declaration.GrossAmount), Money(declaration.ReductionAmount), Money(declaration.Amount), null);

        return Encode(csv);
    }

    // ---------------------------------------------------------------------- Outils

    public static string DescribeDocument(IdentityDocumentKind kind) => kind switch
    {
        IdentityDocumentKind.CarteIdentite => "Carte d'identité",
        IdentityDocumentKind.Passeport => "Passeport",
        IdentityDocumentKind.PermisConduire => "Permis de conduire",
        IdentityDocumentKind.TitreSejour => "Titre de séjour",
        _ => "Autre pièce"
    };

    private static void Field(ColumnDescriptor column, string label, string? value)
    {
        column.Item().Row(row =>
        {
            row.ConstantItem(105).Text(label + " :").FontColor(MutedText);
            row.RelativeItem().Text(string.IsNullOrWhiteSpace(value) ? "—" : value);
        });
    }

    private static void Cell(TableDescriptor table, string? value) =>
        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(2)
            .Text(string.IsNullOrWhiteSpace(value) ? "—" : value);

    private static string FormatDate(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Money(decimal amount) => amount.ToString("0.00", French);

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void Row(StringBuilder csv, params string?[] cells)
    {
        csv.AppendJoin(';', cells.Select(Escape)).Append("\r\n");
    }

    /// <summary>
    /// Une cellule commencant par =, +, -, @, tabulation ou retour chariot est prefixee d'une
    /// apostrophe : le tableur l'affiche, il ne l'execute pas.
    /// </summary>
    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([';', '"', '\n', '\r']) >= 0
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
    }

    /// <summary>UTF-8 avec BOM : sans lui, Excel ouvre les accents en desordre.</summary>
    private static byte[] Encode(StringBuilder csv) =>
        [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
}
