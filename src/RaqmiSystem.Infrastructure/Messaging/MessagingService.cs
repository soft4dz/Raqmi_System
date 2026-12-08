using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Application.Messaging;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Messaging;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Messaging;

/// <summary>
/// Serveur de la messagerie interne (module 1.10, voir <see cref="IMessagingService"/>).
///
/// Le domaine tient les règles de la ligne (texte de 1 à 4 000 caractères, retrait par l'auteur
/// seul et une fois, marque de lecture qui ne recule pas). Ce service tient celles qui
/// demandent de lire la base :
/// <list type="bullet">
///   <item>SEULS LES PARTICIPANTS LISENT. Chaque méthode part de la ligne de participation de
///         l'appelant ; sans elle, la conversation n'existe pas (404), administrateur compris
///         (décision 5). Aucune permission ne contourne cette règle ;</item>
///   <item>les destinataires sont des comptes ACTIFS, sans restriction d'unité (décision 6) ;</item>
///   <item>« Discuter de ce dossier » : le dossier existe et l'auteur le voit, et chaque
///         destinataire est affecté à son unité - la conversation montre la référence du dossier,
///         elle ne la montre pas à qui ne voit pas l'unité (principe commun du § 1) ;</item>
///   <item>une pièce de la GED ne se lie que si TOUS les participants peuvent déjà la consulter :
///         droit de lecture de la GED et unité de la pièce dans leur périmètre. Le lien n'ouvre
///         rien de plus.</item>
/// </list>
///
/// Le journal d'audit trace chaque création, envoi et retrait (actions <c>messaging.*</c>), JAMAIS
/// le texte d'un message : le journal est lisible par l'administration, la messagerie ne l'est pas.
/// </summary>
public sealed class MessagingService(
    RaqmiDbContext dbContext,
    IUnitScopeProvider unitScopes,
    IDocumentSubjectResolver subjects,
    IAuditLogWriter auditLogWriter) : IMessagingService
{
    private const string AuditEntityName = "messaging.conversations";

    private const string AccountRequired = "Compte introuvable.";

    private const string ConversationNotFound = "Conversation introuvable.";

    private const int PreviewLength = 120;

    public async Task<ApplicationResult<IReadOnlyList<ConversationSummaryResponse>>> ListAsync(
        DocumentSubjectType? linkedSubjectType,
        Guid? linkedSubjectId,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<IReadOnlyList<ConversationSummaryResponse>>.NotFound(AccountRequired);
        }

        var conversations = dbContext.Set<Conversation>()
            .AsNoTracking()
            .Where(conversation => dbContext.Set<ConversationParticipant>()
                .Any(participant => participant.ConversationId == conversation.Id && participant.UserId == userId));

        if (linkedSubjectType is { } type && linkedSubjectId is { } subjectId)
        {
            conversations = conversations.Where(conversation =>
                conversation.LinkedSubjectType == type && conversation.LinkedSubjectId == subjectId);
        }

        var rows = await conversations.ToArrayAsync(cancellationToken);
        var summaries = await SummarizeAsync(rows, userId, cancellationToken);

        // Non lues en tête, puis de la plus récente à la plus ancienne.
        IReadOnlyList<ConversationSummaryResponse> ordered = summaries
            .OrderByDescending(summary => summary.UnreadCount > 0)
            .ThenByDescending(summary => summary.LastMessageAt)
            .ThenBy(summary => summary.Id)
            .ToArray();

        return ApplicationResult<IReadOnlyList<ConversationSummaryResponse>>.Success(ordered);
    }

    public async Task<ApplicationResult<ConversationDetailResponse>> CreateAsync(
        CreateConversationRequest request,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<ConversationDetailResponse>.NotFound(AccountRequired);
        }

        var now = DateTimeOffset.UtcNow;

        string body;

        try
        {
            body = ConversationMessage.NormalizeBody(request.Body);
        }
        catch (ArgumentException exception)
        {
            return DetailValidation(StripParameterName(exception));
        }

        // ------------------------------------------------------------- destinataires
        var names = (request.RecipientUserNames ?? [])
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var normalized = names.Select(name => name.ToUpperInvariant()).ToArray();

        var found = await dbContext.Users
            .AsNoTracking()
            .Where(user => normalized.Contains(user.NormalizedUserName))
            .Select(user => new { user.Id, user.UserName, user.NormalizedUserName, user.DisplayName, user.IsActive })
            .ToArrayAsync(cancellationToken);

        var missing = normalized.Where(name => found.All(user => user.NormalizedUserName != name)).ToArray();

        if (missing.Length > 0)
        {
            return DetailValidation($"Compte introuvable : {string.Join(", ", names.Where(name => missing.Contains(name.ToUpperInvariant())))}.");
        }

        var inactive = found.Where(user => !user.IsActive && user.Id != userId).ToArray();

        if (inactive.Length > 0)
        {
            return DetailValidation(
                $"{string.Join(", ", inactive.Select(user => user.DisplayName))} : compte désactivé. Les destinataires sont des comptes actifs.");
        }

        var recipients = found.Where(user => user.Id != userId).ToArray();

        if (recipients.Length == 0)
        {
            return DetailValidation("Choisissez au moins un destinataire, autre que vous-même.");
        }

        if (recipients.Length + 1 > Conversation.MaxParticipants)
        {
            return DetailValidation($"Une conversation réunit {Conversation.MaxParticipants} participants au plus, vous compris.");
        }

        var participantIds = recipients.Select(user => user.Id).Append(userId).ToArray();

        // ---------------------------------------------------------- dossier rattaché
        DocumentSubject? linked = null;

        if (request.LinkedSubjectType is not null || request.LinkedSubjectId is not null)
        {
            if (request.LinkedSubjectType is not { } type || request.LinkedSubjectId is not { } subjectId || subjectId == Guid.Empty)
            {
                return DetailValidation("Un dossier se désigne par son type et son identifiant, ensemble.");
            }

            linked = await subjects.ResolveAsync(type, subjectId, cancellationToken);

            if (linked is null)
            {
                return DetailValidation("Ce dossier n'existe pas, ou il n'est pas dans votre périmètre.");
            }

            if (linked.HotelUnitCode is { } unit)
            {
                foreach (var recipient in recipients)
                {
                    var scope = await unitScopes.GetForUserAsync(recipient.Id, now, cancellationToken);

                    if (!scope.Allows(unit))
                    {
                        return DetailValidation(
                            $"{recipient.DisplayName} n'est pas affecté à l'unité {unit} : il ne voit pas ce dossier. " +
                            "Écrivez-lui sans rattacher le dossier, ou choisissez un collègue de l'unité.");
                    }
                }
            }
        }

        // ------------------------------------------------------------------ pièces
        var documents = await ResolveDocumentsAsync(request.DocumentReferences, participantIds, now, cancellationToken);

        if (documents.Error is { } documentError)
        {
            return DetailValidation(documentError);
        }

        // ------------------------------------------------------------------ domaine
        Conversation conversation;

        try
        {
            conversation = new Conversation(
                request.Subject,
                linked is null ? null : request.LinkedSubjectType,
                linked is null ? null : request.LinkedSubjectId,
                linked?.Reference,
                now);
        }
        catch (ArgumentException exception)
        {
            return DetailValidation(StripParameterName(exception));
        }

        conversation.MarkCreated(actor.UserName, now);

        var sequence = conversation.RegisterMessage(now);
        var message = new ConversationMessage(conversation.Id, sequence, userId, body, now);

        dbContext.Add(conversation);

        foreach (var participantId in participantIds)
        {
            var participant = new ConversationParticipant(conversation.Id, participantId, now);

            // L'auteur a lu ce qu'il vient d'écrire.
            if (participantId == userId)
            {
                participant.MarkReadUpTo(sequence, now);
            }

            dbContext.Add(participant);
        }

        dbContext.Add(message);
        AddDocumentLinks(message.Id, documents.Documents);

        await WriteAuditAsync(
            "messaging.conversation.created",
            conversation.Id,
            actor,
            new
            {
                ConversationId = conversation.Id,
                MessageId = message.Id,
                Participants = recipients.Select(user => user.UserName).Append(actor.UserName).ToArray(),
                HasSubject = conversation.Subject is not null,
                LinkedSubjectType = conversation.LinkedSubjectType?.ToString(),
                conversation.LinkedSubjectId,
                DocumentCount = documents.Documents.Count
            },
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        return await GetAsync(conversation.Id, actor, cancellationToken);
    }

    public async Task<ApplicationResult<ConversationDetailResponse>> GetAsync(
        Guid conversationId,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<ConversationDetailResponse>.NotFound(AccountRequired);
        }

        if (!await IsParticipantAsync(conversationId, userId, cancellationToken))
        {
            return ApplicationResult<ConversationDetailResponse>.NotFound(ConversationNotFound);
        }

        var conversation = await dbContext.Set<Conversation>()
            .AsNoTracking()
            .SingleAsync(current => current.Id == conversationId, cancellationToken);

        var participants = await LoadParticipantsAsync(conversationId, cancellationToken);

        var messages = await dbContext.Set<ConversationMessage>()
            .AsNoTracking()
            .Where(message => message.ConversationId == conversationId)
            .OrderBy(message => message.Sequence)
            .ToArrayAsync(cancellationToken);

        var messageIds = messages.Select(message => message.Id).ToArray();

        var links = (await dbContext.Set<ConversationMessageDocument>()
                .AsNoTracking()
                .Where(link => messageIds.Contains(link.MessageId))
                .ToArrayAsync(cancellationToken))
            .ToLookup(link => link.MessageId);

        var authors = await LoadAccountsAsync(messages.Select(message => message.AuthorUserId), cancellationToken);

        var summary = (await SummarizeAsync([conversation], userId, cancellationToken)).Single();

        var participantRows = participants
            .Select(participant => new ConversationParticipantResponse(
                participant.UserName,
                participant.DisplayName,
                participant.IsActive,
                participant.UserId == userId,
                participant.LastReadSequence,
                participant.LastReadAt))
            .OrderByDescending(participant => participant.IsCurrentUser)
            .ThenBy(participant => participant.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var messageRows = messages
            .Select(message => Map(message, userId, authors, links[message.Id], participants))
            .ToArray();

        return ApplicationResult<ConversationDetailResponse>.Success(
            new ConversationDetailResponse(summary, participantRows, messageRows));
    }

    public async Task<ApplicationResult<ConversationMessageResponse>> SendAsync(
        Guid conversationId,
        SendMessageRequest request,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<ConversationMessageResponse>.NotFound(AccountRequired);
        }

        var membership = await dbContext.Set<ConversationParticipant>()
            .SingleOrDefaultAsync(participant => participant.ConversationId == conversationId && participant.UserId == userId, cancellationToken);

        if (membership is null)
        {
            return ApplicationResult<ConversationMessageResponse>.NotFound(ConversationNotFound);
        }

        string body;

        try
        {
            body = ConversationMessage.NormalizeBody(request.Body);
        }
        catch (ArgumentException exception)
        {
            return MessageValidation(StripParameterName(exception));
        }

        var now = DateTimeOffset.UtcNow;

        var participantIds = await dbContext.Set<ConversationParticipant>()
            .AsNoTracking()
            .Where(participant => participant.ConversationId == conversationId)
            .Select(participant => participant.UserId)
            .ToArrayAsync(cancellationToken);

        var documents = await ResolveDocumentsAsync(request.DocumentReferences, participantIds, now, cancellationToken);

        if (documents.Error is { } documentError)
        {
            return MessageValidation(documentError);
        }

        var conversation = await dbContext.Set<Conversation>()
            .SingleAsync(current => current.Id == conversationId, cancellationToken);

        var sequence = conversation.RegisterMessage(now);
        var message = new ConversationMessage(conversationId, sequence, userId, body, now);

        dbContext.Add(message);
        AddDocumentLinks(message.Id, documents.Documents);
        membership.MarkReadUpTo(sequence, now);

        await WriteAuditAsync(
            "messaging.message.sent",
            conversationId,
            actor,
            new
            {
                ConversationId = conversationId,
                MessageId = message.Id,
                Sequence = sequence,
                DocumentCount = documents.Documents.Count
            },
            cancellationToken);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            // Deux envois au même instant ont pris le même rang : le second est refusé, rien
            // n'est perdu - le texte est encore dans la zone de saisie de son auteur.
            return ApplicationResult<ConversationMessageResponse>.Conflict(
                "Un autre message vient d'arriver dans cette conversation : renvoyez le vôtre.");
        }

        var participants = await LoadParticipantsAsync(conversationId, cancellationToken);
        var authors = await LoadAccountsAsync([userId], cancellationToken);
        var links = documents.Documents
            .Select(document => new ConversationMessageDocument(message.Id, document.Id, document.Reference, document.Title))
            .ToArray();

        return ApplicationResult<ConversationMessageResponse>.Success(Map(message, userId, authors, links, participants));
    }

    public async Task<ApplicationResult<MessagingUnreadCountResponse>> MarkReadAsync(
        Guid conversationId,
        int? upToSequence,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<MessagingUnreadCountResponse>.NotFound(AccountRequired);
        }

        var membership = await dbContext.Set<ConversationParticipant>()
            .SingleOrDefaultAsync(participant => participant.ConversationId == conversationId && participant.UserId == userId, cancellationToken);

        if (membership is null)
        {
            return ApplicationResult<MessagingUnreadCountResponse>.NotFound(ConversationNotFound);
        }

        var messageCount = await dbContext.Set<Conversation>()
            .AsNoTracking()
            .Where(conversation => conversation.Id == conversationId)
            .Select(conversation => conversation.MessageCount)
            .SingleAsync(cancellationToken);

        // On ne marque pas lu ce qui n'existe pas encore : un rang trop grand est ramené au
        // dernier message, sans quoi le prochain message arriverait déjà « lu ».
        var target = upToSequence is { } upTo ? Math.Clamp(upTo, 0, messageCount) : messageCount;

        // La marque de lecture est un état personnel, écrit à chaque ouverture d'un fil : elle
        // n'est pas tracée au journal d'audit, qui s'y noierait sans rien apprendre.
        if (membership.MarkReadUpTo(target, DateTimeOffset.UtcNow))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return ApplicationResult<MessagingUnreadCountResponse>.Success(await CountUnreadAsync(userId, cancellationToken));
    }

    public async Task<ApplicationResult<ConversationMessageResponse>> WithdrawAsync(
        Guid conversationId,
        Guid messageId,
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<ConversationMessageResponse>.NotFound(AccountRequired);
        }

        if (!await IsParticipantAsync(conversationId, userId, cancellationToken))
        {
            return ApplicationResult<ConversationMessageResponse>.NotFound(ConversationNotFound);
        }

        var message = await dbContext.Set<ConversationMessage>()
            .SingleOrDefaultAsync(current => current.Id == messageId && current.ConversationId == conversationId, cancellationToken);

        if (message is null)
        {
            return ApplicationResult<ConversationMessageResponse>.NotFound("Message introuvable.");
        }

        try
        {
            message.Withdraw(userId, DateTimeOffset.UtcNow);
        }
        catch (UnauthorizedAccessException exception)
        {
            return MessageValidation(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return ApplicationResult<ConversationMessageResponse>.Conflict(exception.Message);
        }

        // Retirer efface aussi les liens vers la GED : il ne reste du message que sa place.
        var links = await dbContext.Set<ConversationMessageDocument>()
            .Where(link => link.MessageId == messageId)
            .ToArrayAsync(cancellationToken);

        dbContext.RemoveRange(links);

        await WriteAuditAsync(
            "messaging.message.withdrawn",
            conversationId,
            actor,
            new
            {
                ConversationId = conversationId,
                MessageId = messageId,
                message.Sequence
            },
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        var participants = await LoadParticipantsAsync(conversationId, cancellationToken);
        var authors = await LoadAccountsAsync([userId], cancellationToken);

        return ApplicationResult<ConversationMessageResponse>.Success(Map(message, userId, authors, [], participants));
    }

    public async Task<ApplicationResult<MessagingUnreadCountResponse>> GetUnreadCountAsync(
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<MessagingUnreadCountResponse>.NotFound(AccountRequired);
        }

        return ApplicationResult<MessagingUnreadCountResponse>.Success(await CountUnreadAsync(userId, cancellationToken));
    }

    public async Task<ApplicationResult<IReadOnlyList<MessagingRecipientResponse>>> ListRecipientsAsync(
        OperationContext actor,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return ApplicationResult<IReadOnlyList<MessagingRecipientResponse>>.NotFound(AccountRequired);
        }

        var accounts = await dbContext.Users
            .AsNoTracking()
            .Where(user => user.IsActive && user.Id != userId)
            .Select(user => new MessagingRecipientResponse(user.UserName, user.DisplayName))
            .ToArrayAsync(cancellationToken);

        IReadOnlyList<MessagingRecipientResponse> ordered = accounts
            .OrderBy(account => account.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(account => account.UserName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return ApplicationResult<IReadOnlyList<MessagingRecipientResponse>>.Success(ordered);
    }

    /// <summary>
    /// Les messages des autres, non retirés, au-delà de la marque de lecture de l'appelant. Une
    /// seule requête, calculée en base : c'est elle que chaque poste pose toutes les 60 s.
    /// </summary>
    private async Task<MessagingUnreadCountResponse> CountUnreadAsync(Guid userId, CancellationToken cancellationToken)
    {
        var perConversation = await UnreadQuery(userId)
            .GroupBy(unread => unread.ConversationId)
            .Select(group => group.Count())
            .ToArrayAsync(cancellationToken);

        return new MessagingUnreadCountResponse(perConversation.Sum(), perConversation.Length);
    }

    private IQueryable<ConversationMessage> UnreadQuery(Guid userId) =>
        from participant in dbContext.Set<ConversationParticipant>().AsNoTracking()
        where participant.UserId == userId
        join message in dbContext.Set<ConversationMessage>().AsNoTracking()
            on participant.ConversationId equals message.ConversationId
        where message.Sequence > participant.LastReadSequence
            && message.AuthorUserId != userId
            && message.WithdrawnAt == null
        select message;

    private async Task<IReadOnlyList<ConversationSummaryResponse>> SummarizeAsync(
        IReadOnlyList<Conversation> conversations,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (conversations.Count == 0)
        {
            return [];
        }

        var ids = conversations.Select(conversation => conversation.Id).ToArray();

        var members = await dbContext.Set<ConversationParticipant>()
            .AsNoTracking()
            .Where(participant => ids.Contains(participant.ConversationId))
            .Join(
                dbContext.Users.AsNoTracking(),
                participant => participant.UserId,
                user => user.Id,
                (participant, user) => new { participant.ConversationId, participant.UserId, user.DisplayName })
            .ToArrayAsync(cancellationToken);

        var unread = await UnreadQuery(userId)
            .Where(message => ids.Contains(message.ConversationId))
            .GroupBy(message => message.ConversationId)
            .Select(group => new { ConversationId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.ConversationId, row => row.Count, cancellationToken);

        var lastMessages = await (
                from message in dbContext.Set<ConversationMessage>().AsNoTracking()
                join conversation in dbContext.Set<Conversation>().AsNoTracking()
                    on message.ConversationId equals conversation.Id
                where ids.Contains(conversation.Id) && message.Sequence == conversation.MessageCount
                select new { message.ConversationId, message.AuthorUserId, message.Body })
            .ToDictionaryAsync(row => row.ConversationId, cancellationToken);

        var names = members
            .GroupBy(member => member.UserId)
            .ToDictionary(group => group.Key, group => group.First().DisplayName);

        return conversations
            .Select(conversation =>
            {
                lastMessages.TryGetValue(conversation.Id, out var last);

                var preview = last is null
                    ? null
                    : last.Body is null
                        ? "Message retiré"
                        : last.Body.Length <= PreviewLength ? last.Body : last.Body[..PreviewLength] + "…";

                return new ConversationSummaryResponse(
                    conversation.Id,
                    conversation.Subject,
                    conversation.LinkedSubjectType,
                    conversation.LinkedSubjectId,
                    conversation.LinkedSubjectReference,
                    members
                        .Where(member => member.ConversationId == conversation.Id && member.UserId != userId)
                        .Select(member => member.DisplayName)
                        .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                        .ToArray(),
                    conversation.MessageCount,
                    unread.GetValueOrDefault(conversation.Id),
                    conversation.LastMessageAt,
                    preview,
                    last is null
                        ? null
                        : last.AuthorUserId == userId
                            ? "Vous"
                            : names.GetValueOrDefault(last.AuthorUserId));
            })
            .ToArray();
    }

    private Task<bool> IsParticipantAsync(Guid conversationId, Guid userId, CancellationToken cancellationToken) =>
        dbContext.Set<ConversationParticipant>()
            .AsNoTracking()
            .AnyAsync(participant => participant.ConversationId == conversationId && participant.UserId == userId, cancellationToken);

    private async Task<IReadOnlyList<ParticipantRow>> LoadParticipantsAsync(Guid conversationId, CancellationToken cancellationToken) =>
        await dbContext.Set<ConversationParticipant>()
            .AsNoTracking()
            .Where(participant => participant.ConversationId == conversationId)
            .Join(
                dbContext.Users.AsNoTracking(),
                participant => participant.UserId,
                user => user.Id,
                (participant, user) => new ParticipantRow(
                    participant.UserId,
                    user.UserName,
                    user.DisplayName,
                    user.IsActive,
                    participant.LastReadSequence,
                    participant.LastReadAt))
            .ToArrayAsync(cancellationToken);

    private async Task<IReadOnlyDictionary<Guid, (string UserName, string DisplayName)>> LoadAccountsAsync(
        IEnumerable<Guid> userIds,
        CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToArray();

        var rows = await dbContext.Users
            .AsNoTracking()
            .Where(user => ids.Contains(user.Id))
            .Select(user => new { user.Id, user.UserName, user.DisplayName })
            .ToArrayAsync(cancellationToken);

        return rows.ToDictionary(row => row.Id, row => (row.UserName, row.DisplayName));
    }

    /// <summary>
    /// Les pièces citées par leur référence, à condition que TOUS les participants puissent déjà
    /// les consulter : droit de lecture de la GED, pièce active, unité dans leur périmètre (une
    /// pièce sans unité appartient au groupe). La première raison de refus est rendue telle
    /// qu'on la montrera.
    /// </summary>
    private async Task<(IReadOnlyList<StoredDocument> Documents, string? Error)> ResolveDocumentsAsync(
        IReadOnlyList<string>? references,
        IReadOnlyList<Guid> participantIds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var wanted = (references ?? [])
            .Where(reference => !string.IsNullOrWhiteSpace(reference))
            .Select(reference => reference.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (wanted.Length == 0)
        {
            return ([], null);
        }

        if (wanted.Length > ConversationMessageDocument.MaxPerMessage)
        {
            return ([], $"Un message cite {ConversationMessageDocument.MaxPerMessage} pièces au plus.");
        }

        var candidates = wanted.Concat(wanted.Select(reference => reference.ToUpperInvariant())).Distinct().ToArray();

        var documents = await dbContext.Set<StoredDocument>()
            .AsNoTracking()
            .Where(document => candidates.Contains(document.Reference))
            .ToArrayAsync(cancellationToken);

        foreach (var reference in wanted)
        {
            var document = documents.FirstOrDefault(current => string.Equals(current.Reference, reference, StringComparison.OrdinalIgnoreCase));

            if (document is null)
            {
                return ([], $"Pièce introuvable dans la GED : {reference}.");
            }

            if (!document.IsActive)
            {
                return ([], $"La pièce {document.Reference} est retirée de la GED : elle ne se cite plus.");
            }
        }

        var readKeys = PermissionRegistry.AcceptedClaims(PermissionCatalog.DocumentRead)
            .Select(key => key.ToLowerInvariant())
            .ToArray();

        var readers = await dbContext.Set<UserRole>()
            .AsNoTracking()
            .Where(link => participantIds.Contains(link.UserId)
                && link.Role.Permissions.Any(granted => readKeys.Contains(granted.Permission.Key)))
            .Select(link => link.UserId)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        var accounts = await LoadAccountsAsync(participantIds, cancellationToken);

        foreach (var participantId in participantIds)
        {
            var name = accounts.TryGetValue(participantId, out var account) ? account.DisplayName : "Un participant";

            if (!readers.Contains(participantId))
            {
                return ([], $"{name} ne consulte pas la GED : une pièce citée ne lui serait pas accessible.");
            }

            var scope = await unitScopes.GetForUserAsync(participantId, now, cancellationToken);

            var outside = documents.FirstOrDefault(document => document.HotelUnitCode is { } unit && !scope.Allows(unit));

            if (outside is not null)
            {
                return ([], $"{name} n'est pas affecté à l'unité {outside.HotelUnitCode} : la pièce {outside.Reference} ne lui est pas accessible.");
            }
        }

        var ordered = wanted
            .Select(reference => documents.First(current => string.Equals(current.Reference, reference, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(document => document.Id)
            .ToArray();

        return (ordered, null);
    }

    private void AddDocumentLinks(Guid messageId, IReadOnlyList<StoredDocument> documents)
    {
        foreach (var document in documents)
        {
            dbContext.Add(new ConversationMessageDocument(messageId, document.Id, document.Reference, document.Title));
        }
    }

    private static ConversationMessageResponse Map(
        ConversationMessage message,
        Guid userId,
        IReadOnlyDictionary<Guid, (string UserName, string DisplayName)> authors,
        IEnumerable<ConversationMessageDocument> links,
        IReadOnlyList<ParticipantRow> participants)
    {
        (string UserName, string DisplayName) author =
            authors.TryGetValue(message.AuthorUserId, out var known) ? known : ("?", "?");
        var isMine = message.AuthorUserId == userId;

        return new ConversationMessageResponse(
            message.Id,
            message.Sequence,
            author.UserName,
            author.DisplayName,
            isMine,
            message.Body,
            message.SentAt,
            message.WithdrawnAt,
            message.IsWithdrawn
                ? []
                : links.Select(link => new MessageDocumentLinkResponse(link.DocumentId, link.DocumentReference, link.DocumentTitle)).ToArray(),
            participants.Count(participant => participant.UserId != message.AuthorUserId && participant.LastReadSequence >= message.Sequence),
            isMine && !message.IsWithdrawn);
    }

    private static ApplicationResult<ConversationDetailResponse> DetailValidation(string message) =>
        ApplicationResult<ConversationDetailResponse>.Validation(message);

    private static ApplicationResult<ConversationMessageResponse> MessageValidation(string message) =>
        ApplicationResult<ConversationMessageResponse>.Validation(message);

    // ArgumentException ajoute « (Parameter 'x') » au message : l'utilisateur n'a pas à le lire.
    private static string StripParameterName(ArgumentException exception) =>
        exception.ParamName is null
            ? exception.Message
            : exception.Message.Replace($" (Parameter '{exception.ParamName}')", string.Empty, StringComparison.Ordinal);

    private async Task WriteAuditAsync(
        string action,
        Guid entityId,
        OperationContext actor,
        object details,
        CancellationToken cancellationToken)
    {
        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                actor.UserId,
                actor.UserName,
                action,
                AuditEntityName,
                entityId.ToString(),
                actor.IpAddress,
                JsonSerializer.Serialize(details)),
            cancellationToken);
    }

    private sealed record ParticipantRow(
        Guid UserId,
        string UserName,
        string DisplayName,
        bool IsActive,
        int LastReadSequence,
        DateTimeOffset? LastReadAt);
}
