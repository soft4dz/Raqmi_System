using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using RaqmiSystem.Application.Treasury;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Sessions de caisse (P1-13), onglet 60.
///
/// L'ECRAN NE FAIT FOI DE RIEN. Le theorique, l'ecart, le seuil, le refus d'une cloture sans
/// justification et l'interdiction de valider sa propre session sont tenus par le serveur ;
/// l'ecran les affiche et rend le refus tel quel. Les boutons desactives selon les cles ne sont
/// qu'un confort.
///
/// L'ETAT DE CAISSE IMPRIME est construit a partir de la reponse du serveur (session, lignes par
/// mode, encaissements), jamais recalcule ici.
/// </summary>
public partial class CashSessionView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    private CashSessionDetailResponse? current;

    private CashSessionDetailResponse? selectedDetail;

    private CashRegisterResponse? editedRegister;

    public CashSessionView()
    {
        InitializeComponent();
        FromPicker.SelectedDate = DateTime.Today.AddDays(-7);
        ToPicker.SelectedDate = DateTime.Today;
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        current = null;
        selectedDetail = null;
        editedRegister = null;
        OpenRegisterBox.ItemsSource = null;
        SessionsGrid.ItemsSource = null;
        RegistersGrid.ItemsSource = null;
        CurrentLinesGrid.ItemsSource = null;
        CurrentReceiptsGrid.ItemsSource = null;
        DetailLinesGrid.ItemsSource = null;
        DetailHeaderText.Text = "Sélectionnez une session.";
        DetailJustificationText.Text = string.Empty;
        ClearCloseForm();
        ClearRegisterForm();
        ShowCurrent(null);
    }

    public Task LoadAsync() => Run(LoadInnerAsync);

    private async Task Run(Func<Task> action)
    {
        if (context?.CurrentUserId is null || busy)
        {
            return;
        }

        busy = true;
        IsEnabled = false;

        try
        {
            await context.RunAsync(action);
        }
        finally
        {
            busy = false;
            IsEnabled = true;
            ApplyPermissions();
        }
    }

    private void ApplyPermissions()
    {
        var operate = context?.HasPermission(PermissionCatalog.CashSessionOperate) == true;
        var validate = context?.HasPermission(PermissionCatalog.CashSessionValidate) == true;
        var manage = context?.HasPermission(PermissionCatalog.CashRegisterManage) == true;

        OpenSessionButton.IsEnabled = operate;
        CloseSessionButton.IsEnabled = operate && current is not null;
        ValidatePanel.Visibility = validate ? Visibility.Visible : Visibility.Collapsed;
        ValidateButton.IsEnabled = validate && selectedDetail?.Session.Status == CashSessionStatus.Closed;
        RegisterFormPanel.IsEnabled = manage;
        RegistersTab.Visibility = manage ? Visibility.Visible : Visibility.Collapsed;
        MyRegisterTab.Visibility = operate ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    // ------------------------------------------------------------------ chargement

    private async Task LoadInnerAsync()
    {
        var token = generation;
        var operate = context!.HasPermission(PermissionCatalog.CashSessionOperate);

        var registers = await context.ApiClient.GetCashRegistersAsync(context.ApiBaseUrl, includeInactive: true);
        var mine = operate ? await context.ApiClient.GetCurrentCashSessionAsync(context.ApiBaseUrl) : null;

        var from = DateOnly.FromDateTime(FromPicker.SelectedDate ?? DateTime.Today.AddDays(-7));
        var to = DateOnly.FromDateTime(ToPicker.SelectedDate ?? DateTime.Today);
        var sessions = await context.ApiClient.GetCashSessionsAsync(context.ApiBaseUrl, from, to);

        if (token != generation)
        {
            return;
        }

        RegistersGrid.ItemsSource = registers;
        OpenRegisterBox.ItemsSource = registers
            .Where(register => register.IsActive && register.OpenSessionId is null)
            .Select(register => new RegisterOption(register, $"{register.HotelUnitCode} · {register.Code} — {register.Label}"))
            .ToList();

        SessionsGrid.ItemsSource = sessions;
        MetricToValidateText.Text = sessions.Count(session => session.Status == CashSessionStatus.Closed)
            .ToString(CultureInfo.CurrentCulture);

        ShowCurrent(mine);
    }

    private void ShowCurrent(CashSessionDetailResponse? session)
    {
        current = session;

        if (session is null)
        {
            OpenPanel.Visibility = Visibility.Visible;
            CurrentPanel.Visibility = Visibility.Collapsed;
            MetricMyRegisterText.Text = "Fermée";
            MetricFloatText.Text = "—";
            MetricExpectedCashText.Text = "—";
            return;
        }

        OpenPanel.Visibility = Visibility.Collapsed;
        CurrentPanel.Visibility = Visibility.Visible;

        var s = session.Session;
        CurrentTitleText.Text = $"Caisse {s.CashRegisterCode} — {s.CashRegisterLabel}";
        CurrentCaptionText.Text =
            $"Ouverte le {s.OpenedAt.ToLocalTime():dd/MM/yyyy à HH:mm} par {s.CashierUserName}, fond de caisse {Money(s.OpeningFloat)}."
            + (session.DraftReceiptCount > 0
                ? $" {session.DraftReceiptCount} encaissement(s) en brouillon : confirmez-les ou annulez-les avant de clôturer."
                : string.Empty);

        CurrentLinesGrid.ItemsSource = session.Lines;
        CurrentReceiptsGrid.ItemsSource = session.Receipts;

        MetricMyRegisterText.Text = s.CashRegisterCode;
        MetricFloatText.Text = Money(s.OpeningFloat);
        MetricExpectedCashText.Text = Money(session.Lines.FirstOrDefault(line => line.Method == PaymentMethod.Cash)?.Expected ?? s.OpeningFloat);
    }

    // ------------------------------------------------------------------ ma caisse

    private async void OpenSessionClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (OpenRegisterBox.SelectedItem is not RegisterOption option)
        {
            context!.SetStatus("Choisissez une caisse.", true);
            return;
        }

        if (!TryReadDecimal(OpeningFloatBox.Text, out var openingFloat))
        {
            context!.SetStatus("Le fond de caisse doit être un montant.", true);
            return;
        }

        await context!.ApiClient.OpenCashSessionAsync(
            context.ApiBaseUrl,
            new OpenCashSessionRequest(option.Register.Id, openingFloat));

        OpeningFloatBox.Clear();
        context.SetStatus("Caisse ouverte.");
        await LoadInnerAsync();
    });

    private async void CloseSessionClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (current is null)
        {
            return;
        }

        var counts = new List<CashCountRequest>();

        if (!TryAddCount(counts, PaymentMethod.Cash, CountCashBox.Text, required: true)
            || !TryAddCount(counts, PaymentMethod.Card, CountCardBox.Text, required: false)
            || !TryAddCount(counts, PaymentMethod.Cheque, CountChequeBox.Text, required: false)
            || !TryAddCount(counts, PaymentMethod.BankTransfer, CountTransferBox.Text, required: false))
        {
            context!.SetStatus("Chaque montant compté doit être un nombre ; les espèces sont obligatoires.", true);
            return;
        }

        var confirm = MessageBox.Show(
            "La clôture est définitive : la session et ses encaissements seront figés. Clôturer la caisse ?",
            "Clôturer ma caisse",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var closed = await context!.ApiClient.CloseCashSessionAsync(
            context.ApiBaseUrl,
            current.Session.Id,
            new CloseCashSessionRequest(counts, JustificationBox.Text));

        ClearCloseForm();
        context.SetStatus($"Caisse clôturée. Écart total : {Money(closed.Session.TotalVariance ?? 0m)}. Elle attend la validation d'un responsable.");
        selectedDetail = closed;
        ShowDetail(closed);
        await LoadInnerAsync();
    });

    private static bool TryAddCount(List<CashCountRequest> counts, PaymentMethod method, string text, bool required)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return !required;
        }

        if (!TryReadDecimal(text, out var value))
        {
            return false;
        }

        counts.Add(new CashCountRequest(method, value));
        return true;
    }

    // ------------------------------------------------------------------ sessions

    private async void SessionsGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SessionsGrid.SelectedItem is not CashSessionResponse session || busy)
        {
            return;
        }

        await Run(async () =>
        {
            var detail = await context!.ApiClient.GetCashSessionAsync(context.ApiBaseUrl, session.Id);
            selectedDetail = detail;
            ShowDetail(detail);
        });
    }

    private void ShowDetail(CashSessionDetailResponse detail)
    {
        var s = detail.Session;
        DetailHeaderText.Text =
            $"{s.HotelUnitCode} · caisse {s.CashRegisterCode} · {s.CashierUserName} · {s.BusinessDate:dd/MM/yyyy} · "
            + $"{CashSessionLabels.Describe(s.Status)} · fond {Money(s.OpeningFloat)}"
            + (s.VarianceThreshold is { } threshold ? $" · seuil {Money(threshold)}" : string.Empty);

        DetailLinesGrid.ItemsSource = detail.Lines;

        var parts = new List<string>();

        if (s.Justification is not null)
        {
            parts.Add($"Justification : {s.Justification}");
        }

        if (s.ValidatedBy is not null)
        {
            parts.Add($"Validée par {s.ValidatedBy} le {s.ValidatedAt?.ToLocalTime():dd/MM/yyyy HH:mm}"
                + (s.ValidationNotes is null ? "." : $" — {s.ValidationNotes}"));
        }

        DetailJustificationText.Text = string.Join(Environment.NewLine, parts);
        ApplyPermissions();
    }

    private async void ValidateClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (selectedDetail is null)
        {
            context!.SetStatus("Sélectionnez une session close.", true);
            return;
        }

        var validated = await context!.ApiClient.ValidateCashSessionAsync(
            context.ApiBaseUrl,
            selectedDetail.Session.Id,
            new ValidateCashSessionRequest(ValidationNotesBox.Text));

        ValidationNotesBox.Clear();
        selectedDetail = validated;
        ShowDetail(validated);
        context.SetStatus("Clôture validée.");
        await LoadInnerAsync();
    });

    // ------------------------------------------------------------------ caisses

    private void RegistersGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RegistersGrid.SelectedItem is not CashRegisterResponse register)
        {
            return;
        }

        editedRegister = register;
        RegisterFormTitle.Text = $"Caisse {register.Code}";
        RegisterUnitBox.Text = register.HotelUnitCode;
        RegisterCodeBox.Text = register.Code;
        RegisterUnitBox.IsEnabled = RegisterCodeBox.IsEnabled = false;
        RegisterLabelBox.Text = register.Label;
        RegisterThresholdBox.Text = register.VarianceThreshold.ToString("0.00", CultureInfo.CurrentCulture);
        RegisterActiveBox.IsChecked = register.IsActive;
    }

    private void NewRegisterClick(object sender, RoutedEventArgs e) => ClearRegisterForm();

    private async void SaveRegisterClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TryReadDecimal(RegisterThresholdBox.Text, out var threshold))
        {
            context!.SetStatus("Le seuil d'écart doit être un montant.", true);
            return;
        }

        if (editedRegister is null)
        {
            await context!.ApiClient.CreateCashRegisterAsync(
                context.ApiBaseUrl,
                new CreateCashRegisterRequest(RegisterUnitBox.Text, RegisterCodeBox.Text, RegisterLabelBox.Text, threshold));
        }
        else
        {
            await context!.ApiClient.UpdateCashRegisterAsync(
                context.ApiBaseUrl,
                editedRegister.Id,
                new UpdateCashRegisterRequest(RegisterLabelBox.Text, threshold, RegisterActiveBox.IsChecked == true));
        }

        ClearRegisterForm();
        context.SetStatus("Caisse enregistrée.");
        await LoadInnerAsync();
    });

    // ------------------------------------------------------------------ impression

    private void PrintClick(object sender, RoutedEventArgs e)
    {
        var detail = SessionsGrid.SelectedItem is not null && selectedDetail is not null ? selectedDetail : current ?? selectedDetail;

        if (detail is null)
        {
            context?.SetStatus("Aucune session à imprimer : ouvrez votre caisse ou sélectionnez une session.", true);
            return;
        }

        try
        {
            var printDialog = new PrintDialog();

            if (printDialog.ShowDialog() != true)
            {
                return;
            }

            var document = BuildPrintDocument(detail);
            printDialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, "Raqmi System — État de caisse");
            context?.SetStatus("État de caisse envoyé à l'imprimante.");
        }
        catch (Exception ex)
        {
            context?.SetStatus($"Échec de l'impression : {ex.Message}", true);
        }
    }

    private FlowDocument BuildPrintDocument(CashSessionDetailResponse detail)
    {
        var s = detail.Session;
        var document = new FlowDocument
        {
            PagePadding = new Thickness(40),
            FontFamily = (FontFamily)FindResource("AppFontFamily"),
            FontSize = 12
        };

        document.Blocks.Add(new Paragraph(new Run("État de caisse")) { FontSize = 20, FontWeight = FontWeights.Bold });

        document.Blocks.Add(new Paragraph(new Run(
            $"Unité : {s.HotelUnitCode}{(detail.HotelUnitName is null ? string.Empty : " — " + detail.HotelUnitName)}\n"
            + $"Caisse : {s.CashRegisterCode} — {s.CashRegisterLabel}\n"
            + $"Caissier : {s.CashierUserName}\n"
            + $"Journée : {s.BusinessDate:dd/MM/yyyy} — ouverte le {s.OpenedAt.ToLocalTime():dd/MM/yyyy HH:mm}"
            + (s.ClosedAt is { } closedAt ? $", clôturée le {closedAt.ToLocalTime():dd/MM/yyyy HH:mm} par {s.ClosedBy}" : " (session ouverte : montants théoriques à l'instant)")
            + $"\nÉtat : {CashSessionLabels.Describe(s.Status)}\n"
            + $"Fond de caisse : {Money(s.OpeningFloat)}"
            + (s.VarianceThreshold is { } threshold ? $" — seuil d'écart : {Money(threshold)}" : string.Empty))));

        var table = new Table { CellSpacing = 0 };
        foreach (var width in new[] { 2.0, 1.2, 1.2, 1.2, 1.2 })
        {
            table.Columns.Add(new TableColumn { Width = new GridLength(width, GridUnitType.Star) });
        }

        var group = new TableRowGroup();
        group.Rows.Add(Row(true, "Mode", "Encaissé", "Théorique", "Compté", "Écart"));

        foreach (var line in detail.Lines)
        {
            group.Rows.Add(Row(
                false,
                CashSessionLabels.Describe(line.Method),
                Money(line.Collected),
                Money(line.Expected),
                line.Counted is { } counted ? Money(counted) : "—",
                line.Variance is { } variance ? Money(variance) : "—"));
        }

        if (s.TotalVariance is { } total)
        {
            group.Rows.Add(Row(true, "Écart total", string.Empty, string.Empty, string.Empty, Money(total)));
        }

        table.RowGroups.Add(group);
        document.Blocks.Add(table);

        if (s.Justification is not null)
        {
            document.Blocks.Add(new Paragraph(new Run($"Justification de l'écart : {s.Justification}")));
        }

        document.Blocks.Add(new Paragraph(new Run(s.ValidatedBy is null
            ? "Validation : en attente."
            : $"Validation : {s.ValidatedBy}, le {s.ValidatedAt?.ToLocalTime():dd/MM/yyyy HH:mm}{(s.ValidationNotes is null ? "." : " — " + s.ValidationNotes)}")));

        var receipts = new Paragraph(new Run($"Encaissements de la session ({detail.Receipts.Count})")) { FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 4) };
        document.Blocks.Add(receipts);

        foreach (var receipt in detail.Receipts)
        {
            document.Blocks.Add(new Paragraph(new Run(
                $"{receipt.ReceiptDate:dd/MM/yyyy}  {CashSessionLabels.Describe(receipt.Method),-10}  {CashSessionLabels.Describe(receipt.Status),-10}  {Money(receipt.Amount),14}  {receipt.Reference}  {receipt.Notes}"))
            {
                Margin = new Thickness(0),
                FontSize = 10
            });
        }

        document.Blocks.Add(new Paragraph(new Run("\nSignature du caissier : ____________________        Signature du responsable : ____________________"))
        {
            Margin = new Thickness(0, 24, 0, 0)
        });

        return document;
    }

    private static TableRow Row(bool header, params string[] cells)
    {
        var row = new TableRow();

        for (var index = 0; index < cells.Length; index++)
        {
            var paragraph = new Paragraph(new Run(cells[index]))
            {
                Margin = new Thickness(2),
                TextAlignment = index == 0 ? TextAlignment.Left : TextAlignment.Right
            };

            if (header)
            {
                paragraph.FontWeight = FontWeights.Bold;
            }

            row.Cells.Add(new TableCell(paragraph) { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0, 0, 0, 0.5) });
        }

        return row;
    }

    // ------------------------------------------------------------------ outils

    private void ClearCloseForm()
    {
        CountCashBox.Clear();
        CountCardBox.Clear();
        CountChequeBox.Clear();
        CountTransferBox.Clear();
        JustificationBox.Clear();
    }

    private void ClearRegisterForm()
    {
        editedRegister = null;
        RegisterFormTitle.Text = "Nouvelle caisse";
        RegisterUnitBox.IsEnabled = RegisterCodeBox.IsEnabled = true;
        RegisterUnitBox.Clear();
        RegisterCodeBox.Clear();
        RegisterLabelBox.Clear();
        RegisterThresholdBox.Clear();
        RegisterActiveBox.IsChecked = true;
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.CurrentCulture);

    private static bool TryReadDecimal(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value);

    private sealed record RegisterOption(CashRegisterResponse Register, string DisplayName);
}

/// <summary>Libelles francais des enumerations de l'ecran des sessions de caisse.</summary>
public static class CashSessionLabels
{
    public static string Describe(Enum value) => value switch
    {
        CashSessionStatus.Open => "Ouverte",
        CashSessionStatus.Closed => "Clôturée",
        CashSessionStatus.Validated => "Validée",
        PaymentMethod.Cash => "Espèces",
        PaymentMethod.Card => "Carte",
        PaymentMethod.Cheque => "Chèque",
        PaymentMethod.BankTransfer => "Virement",
        ReceiptStatus.Draft => "Brouillon",
        ReceiptStatus.Confirmed => "Confirmé",
        ReceiptStatus.Cancelled => "Annulé",
        _ => value.ToString()
    };
}

public sealed class CashSessionLabelConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Enum enumeration ? CashSessionLabels.Describe(enumeration) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
