using RaqmiSystem.Application.Catalog;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Purchasing;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Appels d'offres (module 12.5). Voir l'en-tête du XAML pour le secret des plis, qui commande
/// toute la mise en page.
///
/// TROIS CLÉS D'ÉCRITURE, ET L'ÉCRAN LES DISTINGUE : préparer (<c>tender.manage</c>), ouvrir
/// (<c>tender.open</c>), attribuer (<c>tender.award</c>). Un profil qui enregistre les plis sans
/// pouvoir les ouvrir voit le bouton « Ouvrir les plis » grisé avec la raison — c'est la
/// séparation des tâches rendue visible, pas une limitation à contourner.
/// </summary>
public partial class TendersView : UserControl
{
    private ModuleViewContext? context;
    private bool canRead;
    private bool canManage;
    private bool canOpen;
    private bool canAward;

    private readonly Dictionary<Button, object?> originalToolTips = [];

    private IReadOnlyList<TenderResponse> tenders = [];
    private TenderDetailResponse? selected;
    private TenderLotResponse? selectedLot;
    private TenderBidResponse? selectedBid;

    public TendersView()
    {
        InitializeComponent();
    }

    // ============================== Contrat de vue ==============================

    public void Initialize(ModuleViewContext moduleContext)
    {
        context = moduleContext;
        canRead = moduleContext.HasPermission(PermissionCatalog.TenderRead);
        canManage = moduleContext.HasPermission(PermissionCatalog.TenderManage);
        canOpen = moduleContext.HasPermission(PermissionCatalog.TenderOpen);
        canAward = moduleContext.HasPermission(PermissionCatalog.TenderAward);

        ResetForm();
    }

