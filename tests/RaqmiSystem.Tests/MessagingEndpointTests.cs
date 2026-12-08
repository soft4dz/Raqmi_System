using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Application.Messaging;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Messaging;
using RaqmiSystem.Domain.Regulatory;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// Messagerie interne (module 1.10) de bout en bout : routage, liaison JSON et authentification
/// JWT réels (<see cref="RaqmiApiFactory"/>), base SQLite en mémoire. Chaque test crée ses comptes.
///
/// Ce qui compte : seuls les participants lisent, écrivent et marquent lu - un administrateur
/// non plus (décision 5) ; un message ne se modifie pas, son auteur seul le retire et la trace
/// reste ; le compteur de non-lus suit la marque de lecture, qui ne recule pas ; les
/// destinataires sont des comptes actifs ; et le journal d'audit ne contient jamais le texte.
/// </summary>
public sealed class MessagingEndpointTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Messagerie-Interne-Passphrase-42!";

    private const string Route = "/api/v1/messaging";

    [Fact]
    public async Task Seuls_les_participants_lisent_une_conversation_administrateur_compris()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var recipient = await AccountAsync(RoleCatalog.Cashier);
        var administrator = await AccountAsync(RoleCatalog.SystemAdministrator);

        var created = await CreateAsync(author, new CreateConversationRequest(
            [recipient.UserName], "Inventaire du bar", "Le comptage de ce soir est-il fait ?"));

        var id = created.Conversation.Id;

        Assert.Equal("Inventaire du bar", created.Conversation.Subject);
        Assert.Equal(2, created.Participants.Count);
        Assert.Single(created.Messages);
        Assert.Equal([recipient.DisplayName], created.Conversation.ParticipantDisplayNames);

        // Le destinataire lit.
        Assert.Equal(HttpStatusCode.OK, (await recipient.Client.GetAsync($"{Route}/conversations/{id}/messages")).StatusCode);

        // L'administrateur, qui détient toutes les clés, ne voit rien : ni dans sa liste, ni par
        // l'identifiant, ni pour écrire, marquer lu ou retirer.
        Assert.DoesNotContain(await ListAsync(administrator), conversation => conversation.Id == id);
        Assert.Equal(HttpStatusCode.NotFound, (await administrator.Client.GetAsync($"{Route}/conversations/{id}/messages")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendRawAsync(administrator, id, "Je m'invite.")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await administrator.Client.PostAsync($"{Route}/conversations/{id}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await administrator.Client.PostAsync(
            $"{Route}/conversations/{id}/messages/{created.Messages[0].Id}/withdraw", null)).StatusCode);

        // Rien n'a bougé dans le fil.
        var detail = await GetAsync(author, id);
        Assert.Single(detail.Messages);
        Assert.Equal(2, detail.Participants.Count);
    }

    [Fact]
    public async Task Le_compteur_de_non_lus_suit_la_marque_de_lecture_qui_ne_recule_pas()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var recipient = await AccountAsync(RoleCatalog.Reader);

        var created = await CreateAsync(author, new CreateConversationRequest([recipient.UserName], null, "Premier"));
        var id = created.Conversation.Id;

        // L'auteur a lu ce qu'il a écrit ; le destinataire non.
        Assert.Equal(new MessagingUnreadCountResponse(0, 0), await UnreadAsync(author));
        Assert.Equal(new MessagingUnreadCountResponse(1, 1), await UnreadAsync(recipient));

        var listed = Assert.Single(await ListAsync(recipient), conversation => conversation.Id == id);
        Assert.Equal(1, listed.UnreadCount);
        Assert.Equal("Premier", listed.LastMessagePreview);

        await SendAsync(author, id, "Deuxième");
        await SendAsync(author, id, "Troisième");
        Assert.Equal(new MessagingUnreadCountResponse(3, 1), await UnreadAsync(recipient));

        // Lu jusqu'au deuxième : il en reste un.
        var afterTwo = await ReadAsync(recipient, id, upTo: 2);
        Assert.Equal(new MessagingUnreadCountResponse(1, 1), afterTwo);

        // Une marque plus ancienne ne fait pas redevenir « non lus » des messages déjà lus.
        Assert.Equal(new MessagingUnreadCountResponse(1, 1), await ReadAsync(recipient, id, upTo: 1));

        // Accusé de lecture : l'auteur voit jusqu'où le destinataire a lu.
        var seenByAuthor = await GetAsync(author, id);
        var other = Assert.Single(seenByAuthor.Participants, participant => !participant.IsCurrentUser);
        Assert.Equal(2, other.LastReadSequence);
        Assert.NotNull(other.LastReadAt);
        Assert.Equal([1, 1, 0], seenByAuthor.Messages.Select(message => message.ReadByCount));

        // Sans rang, tout le fil ; un rang trop grand est ramené au dernier message.
        Assert.Equal(new MessagingUnreadCountResponse(0, 0), await ReadAsync(recipient, id, upTo: 99));

        await SendAsync(author, id, "Quatrième");
        Assert.Equal(new MessagingUnreadCountResponse(1, 1), await UnreadAsync(recipient));

        // Les conversations non lues passent en tête de liste.
        var quiet = await CreateAsync(recipient, new CreateConversationRequest([author.UserName], "Autre sujet", "Sans réponse"));
        var list = await ListAsync(recipient);
        Assert.Equal(id, list[0].Id);
        Assert.Contains(list, conversation => conversation.Id == quiet.Conversation.Id);

        Assert.Equal(new MessagingUnreadCountResponse(0, 0), await ReadAsync(recipient, id, upTo: null));
    }

    [Fact]
    public async Task Seul_l_auteur_retire_son_message_et_la_trace_reste()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var recipient = await AccountAsync(RoleCatalog.Reader);

        const string secret = "Le code du coffre est 4512";

        var created = await CreateAsync(author, new CreateConversationRequest([recipient.UserName], null, "Bonjour"));
        var id = created.Conversation.Id;
        var sent = await SendAsync(author, id, secret);

        Assert.True(sent.CanWithdraw);
        Assert.Equal(2, sent.Sequence);

        // Le destinataire ne retire pas le message d'un autre.
        Assert.Equal(HttpStatusCode.BadRequest, (await WithdrawRawAsync(recipient, id, sent.Id)).StatusCode);

        var withdrawnResponse = await WithdrawRawAsync(author, id, sent.Id);
        Assert.Equal(HttpStatusCode.OK, withdrawnResponse.StatusCode);

        var withdrawn = (await withdrawnResponse.Content.ReadFromJsonAsync<ConversationMessageResponse>(RaqmiApiFactory.JsonOptions))!;
        Assert.Null(withdrawn.Body);
        Assert.NotNull(withdrawn.WithdrawnAt);
        Assert.False(withdrawn.CanWithdraw);

        // Une fois suffit.
        Assert.Equal(HttpStatusCode.Conflict, (await WithdrawRawAsync(author, id, sent.Id)).StatusCode);

        // Le fil garde la place du message, sans son texte ; il ne compte plus comme non lu.
        var seen = await GetAsync(recipient, id);
        Assert.Equal([1, 2], seen.Messages.Select(message => message.Sequence));
        Assert.Null(seen.Messages[1].Body);
        Assert.NotNull(seen.Messages[1].WithdrawnAt);
        Assert.Equal(new MessagingUnreadCountResponse(1, 1), await UnreadAsync(recipient));

        var listed = Assert.Single(await ListAsync(recipient), conversation => conversation.Id == id);
        Assert.Equal("Message retiré", listed.LastMessagePreview);

        // Le journal trace l'envoi et le retrait, JAMAIS le texte.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        string[] messagingActions = ["messaging.conversation.created", "messaging.message.sent", "messaging.message.withdrawn"];
        var conversationKey = id.ToString();

        var entries = await db.AuditLogs
            .Where(entry => entry.EntityId == conversationKey && messagingActions.Contains(entry.Action))
            .ToArrayAsync();

        Assert.Contains(entries, entry => entry.Action == "messaging.conversation.created");
        Assert.Contains(entries, entry => entry.Action == "messaging.message.sent");
        Assert.Contains(entries, entry => entry.Action == "messaging.message.withdrawn");
        Assert.All(entries, entry => Assert.DoesNotContain("coffre", entry.DetailsJson ?? string.Empty));
        Assert.All(entries, entry => Assert.DoesNotContain("Bonjour", entry.DetailsJson ?? string.Empty));

        // En base : le texte est effacé, la ligne reste.
        var stored = await db.Set<ConversationMessage>().SingleAsync(message => message.Id == sent.Id);
        Assert.Null(stored.Body);
        Assert.NotNull(stored.WithdrawnAt);
    }

    [Fact]
    public async Task Un_message_tient_en_4000_caracteres_et_n_est_jamais_vide()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var recipient = await AccountAsync(RoleCatalog.Reader);

        Assert.Equal(HttpStatusCode.BadRequest, (await CreateRawAsync(author, new CreateConversationRequest(
            [recipient.UserName], null, new string('a', ConversationMessage.BodyMaxLength + 1)))).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await CreateRawAsync(author, new CreateConversationRequest(
            [recipient.UserName], null, "   "))).StatusCode);

        var created = await CreateAsync(author, new CreateConversationRequest(
            [recipient.UserName], null, new string('a', ConversationMessage.BodyMaxLength)));

        Assert.Equal(ConversationMessage.BodyMaxLength, created.Messages[0].Body!.Length);

        var id = created.Conversation.Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await SendRawAsync(author, id, new string('b', ConversationMessage.BodyMaxLength + 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendRawAsync(author, id, string.Empty)).StatusCode);

        // Rien n'a été ajouté par les refus.
        Assert.Single((await GetAsync(author, id)).Messages);
    }

    [Fact]
    public async Task Les_destinataires_sont_des_comptes_actifs()
    {
        var author = await AccountAsync(RoleCatalog.Reader);
        var departed = await AccountAsync(RoleCatalog.Reader);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
            var user = await db.Users.SingleAsync(current => current.Id == departed.Id);
            user.Deactivate();
            await db.SaveChangesAsync();
        }

        var inactive = await CreateRawAsync(author, new CreateConversationRequest([departed.UserName], null, "Tu es là ?"));
        Assert.Equal(HttpStatusCode.BadRequest, inactive.StatusCode);
        Assert.Contains("désactivé", await inactive.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, (await CreateRawAsync(author, new CreateConversationRequest(
            ["compte-inconnu-" + Guid.NewGuid().ToString("N")[..6]], null, "Bonjour"))).StatusCode);

        // Soi-même ne compte pas comme destinataire.
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateRawAsync(author, new CreateConversationRequest(
            [author.UserName], null, "Note pour moi"))).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await CreateRawAsync(author, new CreateConversationRequest(
            [], null, "Personne"))).StatusCode);

        // Le compte désactivé n'est pas proposé.
        var recipients = await author.Client.GetFromJsonAsync<MessagingRecipientResponse[]>($"{Route}/recipients", RaqmiApiFactory.JsonOptions);
        Assert.DoesNotContain(recipients!, recipient => recipient.UserName == departed.UserName);
        Assert.DoesNotContain(recipients!, recipient => recipient.UserName == author.UserName);
    }

    [Fact]
    public async Task Discuter_d_un_dossier_rattache_la_conversation_et_la_retrouve()
    {
        var author = await AccountAsync(RoleCatalog.SystemAdministrator);
        var recipient = await AccountAsync(RoleCatalog.Reader);

        Guid textId;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
            var text = new RegulatoryText(
                "LOI-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
                "Loi de finances",
                "JORA",
                new DateOnly(2026, 1, 1),
                null,
                null);
            db.Add(text);
            await db.SaveChangesAsync();
            textId = text.Id;
        }

        // Un dossier qui n'existe pas est refusé.
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateRawAsync(author, new CreateConversationRequest(
            [recipient.UserName], null, "Sur rien", DocumentSubjectType.RegulatoryText, Guid.NewGuid()))).StatusCode);

        var created = await CreateAsync(author, new CreateConversationRequest(
            [recipient.UserName], null, "Ce texte change nos taux.", DocumentSubjectType.RegulatoryText, textId));

        Assert.Equal(DocumentSubjectType.RegulatoryText, created.Conversation.LinkedSubjectType);
        Assert.Equal(textId, created.Conversation.LinkedSubjectId);
        Assert.StartsWith("LOI-", created.Conversation.LinkedSubjectReference);

        var linked = await recipient.Client.GetFromJsonAsync<ConversationSummaryResponse[]>(
            $"{Route}/conversations?subjectType=RegulatoryText&subjectId={textId}", RaqmiApiFactory.JsonOptions);

        Assert.Equal(created.Conversation.Id, Assert.Single(linked!).Id);

        var unrelated = await recipient.Client.GetFromJsonAsync<ConversationSummaryResponse[]>(
            $"{Route}/conversations?subjectType=RegulatoryText&subjectId={Guid.NewGuid()}", RaqmiApiFactory.JsonOptions);

        Assert.Empty(unrelated!);
    }

    [Fact]
    public async Task Une_piece_inconnue_de_la_GED_ne_se_cite_pas()
    {
        var author = await AccountAsync(RoleCatalog.SystemAdministrator);
        var recipient = await AccountAsync(RoleCatalog.SystemAdministrator);

        var response = await CreateRawAsync(author, new CreateConversationRequest(
            [recipient.UserName], null, "Voir la pièce", DocumentReferences: ["GED-INEXISTANTE"]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("GED-INEXISTANTE", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sans_jeton_les_routes_repondent_401()
    {
        using var anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Route}/conversations")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Route}/unread-count")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(
            $"{Route}/conversations", new CreateConversationRequest(["x"], null, "x"), RaqmiApiFactory.JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"{Route}/conversations/{Guid.NewGuid()}/read", null)).StatusCode);
    }

    // ------------------------------------------------------------------ outils

    private sealed record Account(Guid Id, string UserName, string DisplayName, HttpClient Client);

    private async Task<Account> AccountAsync(params string[] roleNames)
    {
        var login = "msg" + Guid.NewGuid().ToString("N")[..12];
        var displayName = "Compte " + login;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

            var user = new User(login, login + "@example.com", displayName, hasher.Hash(Password), mustChangePassword: false);

            foreach (var roleName in roleNames)
            {
                user.AssignRole(await db.Roles.SingleAsync(role => role.Name == roleName), DateTimeOffset.UtcNow);
            }

            db.Users.Add(user);
            await db.SaveChangesAsync();

            return new Account(user.Id, login, displayName, await factory.CreateAuthenticatedClientAsync(login, Password));
        }
    }

    private static Task<HttpResponseMessage> CreateRawAsync(Account account, CreateConversationRequest request) =>
        account.Client.PostAsJsonAsync($"{Route}/conversations", request, RaqmiApiFactory.JsonOptions);

    private static async Task<ConversationDetailResponse> CreateAsync(Account account, CreateConversationRequest request)
    {
        var response = await CreateRawAsync(account, request);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<ConversationDetailResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private static Task<HttpResponseMessage> SendRawAsync(Account account, Guid conversationId, string body) =>
        account.Client.PostAsJsonAsync($"{Route}/conversations/{conversationId}/messages", new SendMessageRequest(body), RaqmiApiFactory.JsonOptions);

    private static async Task<ConversationMessageResponse> SendAsync(Account account, Guid conversationId, string body)
    {
        var response = await SendRawAsync(account, conversationId, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<ConversationMessageResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private static Task<HttpResponseMessage> WithdrawRawAsync(Account account, Guid conversationId, Guid messageId) =>
        account.Client.PostAsync($"{Route}/conversations/{conversationId}/messages/{messageId}/withdraw", null);

    private static async Task<ConversationDetailResponse> GetAsync(Account account, Guid conversationId)
    {
        var response = await account.Client.GetAsync($"{Route}/conversations/{conversationId}/messages");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<ConversationDetailResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private static async Task<ConversationSummaryResponse[]> ListAsync(Account account) =>
        (await account.Client.GetFromJsonAsync<ConversationSummaryResponse[]>($"{Route}/conversations", RaqmiApiFactory.JsonOptions))!;

    private static async Task<MessagingUnreadCountResponse> UnreadAsync(Account account) =>
        (await account.Client.GetFromJsonAsync<MessagingUnreadCountResponse>($"{Route}/unread-count", RaqmiApiFactory.JsonOptions))!;

    private static async Task<MessagingUnreadCountResponse> ReadAsync(Account account, Guid conversationId, int? upTo)
    {
        var path = upTo is null
            ? $"{Route}/conversations/{conversationId}/read"
            : $"{Route}/conversations/{conversationId}/read?upTo={upTo}";

        var response = await account.Client.PostAsync(path, null);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<MessagingUnreadCountResponse>(RaqmiApiFactory.JsonOptions))!;
    }
}
