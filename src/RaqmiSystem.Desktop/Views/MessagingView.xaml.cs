using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Messaging;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Messagerie interne (module 1.10, domaine 01 Mon espace) : liste des conversations (non lues en
/// tête), fil, réponse, retrait de ses propres messages, nouvelle conversation, et « Discuter de
/// ce dossier » demandé par un écran métier (<see cref="MessagingLaunch"/>).
///
/// LE SERVEUR DÉCIDE DE TOUT : participants seuls, destinataires actifs, 4 000 caractères, pièces
/// accessibles à tous. L'écran rappelle les bornes avant l'aller-retour ; le message du serveur
/// fait foi pour le reste.
///
/// Chaque ouverture de l'onglet recharge la liste (pas de temps réel en v1) ; ouvrir un fil le
/// marque lu jusqu'au dernier message AFFICHÉ, et le compteur de la fenêtre est mis à jour aussitôt.
/// </summary>
public partial class MessagingView : UserControl
{
    private ModuleViewContext? context;

    private Action<MessagingUnreadCountResponse>? unreadChanged;

    private IReadOnlyList<ConversationSummaryResponse> conversations = [];

    private ConversationDetailResponse? shown;

    private IReadOnlyList<RecipientChoice>? recipients;

    private readonly HashSet<string> chosenRecipients = new(StringComparer.OrdinalIgnoreCase);

    private MessagingDossier? dossier;

    private int generation;

    private bool busy;

    private bool suppressSelection;

    public MessagingView() => InitializeComponent();

    /// <param name="onUnreadChanged">Prévient la fenêtre que le compteur a bougé (lecture d'un fil).</param>
    public void Initialize(ModuleViewContext value, Action<MessagingUnreadCountResponse> onUnreadChanged)
    {
        context = value;
        unreadChanged = onUnreadChanged;
    }

    public void ResetState()
    {
        generation++;
        conversations = [];
        shown = null;
        recipients = null;
        chosenRecipients.Clear();
        dossier = null;

        suppressSelection = true;
        ConversationsListBox.ItemsSource = null;
        suppressSelection = false;

        MessagesListBox.ItemsSource = null;
        RecipientsListBox.ItemsSource = null;
        CountText.Text = string.Empty;
        ReplyTextBox.Text = string.Empty;
        ReplyDocumentsTextBox.Text = string.Empty;
        ClearNewForm();
        ShowThreadPanel();
        ShowThread(null);
    }

    /// <summary>
    /// Recharge la liste à chaque ouverture de l'onglet, puis traite une demande « Discuter de ce
    /// dossier » éventuelle ; sinon rouvre le fil qui était affiché.
    /// </summary>
    public Task LoadAsync() => Run(async () =>
    {
        var token = generation;
        var keep = shown?.Conversation.Id;

        await ReloadListAsync(keep);

        if (token != generation)
        {
            return;
        }

        if (MessagingLaunch.Take() is { } requested)
        {
            await OpenDossierAsync(requested);
        }
        else if (keep is { } id && conversations.Any(conversation => conversation.Id == id))
        {
            await OpenConversationAsync(id);
        }
    });

    // ------------------------------------------------------------------ liste

    private async Task ReloadListAsync(Guid? selectId)
    {
        var current = context!;
        var token = generation;
        var list = await current.ApiClient.GetConversationsAsync(current.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        ShowList(list, selectId);
    }

    private void ShowList(IReadOnlyList<ConversationSummaryResponse> list, Guid? selectId)
    {
        conversations = list;

        var rows = list.Select(ConversationRow.From).ToList();

        suppressSelection = true;
        ConversationsListBox.ItemsSource = rows;
        ConversationsListBox.SelectedItem = rows.FirstOrDefault(row => row.Id == selectId);
        suppressSelection = false;

        var unreadConversations = list.Count(conversation => conversation.UnreadCount > 0);
        CountText.Text = (list.Count, unreadConversations) switch
        {
            (0, _) => "Aucune conversation",
            (_, 0) => list.Count == 1 ? "1 conversation, tout est lu" : $"{list.Count.ToString(CultureInfo.CurrentCulture)} conversations, tout est lu",
            _ => $"{list.Count.ToString(CultureInfo.CurrentCulture)} conversation(s), dont {unreadConversations.ToString(CultureInfo.CurrentCulture)} avec des messages non lus"
        };
    }

    private async void ConversationsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressSelection || ConversationsListBox.SelectedItem is not ConversationRow row)
        {
            return;
        }

        await Run(() => OpenConversationAsync(row.Id));
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    // ------------------------------------------------------------------ fil

    /// <summary>
    /// Affiche le fil, puis le marque lu jusqu'au dernier message affiché - pas au-delà : un
    /// message arrivé entre les deux appels resterait « non lu », ce qui est vrai.
    /// </summary>
    private async Task OpenConversationAsync(Guid id)
    {
        var current = context!;
        var token = generation;
        var detail = await current.ApiClient.GetConversationAsync(current.ApiBaseUrl, id);

        if (token != generation)
        {
            return;
        }

        ShowThreadPanel();
        ShowThread(detail);

        if (detail.Conversation.UnreadCount > 0 && detail.Messages.Count > 0)
        {
            var lastShown = detail.Messages[^1].Sequence;
            var unread = await current.ApiClient.MarkConversationReadAsync(current.ApiBaseUrl, id, lastShown);

            unreadChanged?.Invoke(unread);

            // La ligne de la liste perd son compteur sans recharger toute la liste.
            ShowList(
                conversations
                    .Select(conversation => conversation.Id == id ? conversation with { UnreadCount = 0 } : conversation)
                    .ToArray(),
                id);
        }
    }

    private void ShowThread(ConversationDetailResponse? detail)
    {
        shown = detail;

        if (detail is null)
        {
            ThreadTitleText.Text = "Sélectionnez une conversation";
            ThreadDossierText.Visibility = Visibility.Collapsed;
            ThreadParticipantsText.Text = "ou écrivez à un collègue avec « Nouvelle conversation ».";
            MessagesListBox.ItemsSource = null;
            RefreshButtons();
            return;
        }

        var summary = detail.Conversation;
        ThreadTitleText.Text = ConversationRow.TitleOf(summary);

        if (summary.LinkedSubjectType is { } type && summary.LinkedSubjectReference is { } reference)
        {
            ThreadDossierText.Text = $"À propos de : {ModuleEnumLabels.Describe(type)} {reference}";
            ThreadDossierText.Visibility = Visibility.Visible;
        }
        else
        {
            ThreadDossierText.Visibility = Visibility.Collapsed;
        }

        // Accusé de lecture par participant : jusqu'où chacun a lu.
        var lastSequence = summary.MessageCount;
        ThreadParticipantsText.Text = "Participants : " + string.Join(", ", detail.Participants.Select(participant =>
        {
            var name = participant.IsCurrentUser ? "vous" : participant.DisplayName;

            if (!participant.IsActive)
            {
                name += " (compte désactivé)";
            }

            if (!participant.IsCurrentUser)
            {
                name += participant.LastReadSequence >= lastSequence
                    ? " - a tout lu"
                    : participant.LastReadSequence == 0
                        ? " - n'a rien lu"
                        : $" - lu jusqu'au message {participant.LastReadSequence.ToString(CultureInfo.CurrentCulture)}";
            }

            return name;
        })) + ".";

        var others = detail.Participants.Count(participant => !participant.IsCurrentUser);
        var rows = detail.Messages.Select(message => MessageRow.From(message, others)).ToList();

        MessagesListBox.ItemsSource = rows;

        if (rows.Count > 0)
        {
            MessagesListBox.ScrollIntoView(rows[^1]);
        }

        RefreshButtons();
    }

    private void MessagesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshButtons();

    private void ReplyTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ReplyLengthText.Text = LengthHint(ReplyTextBox.Text);
        RefreshButtons();
    }

    private async void SendClick(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || shown is null || string.IsNullOrWhiteSpace(ReplyTextBox.Text))
        {
            return;
        }

        var id = shown.Conversation.Id;

        await Run(async () =>
        {
            await current.ApiClient.SendMessageAsync(
                current.ApiBaseUrl,
                id,
                new SendMessageRequest(ReplyTextBox.Text, ParseReferences(ReplyDocumentsTextBox.Text)));

            ReplyTextBox.Text = string.Empty;
            ReplyDocumentsTextBox.Text = string.Empty;

            await ReloadListAsync(id);
            await OpenConversationAsync(id);

            current.SetStatus("Message envoyé.");
        });
    }

    private async void WithdrawClick(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || shown is null || MessagesListBox.SelectedItem is not MessageRow { CanWithdraw: true } selected)
        {
            return;
        }

        // Geste sans retour : le texte est effacé pour tous les participants. Confirmation
        // gabarit, défaut sur Non.
        if (!Confirm(
                $"Retirer votre message du {selected.SentDisplay} ?\n\n" +
                "Son texte disparaît pour tous les participants ; le fil garde la trace « message retiré ». " +
                "Un message retiré ne se rétablit pas.",
                "Retirer le message"))
        {
            return;
        }

        var id = shown.Conversation.Id;

        await Run(async () =>
        {
            await current.ApiClient.WithdrawMessageAsync(current.ApiBaseUrl, id, selected.Id);

            await ReloadListAsync(id);
            await OpenConversationAsync(id);

            current.SetStatus("Message retiré.");
        });
    }

    // ------------------------------------------------------- nouvelle conversation

    private async void NewConversationClick(object sender, RoutedEventArgs e)
    {
        dossier = null;
        await Run(ShowNewPanelAsync);
    }

    /// <summary>
    /// « Discuter de ce dossier » : la conversation la plus récente du dossier s'il y en a une,
    /// sinon une nouvelle conversation déjà rattachée.
    /// </summary>
    private async Task OpenDossierAsync(MessagingDossier requested)
    {
        var current = context!;
        var existing = await current.ApiClient.GetConversationsAsync(current.ApiBaseUrl, requested.Type, requested.Id);

        if (existing.Count > 0)
        {
            var latest = existing.OrderByDescending(conversation => conversation.LastMessageAt).First();

            suppressSelection = true;
            ConversationsListBox.SelectedItem = (ConversationsListBox.ItemsSource as IEnumerable<ConversationRow>)?
                .FirstOrDefault(row => row.Id == latest.Id);
            suppressSelection = false;

            await OpenConversationAsync(latest.Id);
            current.SetStatus($"Conversation du dossier {requested.Reference} ouverte.");
            return;
        }

        dossier = requested;
        await ShowNewPanelAsync();
        current.SetStatus($"Aucune conversation sur {requested.Reference} : choisissez à qui écrire.");
    }

    private async Task ShowNewPanelAsync()
    {
        var current = context!;

        if (recipients is null)
        {
            var list = await current.ApiClient.GetMessagingRecipientsAsync(current.ApiBaseUrl);
            recipients = list.Select(recipient => new RecipientChoice(recipient.UserName, recipient.DisplayName)).ToArray();
        }

        ClearNewForm();

        if (dossier is { } linked)
        {
            DossierText.Text = $"Rattachée au dossier : {ModuleEnumLabels.Describe(linked.Type)} {linked.Reference}. " +
                               "Les destinataires doivent être affectés à son unité.";
            DossierBanner.Visibility = Visibility.Visible;
        }

        ThreadPanel.Visibility = Visibility.Collapsed;
        NewPanel.Visibility = Visibility.Visible;

        RefreshRecipientList();
        RecipientFilterTextBox.Focus();
    }

    private void ClearNewForm()
    {
        chosenRecipients.Clear();
        RecipientFilterTextBox.Text = string.Empty;
        SubjectTextBox.Text = string.Empty;
        FirstMessageTextBox.Text = string.Empty;
        NewDocumentsTextBox.Text = string.Empty;
        DossierBanner.Visibility = Visibility.Collapsed;
        DossierText.Text = string.Empty;
        RecipientsSelectedText.Text = "Aucun destinataire choisi.";
        FirstMessageLengthText.Text = LengthHint(string.Empty);
    }

    private void ShowThreadPanel()
    {
        NewPanel.Visibility = Visibility.Collapsed;
        ThreadPanel.Visibility = Visibility.Visible;
    }

    private void DetachDossierClick(object sender, RoutedEventArgs e)
    {
        dossier = null;
        DossierBanner.Visibility = Visibility.Collapsed;
    }

    private void CancelNewClick(object sender, RoutedEventArgs e)
    {
        dossier = null;
        ClearNewForm();
        ShowThreadPanel();
        RefreshButtons();
    }

    private void RecipientFilterTextBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshRecipientList();

    /// <summary>
    /// Filtre la liste sans perdre les choix : les destinataires cochés restent retenus même
    /// quand le filtre les masque.
    /// </summary>
    private void RefreshRecipientList()
    {
        if (recipients is null)
        {
            RecipientsListBox.ItemsSource = null;
            return;
        }

        var filter = RecipientFilterTextBox.Text.Trim();

        var visible = recipients
            .Where(recipient => filter.Length == 0
                || recipient.DisplayName.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                || recipient.UserName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();

        suppressSelection = true;
        RecipientsListBox.ItemsSource = visible;

        foreach (var recipient in visible.Where(recipient => chosenRecipients.Contains(recipient.UserName)))
        {
            RecipientsListBox.SelectedItems.Add(recipient);
        }

        suppressSelection = false;
        RefreshChosenText();
    }

    private void RecipientsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressSelection)
        {
            return;
        }

        foreach (var added in e.AddedItems.OfType<RecipientChoice>())
        {
            chosenRecipients.Add(added.UserName);
        }

        foreach (var removed in e.RemovedItems.OfType<RecipientChoice>())
        {
            chosenRecipients.Remove(removed.UserName);
        }

        RefreshChosenText();
    }

    private void RefreshChosenText()
    {
        var names = (recipients ?? [])
            .Where(recipient => chosenRecipients.Contains(recipient.UserName))
            .Select(recipient => recipient.DisplayName)
            .ToArray();

        RecipientsSelectedText.Text = names.Length == 0
            ? "Aucun destinataire choisi."
            : $"{names.Length.ToString(CultureInfo.CurrentCulture)} destinataire(s) : {string.Join(", ", names)}.";

        RefreshButtons();
    }

    private void FirstMessageTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        FirstMessageLengthText.Text = LengthHint(FirstMessageTextBox.Text);
        RefreshButtons();
    }

    private async void CreateClick(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null)
        {
            return;
        }

        if (chosenRecipients.Count == 0)
        {
            current.SetStatus("Choisissez au moins un destinataire.", isError: true);
            return;
        }

        if (string.IsNullOrWhiteSpace(FirstMessageTextBox.Text))
        {
            current.SetStatus("Écrivez le premier message : une conversation ne commence pas vide.", isError: true);
            return;
        }

        var linked = dossier;

        await Run(async () =>
        {
            var created = await current.ApiClient.CreateConversationAsync(
                current.ApiBaseUrl,
                new CreateConversationRequest(
                    chosenRecipients.ToArray(),
                    string.IsNullOrWhiteSpace(SubjectTextBox.Text) ? null : SubjectTextBox.Text.Trim(),
                    FirstMessageTextBox.Text,
                    linked?.Type,
                    linked?.Id,
                    ParseReferences(NewDocumentsTextBox.Text)));

            dossier = null;
            ClearNewForm();
            ShowThreadPanel();

            await ReloadListAsync(created.Conversation.Id);
            ShowThread(created);

            current.SetStatus("Conversation ouverte : vos destinataires la verront dans leur messagerie.");
        });
    }

    // ------------------------------------------------------------------ transverse

    private async Task Run(Func<Task> action)
    {
        if (context?.CurrentUserId is null || busy)
        {
            return;
        }

        busy = true;
        RefreshButtons();

        try
        {
            await context.RunAsync(action);
        }
        finally
        {
            busy = false;
            RefreshButtons();
        }
    }

    private void RefreshButtons()
    {
        SendButton.IsEnabled = !busy && shown is not null && !string.IsNullOrWhiteSpace(ReplyTextBox.Text);
        ReplyTextBox.IsEnabled = shown is not null;
        ReplyDocumentsTextBox.IsEnabled = shown is not null;
        WithdrawButton.IsEnabled = !busy && MessagesListBox.SelectedItem is MessageRow { CanWithdraw: true };
        WithdrawButton.ToolTip = MessagesListBox.SelectedItem is MessageRow { CanWithdraw: false }
            ? "Seul l'auteur retire un message, et une seule fois."
            : "Seul l'auteur retire un message ; le fil garde la trace « message retiré »";
        CreateButton.IsEnabled = !busy && chosenRecipients.Count > 0 && !string.IsNullOrWhiteSpace(FirstMessageTextBox.Text);
        NewConversationButton.IsEnabled = !busy;
        RefreshButton.IsEnabled = !busy;
    }

    private static string LengthHint(string text)
    {
        var length = text.Trim().Length;
        return $"{length.ToString(CultureInfo.CurrentCulture)} / 4 000 caractères. Un message envoyé ne se modifie pas.";
    }

    private static IReadOnlyList<string>? ParseReferences(string text)
    {
        var references = text
            .Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return references.Length == 0 ? null : references;
    }

    // Gabarit de confirmation des actes engageants : fenêtre propriétaire, icône d'avertissement,
    // défaut sur Non - la touche Entrée ne suffit jamais à engager l'action.
    private bool Confirm(string message, string caption)
    {
        var owner = Window.GetWindow(this);

        var result = owner is null
            ? MessageBox.Show(message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    private static string FormatInstant(DateTimeOffset instant) =>
        instant.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture);

    private sealed record RecipientChoice(string UserName, string DisplayName)
    {
        public string Display => $"{DisplayName}  ({UserName})";
    }

    private sealed record ConversationRow(
        Guid Id,
        string Title,
        FontWeight TitleWeight,
        string Participants,
        string Preview,
        string When,
        string UnreadLabel,
        Visibility UnreadVisibility,
        string AccessibleName)
    {
        public static string TitleOf(ConversationSummaryResponse conversation)
        {
            if (conversation.Subject is { } subject)
            {
                return subject;
            }

            if (conversation.LinkedSubjectType is { } type && conversation.LinkedSubjectReference is { } reference)
            {
                return $"{ModuleEnumLabels.Describe(type)} {reference}";
            }

            return conversation.ParticipantDisplayNames.Count == 0
                ? "Conversation"
                : string.Join(", ", conversation.ParticipantDisplayNames);
        }

        public static ConversationRow From(ConversationSummaryResponse conversation)
        {
            var title = TitleOf(conversation);
            var participants = "Avec " + (conversation.ParticipantDisplayNames.Count == 0
                ? "personne d'autre"
                : string.Join(", ", conversation.ParticipantDisplayNames));
            var preview = conversation.LastMessagePreview is null
                ? string.Empty
                : $"{conversation.LastMessageAuthorDisplayName} : {conversation.LastMessagePreview}";
            var unread = conversation.UnreadCount;
            var unreadLabel = unread == 1 ? "1 non lu" : $"{unread.ToString(CultureInfo.CurrentCulture)} non lus";

            return new ConversationRow(
                conversation.Id,
                title,
                unread > 0 ? FontWeights.SemiBold : FontWeights.Normal,
                participants,
                preview,
                FormatInstant(conversation.LastMessageAt),
                unreadLabel,
                unread > 0 ? Visibility.Visible : Visibility.Collapsed,
                unread > 0 ? $"{title}, {unreadLabel}. {participants}." : $"{title}. {participants}.");
        }
    }

    private sealed record MessageRow(
        Guid Id,
        string Header,
        string Text,
        FontStyle TextStyle,
        string DocumentsLine,
        Visibility DocumentsVisibility,
        string SentDisplay,
        bool CanWithdraw,
        string AccessibleName)
    {
        public static MessageRow From(ConversationMessageResponse message, int otherParticipants)
        {
            var sent = FormatInstant(message.SentAt);
            var author = message.IsMine ? "Vous" : message.AuthorDisplayName;
            var header = $"{author} - {sent}";

            // Accusé de lecture, sur ses propres messages seulement : c'est l'auteur qui attend
            // de savoir s'il a été lu.
            if (message.IsMine && message.WithdrawnAt is null && otherParticipants > 0)
            {
                header += message.ReadByCount >= otherParticipants
                    ? otherParticipants == 1 ? " - lu" : " - lu par tous"
                    : $" - lu par {message.ReadByCount.ToString(CultureInfo.CurrentCulture)} sur {otherParticipants.ToString(CultureInfo.CurrentCulture)}";
            }

            var withdrawn = message.WithdrawnAt is not null;
            var text = message.WithdrawnAt is { } withdrawnAt
                ? $"Message retiré le {FormatInstant(withdrawnAt)}."
                : message.Body ?? string.Empty;

            var documents = message.Documents.Count == 0
                ? string.Empty
                : "Pièces GED : " + string.Join(", ", message.Documents.Select(document => $"{document.Reference} ({document.Title})"));

            return new MessageRow(
                message.Id,
                header,
                text,
                withdrawn ? FontStyles.Italic : FontStyles.Normal,
                documents,
                documents.Length == 0 ? Visibility.Collapsed : Visibility.Visible,
                sent,
                message.CanWithdraw,
                $"{header}. {text}");
        }
    }
}
