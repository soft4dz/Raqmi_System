using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Directives;
using RaqmiSystem.Domain.Directives;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Decisions et instructions de direction (module 22.8).
///
/// L'ECRAN REPREND LES TROIS REGLES DU SERVEUR AU LIEU DE LES CONTOURNER. Le bouton
/// « Enregistrer les modifications » s'eteint des que l'instruction est diffusee, parce que le
/// texte est alors fige ; « Annuler » ne concerne QUE le brouillon, une instruction diffusee se
/// cloturant avec un compte rendu ; et « Accuser reception » s'eteint quand le compte connecte l'a
/// deja fait, l'unicite etant garantie en base.
///
/// Le formulaire suit la SELECTION : choisir un brouillon le charge pour revision, choisir une
/// instruction diffusee affiche son texte en lecture. La distinction est dite a l'ecran, pas
/// seulement subie.
/// </summary>
public partial class DirectiveView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public DirectiveView()
    {
        InitializeComponent();
        PriorityBox.ItemsSource = EnumOption<InstructionPriority>.All;
        PriorityBox.SelectedIndex = 0;
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        Attachments.Initialize(value);
        ApplyPermissions();
    }

    public void ResetState()
    {
        Attachments.ResetState();
        generation++;
        InstructionsGrid.ItemsSource = null;
        AcknowledgementsGrid.ItemsSource = null;
        ClearForm();
        ClosureNoteBox.Clear();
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

    /// <summary>
    /// Confort d'interface, deux niveaux. REDIGER et ACCUSER RECEPTION sont deux cles distinctes
    /// et c'est voulu : tout le personnel doit pouvoir accuser reception d'une note qu'il ne
    /// pourra jamais ecrire.
    ///
    /// L'etat de l'instruction selectionnee eteint en plus ce que le serveur refuserait.
    /// </summary>
    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.InstructionManage) == true;
        var acknowledge = context?.HasPermission(PermissionCatalog.InstructionAcknowledge) == true;
        var selected = InstructionsGrid.SelectedItem as DirectionInstructionResponse;
        var isDraft = selected?.Status == InstructionStatus.Draft;
        var isIssued = selected?.Status == InstructionStatus.Issued;

        InstructionFormPanel.IsEnabled = manage;
        CreateButton.IsEnabled = manage;
        ReviseButton.IsEnabled = manage && isDraft;
        IssueButton.IsEnabled = manage && isDraft;
        CancelButton.IsEnabled = manage && isDraft;
        CloseButton.IsEnabled = manage && isIssued;
        ClosureNoteBox.IsEnabled = manage && (isDraft || isIssued);
        AcknowledgeButton.IsEnabled = acknowledge && isIssued && selected?.AcknowledgedByMe == false;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// « Inclure les cloturees » change la REQUETE, pas seulement l'affichage : le serveur filtre.
    /// La cocher recharge donc.
    /// </summary>
    private async void ShowClosedClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// Charge la selection dans le formulaire. Une instruction DIFFUSEE s'y affiche aussi - en
    /// lecture, le bouton de revision etant eteint : cacher son texte obligerait a le relire dans
    /// une colonne de grille.
    /// </summary>
    private void InstructionSelected(object sender, SelectionChangedEventArgs e)
    {
        // Le panneau suit la ligne selectionnee. Appel non attendu a dessein : le
        // gestionnaire de selection est synchrone, et le panneau gere lui-meme ses
        // erreurs via context.RunAsync - une exception n'y remonterait nulle part.
        _ = Attachments.SetSubjectAsync(
            DocumentSubjectType.Instruction,
            (InstructionsGrid.SelectedItem as DirectionInstructionResponse)?.Id);

        if (InstructionsGrid.SelectedItem is not DirectionInstructionResponse instruction)
        {
            AcknowledgementsGrid.ItemsSource = null;
            AcknowledgementHeader.Text =
                "Sélectionnez une instruction dans l'onglet précédent pour voir qui en a accusé réception.";
            ApplyPermissions();
            return;
        }

        TitleBox.Text = instruction.Title;
        BodyBox.Text = instruction.Body;
        UnitBox.Text = instruction.HotelUnitCode ?? string.Empty;
        DuePicker.SelectedDate = instruction.DueOn?.ToDateTime(TimeOnly.MinValue);
        PriorityBox.SelectedItem = EnumOption<InstructionPriority>.All
            .First(option => option.Value == instruction.Priority);

        FormHintText.Text = instruction.Status == InstructionStatus.Draft
            ? "Brouillon sélectionné : le texte est encore modifiable."
            : "Instruction diffusée : le texte est figé et affiché en lecture seule.";

        AcknowledgementsGrid.ItemsSource = instruction.Acknowledgements;
        AcknowledgementHeader.Text = instruction.Status == InstructionStatus.Draft
            ? $"« {instruction.Title} » n'est pas encore diffusée : aucun accusé de réception n'est possible."
            : $"« {instruction.Title} » — {instruction.AcknowledgementCount} accusé(s) de réception.";

        ApplyPermissions();
    }

    private async void CreateClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (PriorityBox.SelectedItem is not EnumOption<InstructionPriority> priority)
        {
            context!.SetStatus("Choisissez une priorité.", true);
            return;
        }

        await context!.ApiClient.CreateInstructionAsync(
            context.ApiBaseUrl,
            new CreateInstructionRequest(
                TitleBox.Text,
                BodyBox.Text,
                priority.Value,
                ReadDueDate(),
                NullIfBlank(UnitBox.Text)));

        ClearForm();
        await LoadInnerAsync();
    });

    private async void ReviseClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (InstructionsGrid.SelectedItem is not DirectionInstructionResponse instruction)
        {
            context!.SetStatus("Sélectionnez le brouillon à modifier.", true);
            return;
        }

        if (PriorityBox.SelectedItem is not EnumOption<InstructionPriority> priority)
        {
            context!.SetStatus("Choisissez une priorité.", true);
            return;
        }

        await context!.ApiClient.ReviseInstructionAsync(
            context.ApiBaseUrl,
            instruction.Id,
            new ReviseInstructionRequest(TitleBox.Text, BodyBox.Text, priority.Value, ReadDueDate()));

        await LoadInnerAsync();
    });

    private async void IssueClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (InstructionsGrid.SelectedItem is not DirectionInstructionResponse instruction)
        {
            context!.SetStatus("Sélectionnez le brouillon à diffuser.", true);
            return;
        }

        await context!.ApiClient.IssueInstructionAsync(context.ApiBaseUrl, instruction.Id);
        await LoadInnerAsync();
    });

    private async void AcknowledgeClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (InstructionsGrid.SelectedItem is not DirectionInstructionResponse instruction)
        {
            context!.SetStatus("Sélectionnez l'instruction dont vous accusez réception.", true);
            return;
        }

        await context!.ApiClient.AcknowledgeInstructionAsync(context.ApiBaseUrl, instruction.Id);
        await LoadInnerAsync();
    });

    private async void CloseClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (InstructionsGrid.SelectedItem is not DirectionInstructionResponse instruction)
        {
            context!.SetStatus("Sélectionnez l'instruction à clôturer.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(ClosureNoteBox.Text))
        {
            context!.SetStatus("Le compte rendu est obligatoire pour clôturer une instruction.", true);
            return;
        }

        await context!.ApiClient.CloseInstructionAsync(
            context.ApiBaseUrl, instruction.Id, new CloseInstructionRequest(ClosureNoteBox.Text));

        ClosureNoteBox.Clear();
        await LoadInnerAsync();
    });

    private async void CancelClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (InstructionsGrid.SelectedItem is not DirectionInstructionResponse instruction)
        {
            context!.SetStatus("Sélectionnez le brouillon à annuler.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(ClosureNoteBox.Text))
        {
            context!.SetStatus("Le motif est obligatoire pour annuler un brouillon.", true);
            return;
        }

        await context!.ApiClient.CancelInstructionAsync(
            context.ApiBaseUrl, instruction.Id, new CancelInstructionRequest(ClosureNoteBox.Text));

        ClosureNoteBox.Clear();
        await LoadInnerAsync();
    });

    private void ClearFormClick(object sender, RoutedEventArgs e)
    {
        InstructionsGrid.SelectedItem = null;
        ClearForm();
        ApplyPermissions();
    }

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var instructions = await context!.ApiClient.GetInstructionsAsync(
            context.ApiBaseUrl, ShowClosedBox.IsChecked == true);

        if (token != generation)
        {
            return;
        }

        // La selection est retrouvee PAR IDENTIFIANT apres rechargement : les objets rendus sont
        // neufs, et sans cela l'utilisateur perdrait sa ligne a chaque action.
        var selectedId = (InstructionsGrid.SelectedItem as DirectionInstructionResponse)?.Id;
        InstructionsGrid.ItemsSource = instructions;
        InstructionsGrid.SelectedItem = selectedId is null
            ? null
            : instructions.FirstOrDefault(instruction => instruction.Id == selectedId);

        // Le bandeau ne compte QUE ce que la liste montre : coche « inclure les cloturees »
        // decochee, les nombres portent sur les instructions vivantes. Un bandeau qui compterait
        // autre chose que la grille sous ses yeux serait un troisieme chiffre a rapprocher.
        MetricDraftsText.Text = instructions
            .Count(instruction => instruction.Status == InstructionStatus.Draft)
            .ToString(CultureInfo.CurrentCulture);
        MetricIssuedText.Text = instructions
            .Count(instruction => instruction.Status == InstructionStatus.Issued)
            .ToString(CultureInfo.CurrentCulture);
        MetricAckText.Text = instructions
            .Sum(instruction => instruction.AcknowledgementCount)
            .ToString(CultureInfo.CurrentCulture);

        var late = instructions.Count(instruction => instruction.IsLate);
        MetricLateText.Text = late.ToString(CultureInfo.CurrentCulture);
        MetricLateText.SetResourceReference(
            StyleProperty, late > 0 ? "MetricValueAlertText" : "MetricValueText");
    }

    private void ClearForm()
    {
        TitleBox.Clear();
        BodyBox.Clear();
        UnitBox.Clear();
        DuePicker.SelectedDate = null;
        PriorityBox.SelectedIndex = 0;
        FormHintText.Text = "Nouvelle instruction. Sélectionnez un brouillon pour le reprendre.";
    }

    private DateOnly? ReadDueDate() =>
        DuePicker.SelectedDate is DateTime due ? DateOnly.FromDateTime(due) : null;

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