    public async Task LoadAsync()
    {
        if (context is null || !context.ApiClient.IsAuthenticated)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            if (UnitComboBox.ItemsSource is null)
            {
                var units = await context.ApiClient.GetHotelUnitsAsync(context.ApiBaseUrl, false);

                UnitComboBox.ItemsSource = units
                    .Select(unit => new UnitOption(unit.Code, $"{unit.Code} — {unit.Name}"))
                    .Prepend(new UnitOption(null, "Toutes les unités (groupe)"))
                    .ToArray();

                UnitComboBox.SelectedIndex = 0;
            }

            await ReloadAsync();
        });
    }

    public void ResetState()
    {
        tenders = [];
        selected = null;
        selectedLot = null;
        selectedBid = null;

        TendersDataGrid.ItemsSource = null;
        LotsDataGrid.ItemsSource = null;
        BidsDataGrid.ItemsSource = null;
        UnitComboBox.ItemsSource = null;
        IncludeClosedCheckBox.IsChecked = false;

        canRead = canManage = canOpen = canAward = false;

        ResetForm();
    }

    // ============================== Chargement ==============================

    private async Task ReloadAsync()
    {
        if (context is null)
        {
            return;
        }

        var previous = selected?.Tender.Id;

        tenders = [.. await context.ApiClient.GetTendersAsync(
            context.ApiBaseUrl, null, null, IncludeClosedCheckBox.IsChecked == true)];

        TendersDataGrid.ItemsSource = tenders.Select(TenderRow.From).ToArray();

        if (previous is { } id && tenders.Any(tender => tender.Id == id))
        {
            TendersDataGrid.SelectedItem = TendersDataGrid.ItemsSource
                .OfType<TenderRow>()
                .FirstOrDefault(row => row.Id == id);
        }
        else
        {
            ResetForm();
        }
    }

    private async Task SelectAsync(Guid id)
    {
        if (context is null)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.GetTenderAsync(context.ApiBaseUrl, id);
            ShowSelected();
        });
    }

    // ============================== Formulaire ==============================

    private void ResetForm()
    {
        selected = null;
        selectedLot = null;
        selectedBid = null;

        ReferenceTextBox.Text = string.Empty;
        ReferenceTextBox.IsReadOnly = false;
        TitleTextBox.Text = string.Empty;
        DescriptionTextBox.Text = string.Empty;
        DeadlineDatePicker.SelectedDate = DateTime.Today.AddDays(21);

        LotsDataGrid.ItemsSource = null;
        BidsDataGrid.ItemsSource = null;

        FormTitleTextBlock.Text = "Nouvelle consultation";
        SaveTenderButton.Content = "Créer";
        StateHintTextBlock.Text = "Composez les lots, puis publiez : les plis ne se déposent que sur une consultation publiée.";
        LotsHintTextBlock.Text = "Une consultation sans lot ne se publie pas.";

        ApplySealNotice();
        UpdateActionStates();
    }

    private void ShowSelected()
    {
        if (selected is null)
        {
            ResetForm();
            return;
        }

        var tender = selected.Tender;

        ReferenceTextBox.Text = tender.Reference;
        ReferenceTextBox.IsReadOnly = true;
        TitleTextBox.Text = tender.Title;
        DescriptionTextBox.Text = selected.Description ?? string.Empty;
        DeadlineDatePicker.SelectedDate = tender.SubmissionDeadline.ToDateTime(TimeOnly.MinValue);

        FormTitleTextBlock.Text = $"{tender.Reference} — {tender.Title}";
        SaveTenderButton.Content = "Enregistrer";
        StateHintTextBlock.Text = DescribeState(tender);
        LotsHintTextBlock.Text = tender.Status is TenderStatus.Brouillon
            ? "Les lots se composent avant la publication."
            : $"{selected.Lots.Count} lot(s), dont {tender.SettledLotCount} tranché(s).";

        LotsDataGrid.ItemsSource = selected.Lots.Select(LotRow.From).ToArray();
        BidsDataGrid.ItemsSource = selected.Bids.Select(bid => BidRow.From(bid, selected.BidsAreReadable)).ToArray();

        selectedLot = null;
        selectedBid = null;

        ApplySealNotice();
        UpdateActionStates();
    }

    private static string DescribeState(TenderResponse tender) => tender.Status switch
    {
        TenderStatus.Brouillon => "Brouillon : composez les lots, puis publiez.",
        TenderStatus.Publie =>
            $"Publiée. Dépôt jusqu'au {tender.SubmissionDeadline:dd/MM/yyyy} inclus — {tender.BidCount} pli(s) reçu(s), scellés.",
        TenderStatus.Ouvert =>
            $"Plis ouverts le {tender.OpenedAt:dd/MM/yyyy à HH\\hmm} par {tender.OpenedBy}. "
            + $"{tender.SettledLotCount}/{tender.LotCount} lot(s) tranché(s).",
        TenderStatus.Attribue => $"Attribuée, close le {tender.ClosedAt:dd/MM/yyyy}.",
        _ => $"Annulée le {tender.ClosedAt:dd/MM/yyyy}."
    };

    /// <summary>
    /// Le bandeau des plis dit LEQUEL DES DEUX RÉGIMES s'applique. C'est la seule information dont
    /// dépend la lecture de toute la colonne des montants : la laisser deviner reviendrait à faire
    /// dépouiller à l'aveugle.
    /// </summary>
    private void ApplySealNotice()
    {
        var readable = selected?.BidsAreReadable == true;
        var count = selected?.Bids.Count ?? 0;

        BidsCountTextBlock.Text = count switch
        {
            0 => "aucun pli",
            1 => "1 pli",
            _ => $"{count} plis"
        };

        if (selected is null)
        {
            SealNotice.Visibility = Visibility.Collapsed;
            BidsEmptyHintTextBlock.Text = "Sélectionnez une consultation à gauche.";
            return;
        }

        SealNotice.Visibility = Visibility.Visible;

        SealNoticeText.Text = readable
            ? "Plis ouverts : les montants ci-dessous sont complets et lisibles par tous."
            : "Plis SCELLÉS. Les montants ne sont pas envoyés par le serveur tant que l'ouverture n'a "
              + "pas eu lieu — personne ne les voit, quelle que soit sa permission.";

        BidsEmptyHintTextBlock.Text = selected.Tender.Status is TenderStatus.Brouillon
            ? "Publiez la consultation pour pouvoir enregistrer des plis."
            : "Enregistrez ci-dessous les plis reçus, lot par lot.";
    }

    // ============================== Actions ==============================

    private async void RefreshTendersButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is not null)
        {
            await context.RunAsync(ReloadAsync);
        }
    }

    private async void IncludeClosedCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (context is not null)
        {
            await context.RunAsync(ReloadAsync);
        }
    }

    private void NewTenderButton_Click(object sender, RoutedEventArgs e)
    {
        TendersDataGrid.SelectedItem = null;
        ResetForm();
    }

    private async void TendersDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TendersDataGrid.SelectedItem is TenderRow row)
        {
            await SelectAsync(row.Id);
        }
    }

    private void LotsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        selectedLot = LotsDataGrid.SelectedItem is LotRow row
            ? selected?.Lots.FirstOrDefault(lot => lot.Id == row.Id)
            : null;

        UpdateActionStates();
    }

    private void BidsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        selectedBid = BidsDataGrid.SelectedItem is BidRow row
            ? selected?.Bids.FirstOrDefault(bid => bid.Id == row.Id)
            : null;

        UpdateActionStates();
    }

    private async void SaveTenderButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null)
        {
            return;
        }

        var title = TitleTextBox.Text.Trim();
        var description = DescriptionTextBox.Text.Trim();

        if (title.Length == 0 || DeadlineDatePicker.SelectedDate is not { } deadline)
        {
            context.SetStatus("L'intitulé et la date limite de dépôt sont obligatoires.", true);
            return;
        }

        var limit = DateOnly.FromDateTime(deadline);

        if (selected is { } current)
        {
            await context.RunAsync(async () =>
            {
                selected = await context.ApiClient.AmendTenderAsync(
                    context.ApiBaseUrl, current.Tender.Id, new AmendTenderRequest(title, Nullify(description), limit));

                await ReloadAsync();
                ShowSelected();
                context.SetStatus($"Consultation « {current.Tender.Reference} » enregistrée.", false);
            });

            return;
        }

        var reference = ReferenceTextBox.Text.Trim();

        if (reference.Length == 0)
        {
            context.SetStatus("La référence de la consultation est obligatoire.", true);
            return;
        }

        await context.RunAsync(async () =>
        {
            var created = await context.ApiClient.CreateTenderAsync(
                context.ApiBaseUrl,
                new CreateTenderRequest(
                    reference, title, Nullify(description), UnitComboBox.SelectedValue as string, limit));

            await ReloadAsync();
            await SelectAsync(created.Tender.Id);
            context.SetStatus($"Consultation « {created.Tender.Reference} » créée.", false);
        });
    }

    private async void AddLotButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        if (!int.TryParse(LotNumberTextBox.Text.Trim(), out var number) || number <= 0)
        {
            context.SetStatus("Le numéro de lot est un entier à partir de 1.", true);
            return;
        }

        if (!TryAmount(LotQuantityTextBox.Text, out var quantity) || quantity <= 0m)
        {
            context.SetStatus("La quantité du lot est un nombre strictement positif.", true);
            return;
        }

        var label = LotLabelTextBox.Text.Trim();
        var unit = LotUnitTextBox.Text.Trim();

        if (label.Length == 0 || unit.Length == 0)
        {
            context.SetStatus("Le libellé et l'unité de mesure du lot sont obligatoires.", true);
            return;
        }

        decimal? estimate = TryAmount(LotEstimateTextBox.Text, out var parsed) ? parsed : null;

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.AddTenderLotAsync(
                context.ApiBaseUrl, current.Tender.Id, new AddTenderLotRequest(number, label, quantity, unit, estimate));

            LotNumberTextBox.Text = LotLabelTextBox.Text = LotQuantityTextBox.Text = LotEstimateTextBox.Text = string.Empty;

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Lot n° {number} ajouté.", false);
        });
    }

    private async void RemoveLotButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current || selectedLot is not { } lot)
        {
            return;
        }

        if (!Confirm($"Retirer le lot n° {lot.LotNumber} « {lot.Label} » de la consultation ?", "Retirer un lot"))
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.RemoveTenderLotAsync(context.ApiBaseUrl, current.Tender.Id, lot.Id);

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Lot n° {lot.LotNumber} retiré.", false);
        });
    }

    private async void PublishButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        if (!Confirm(
                $"Publier la consultation « {current.Tender.Reference} » ?\n\n"
                + $"Ses {current.Lots.Count} lot(s) seront ouverts au dépôt jusqu'au "
                + $"{current.Tender.SubmissionDeadline:dd/MM/yyyy} inclus. Les lots ne seront plus modifiables.",
                "Publier une consultation"))
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.PublishTenderAsync(context.ApiBaseUrl, current.Tender.Id);

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Consultation « {current.Tender.Reference} » publiée.", false);
        });
    }

    private async void SubmitBidButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        if (selectedLot is not { } lot)
        {
            context.SetStatus("Sélectionnez d'abord le lot que ce pli chiffre, dans la liste des lots.", true);
            return;
        }

        var supplier = BidSupplierTextBox.Text.Trim();

        if (supplier.Length == 0 || BidDatePicker.SelectedDate is not { } submitted)
        {
            context.SetStatus("Le code fournisseur et la date de dépôt sont obligatoires.", true);
            return;
        }

        if (!TryAmount(BidAmountTextBox.Text, out var amount) || amount <= 0m)
        {
            context.SetStatus("Le montant proposé est un nombre strictement positif.", true);
            return;
        }

        int? delay = int.TryParse(BidDelayTextBox.Text.Trim(), out var days) ? days : null;

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.SubmitTenderBidAsync(
                context.ApiBaseUrl,
                current.Tender.Id,
                new SubmitTenderBidRequest(
                    supplier,
                    DateOnly.FromDateTime(submitted),
                    null,
                    [new TenderBidQuoteRequest(lot.Id, amount, delay)]));

            BidSupplierTextBox.Text = BidAmountTextBox.Text = BidDelayTextBox.Text = string.Empty;

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Pli de « {supplier} » enregistré sur le lot n° {lot.LotNumber}.", false);
        });
    }

    private async void WithdrawBidButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current || selectedBid is not { } bid)
        {
            return;
        }

        if (!Confirm(
                $"Retirer le pli de « {bid.SupplierCode} » ?\n\n"
                + "Un pli ne se retire qu'avant l'ouverture, et son contenu est perdu.",
                "Retirer un pli"))
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.WithdrawTenderBidAsync(context.ApiBaseUrl, current.Tender.Id, bid.Id);

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Pli de « {bid.SupplierCode} » retiré.", false);
        });
    }

    private async void OpenBidsButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        // Le message dit ce qui devient IRRÉVERSIBLE, parce que ça l'est vraiment : il n'existe
        // aucun chemin de retour, et c'est voulu — une seconde ouverture voudrait dire que
        // quelqu'un a pu déposer entre les deux en connaissant les offres déjà faites.
        if (!Confirm(
                $"Ouvrir les {current.Tender.BidCount} pli(s) de « {current.Tender.Reference} » ?\n\n"
                + "CET ACTE EST DÉFINITIF :\n"
                + "  · plus aucun pli ne pourra être déposé ni retiré ;\n"
                + "  · les montants deviendront lisibles par tous ceux qui peuvent consulter cette "
                + "consultation ;\n"
                + "  · la date et votre nom seront inscrits sur la consultation.\n\n"
                + "Il n'existe aucun moyen de refermer les plis.",
                "Ouvrir les plis"))
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.OpenTenderAsync(context.ApiBaseUrl, current.Tender.Id);

            await ReloadAsync();
            ShowSelected();
            context.SetStatus(
                $"Plis de « {current.Tender.Reference} » ouverts. Les montants sont désormais lisibles.", false);
        });
    }

    private async void AwardButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current || selectedLot is not { } lot || selectedBid is not { } bid)
        {
            return;
        }

        var offer = bid.Lines?.FirstOrDefault(line => line.TenderLotId == lot.Id);

        if (offer is null)
        {
            context.SetStatus($"« {bid.SupplierCode} » n'a pas chiffré le lot n° {lot.LotNumber}.", true);
            return;
        }

        // ÉCARTER LE MOINS-DISANT EXIGE UN MOTIF, et l'écran le demande AVANT l'appel plutôt que de
        // laisser découvrir le refus : composer une attribution puis se faire renvoyer est le genre
        // de détour qu'on ne fait pas deux fois sans jurer.
        string? reason = null;

        if (!offer.IsLowest)
        {
            reason = AskForText(
                "Motif du choix",
                $"L'offre de « {bid.SupplierCode} » ({offer.Amount:N2}) n'est pas la moins-disante sur le lot "
                + $"n° {lot.LotNumber}.\n\nÉcrivez le motif du choix (délai, qualité, capacité…) :");

            if (string.IsNullOrWhiteSpace(reason))
            {
                context.SetStatus("Attribution abandonnée : un choix hors moins-disant exige un motif écrit.", true);
                return;
            }
        }
        else if (!Confirm(
                     $"Attribuer le lot n° {lot.LotNumber} « {lot.Label} » à « {bid.SupplierCode} » "
                     + $"pour {offer.Amount:N2} ?\n\nC'est la meilleure offre reçue sur ce lot.",
                     "Attribuer un lot"))
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.AwardTenderLotAsync(
                context.ApiBaseUrl, current.Tender.Id, lot.Id, new AwardTenderLotRequest(bid.SupplierCode, reason));

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Lot n° {lot.LotNumber} attribué à « {bid.SupplierCode} ».", false);
        });
    }

    private async void UnsuccessfulButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current || selectedLot is not { } lot)
        {
            return;
        }

        var reason = AskForText(
            "Lot infructueux",
            $"Pourquoi le lot n° {lot.LotNumber} « {lot.Label} » est-il déclaré infructueux ?");

        if (string.IsNullOrWhiteSpace(reason))
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.DeclareTenderLotUnsuccessfulAsync(
                context.ApiBaseUrl, current.Tender.Id, lot.Id, new DeclareLotUnsuccessfulRequest(reason));

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Lot n° {lot.LotNumber} déclaré infructueux.", false);
        });
    }

    private async void CancelTenderButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        var reason = AskForText(
            "Annuler la consultation",
            $"Pourquoi la consultation « {current.Tender.Reference} » est-elle abandonnée ?");

        if (string.IsNullOrWhiteSpace(reason))
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.CancelTenderAsync(
                context.ApiBaseUrl, current.Tender.Id, new CancelTenderRequest(reason));

            await ReloadAsync();
            ShowSelected();
            context.SetStatus($"Consultation « {current.Tender.Reference} » annulée.", false);
        });
    }

    // ============================== États des actions ==============================

    private void UpdateActionStates()
    {
        var status = selected?.Tender.Status;
        var hasSelection = selected is not null;

        var manageReason = canManage ? null : "Permission « purchasing.tender.manage » requise.";
        var noSelection = hasSelection ? null : "Sélectionnez une consultation.";

        SetActionState(SaveTenderButton,
            canManage && (!hasSelection || status is TenderStatus.Brouillon),
            manageReason ?? (hasSelection && status is not TenderStatus.Brouillon
                ? "Une consultation publiée ne se modifie plus." : null));

        SetActionState(AddLotButton,
            canManage && hasSelection && status is TenderStatus.Brouillon,
            manageReason ?? noSelection ?? "Les lots se composent avant la publication.");

        SetActionState(RemoveLotButton,
            canManage && status is TenderStatus.Brouillon && selectedLot is not null,
            manageReason ?? noSelection
                ?? (status is not TenderStatus.Brouillon ? "Les lots se composent avant la publication."
                    : "Sélectionnez un lot."));

        SetActionState(PublishButton,
            canManage && status is TenderStatus.Brouillon && selected?.Lots.Count > 0,
            manageReason ?? noSelection
                ?? (status is not TenderStatus.Brouillon ? "Cette consultation est déjà publiée."
                    : "Ajoutez au moins un lot avant de publier."));

        SetActionState(SubmitBidButton,
            canManage && status is TenderStatus.Publie,
            manageReason ?? noSelection ?? "Les plis ne se déposent que sur une consultation publiée.");

        SetActionState(WithdrawBidButton,
            canManage && status is TenderStatus.Publie && selectedBid is not null,
            manageReason ?? noSelection
                ?? (status is not TenderStatus.Publie ? "Un pli ne se retire qu'avant l'ouverture."
                    : "Sélectionnez un pli."));

        SetActionState(OpenBidsButton,
            canOpen && status is TenderStatus.Publie,
            canOpen
                ? noSelection ?? (status is TenderStatus.Ouvert or TenderStatus.Attribue
                    ? "Les plis de cette consultation sont déjà ouverts."
                    : "Seule une consultation publiée s'ouvre.")
                : "Permission « purchasing.tender.open » requise : ouvrir les plis est un acte séparé "
                  + "de leur enregistrement.");

        var awardReason = canAward
            ? null
            : "Permission « purchasing.tender.award » requise : attribuer est une décision, distincte "
              + "du dépouillement.";

        SetActionState(AwardButton,
            canAward && status is TenderStatus.Ouvert && selectedLot?.Outcome is TenderLotOutcome.EnAttente && selectedBid is not null,
            awardReason ?? noSelection
                ?? (status is not TenderStatus.Ouvert ? "Les lots s'attribuent après l'ouverture des plis."
                    : selectedLot is null ? "Sélectionnez un lot."
                    : selectedLot.Outcome is not TenderLotOutcome.EnAttente ? "Ce lot a déjà reçu son issue."
                    : "Sélectionnez le pli retenu."));

        SetActionState(UnsuccessfulButton,
            canAward && status is TenderStatus.Ouvert && selectedLot?.Outcome is TenderLotOutcome.EnAttente,
            awardReason ?? noSelection
                ?? (status is not TenderStatus.Ouvert ? "Après l'ouverture des plis seulement."
                    : selectedLot is null ? "Sélectionnez un lot." : "Ce lot a déjà reçu son issue."));

        SetActionState(CancelTenderButton,
            canManage && hasSelection && status is TenderStatus.Brouillon or TenderStatus.Publie or TenderStatus.Ouvert,
            manageReason ?? noSelection ?? "Cette consultation est déjà close.");

        NewTenderButton.IsEnabled = canManage;
        RefreshTendersButton.IsEnabled = canRead;
    }

    private void SetActionState(Button button, bool enabled, string? reason)
    {
        if (!originalToolTips.ContainsKey(button))
        {
            originalToolTips[button] = button.ToolTip;
        }

        button.IsEnabled = enabled;
        button.ToolTip = reason ?? originalToolTips[button];
    }

    // ============================== Outils ==============================

    private bool Confirm(string message, string caption)
    {
        var owner = Window.GetWindow(this);

        var result = owner is null
            ? MessageBox.Show(message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    /// <summary>
    /// Demande un texte a l'utilisateur, avec la fenetre de saisie deja utilisee par le PMS. Rend
    /// null si la saisie est abandonnee OU vide : les appelants traitent les deux pareil, parce
    /// qu'un motif vide n'est pas un motif.
    /// </summary>
    private string? AskForText(string caption, string message)
    {
        var prompt = new PmsPromptWindow(message, caption, string.Empty)
        {
            Owner = Window.GetWindow(this)
        };

        return prompt.ShowDialog() == true && !string.IsNullOrWhiteSpace(prompt.Answer)
            ? prompt.Answer.Trim()
            : null;
    }

    private static string? Nullify(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool TryAmount(string? text, out decimal value) =>
        decimal.TryParse((text ?? string.Empty).Trim().Replace(',', '.'),
            NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    // ============================== Modèles d'affichage ==============================

    private sealed record UnitOption(string? Code, string Label);

    private sealed record TenderRow(
        Guid Id, string Reference, string Title, string DeadlineText, string StatusLabel, string LotsText, int BidCount)
    {
        public static TenderRow From(TenderResponse tender) => new(
            tender.Id,
            tender.Reference,
            tender.Title,
            tender.SubmissionDeadline.ToString("dd/MM/yyyy"),
            ModuleEnumLabels.Describe(tender.Status),
            $"{tender.SettledLotCount}/{tender.LotCount}",
            tender.BidCount);
    }

    private sealed record LotRow(
        Guid Id, int LotNumber, string Label, string QuantityText, string OutcomeLabel, string AwardText)
    {
        public static LotRow From(TenderLotResponse lot) => new(
            lot.Id,
            lot.LotNumber,
            lot.Label,
            $"{lot.Quantity:N3} {lot.Unit}",
            ModuleEnumLabels.Describe(lot.Outcome),
            lot.AwardedSupplierCode is null
                ? string.Empty
                : $"{lot.AwardedSupplierCode} — {lot.AwardedAmount:N2}"
                  + (lot.AwardedToLowest ? string.Empty : " (hors moins-disant)"));
    }

    private sealed record BidRow(
        Guid Id, string SupplierCode, string SubmittedText, int QuotedLotCount, string TotalText)
    {
        /// <summary>
        /// « scellé » et « aucun lot chiffré » ne sont pas la même nouvelle, et la colonne le dit :
        /// le contrat les distingue par null contre liste vide.
        /// </summary>
        public static BidRow From(TenderBidResponse bid, bool readable) => new(
            bid.Id,
            bid.SupplierCode,
            bid.SubmittedOn.ToString("dd/MM/yyyy"),
            bid.QuotedLotCount,
            readable
                ? bid.QuotedLotCount == 0 ? "aucun lot chiffré" : $"{bid.Total:N2}"
                : "— scellé —");
    }
}
