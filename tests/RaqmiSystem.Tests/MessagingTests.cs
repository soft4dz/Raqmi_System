using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Messaging;

namespace RaqmiSystem.Tests;

/// <summary>
/// Règles de la ligne de la messagerie interne (module 1.10), sans base : texte de 1 à 4 000
/// caractères, retrait par l'auteur seul et une fois, marque de lecture qui ne recule pas, rang
/// des messages sans trou, dossier lié en entier ou pas du tout.
/// </summary>
public sealed class MessagingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 30, 0, TimeSpan.Zero);

    private static readonly Guid Author = Guid.NewGuid();

    [Fact]
    public void Un_message_tient_en_4000_caracteres_et_n_est_jamais_vide()
    {
        var full = new ConversationMessage(Guid.NewGuid(), 1, Author, new string('x', ConversationMessage.BodyMaxLength), Now);
        Assert.Equal(ConversationMessage.BodyMaxLength, full.Body!.Length);

        // Les blancs de tête et de queue ne comptent pas.
        Assert.Equal("Bonjour", new ConversationMessage(Guid.NewGuid(), 1, Author, "  Bonjour \n", Now).Body);

        Assert.Throws<ArgumentException>(() => new ConversationMessage(Guid.NewGuid(), 1, Author, new string('x', ConversationMessage.BodyMaxLength + 1), Now));
        Assert.Throws<ArgumentException>(() => new ConversationMessage(Guid.NewGuid(), 1, Author, "   ", Now));
        Assert.Throws<ArgumentException>(() => new ConversationMessage(Guid.NewGuid(), 1, Author, null, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConversationMessage(Guid.NewGuid(), 0, Author, "Bonjour", Now));
    }

    [Fact]
    public void Seul_l_auteur_retire_son_message_une_fois_et_le_texte_disparait()
    {
        var message = new ConversationMessage(Guid.NewGuid(), 3, Author, "À retirer", Now);

        Assert.Throws<UnauthorizedAccessException>(() => message.Withdraw(Guid.NewGuid(), Now));
        Assert.False(message.IsWithdrawn);

        message.Withdraw(Author, Now.AddMinutes(1));

        Assert.True(message.IsWithdrawn);
        Assert.Null(message.Body);
        Assert.Equal(Now.AddMinutes(1), message.WithdrawnAt);
        Assert.Equal(3, message.Sequence);

        Assert.Throws<InvalidOperationException>(() => message.Withdraw(Author, Now.AddMinutes(2)));
    }

    [Fact]
    public void La_marque_de_lecture_avance_et_ne_recule_jamais()
    {
        var participant = new ConversationParticipant(Guid.NewGuid(), Guid.NewGuid(), Now);

        Assert.Equal(0, participant.LastReadSequence);
        Assert.Null(participant.LastReadAt);

        Assert.True(participant.MarkReadUpTo(4, Now));
        Assert.False(participant.MarkReadUpTo(2, Now.AddMinutes(1)));
        Assert.False(participant.MarkReadUpTo(4, Now.AddMinutes(1)));

        Assert.Equal(4, participant.LastReadSequence);
        Assert.Equal(Now, participant.LastReadAt);
    }

    [Fact]
    public void Les_rangs_se_suivent_et_datent_le_dernier_message()
    {
        var conversation = new Conversation("  Inventaire  ", null, null, null, Now);

        Assert.Equal("Inventaire", conversation.Subject);
        Assert.Equal(0, conversation.MessageCount);

        Assert.Equal(1, conversation.RegisterMessage(Now));
        Assert.Equal(2, conversation.RegisterMessage(Now.AddMinutes(5)));
        Assert.Equal(2, conversation.MessageCount);
        Assert.Equal(Now.AddMinutes(5), conversation.LastMessageAt);
    }

    [Fact]
    public void Un_dossier_se_lie_en_entier_ou_pas_du_tout()
    {
        var id = Guid.NewGuid();

        var linked = new Conversation(null, DocumentSubjectType.SupplierInvoice, id, "FF-2026-0001", Now);
        Assert.Null(linked.Subject);
        Assert.Equal(DocumentSubjectType.SupplierInvoice, linked.LinkedSubjectType);
        Assert.Equal(id, linked.LinkedSubjectId);
        Assert.Equal("FF-2026-0001", linked.LinkedSubjectReference);

        Assert.Throws<ArgumentException>(() => new Conversation(null, DocumentSubjectType.Complaint, null, "REC-1", Now));
        Assert.Throws<ArgumentException>(() => new Conversation(null, null, id, "REC-1", Now));
        Assert.Throws<ArgumentException>(() => new Conversation(null, DocumentSubjectType.Complaint, id, null, Now));
        Assert.Throws<ArgumentException>(() => new Conversation(null, (DocumentSubjectType)99, id, "X", Now));
        Assert.Throws<ArgumentException>(() => new Conversation(new string('s', Conversation.SubjectMaxLength + 1), null, null, null, Now));
    }
}
