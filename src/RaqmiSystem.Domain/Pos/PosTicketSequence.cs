namespace RaqmiSystem.Domain.Pos;

/// <summary>
/// Le compteur de tickets d'un point de vente pour une journee metier donnee.
///
/// POURQUOI UN COMPTEUR ET NON UN IDENTIFIANT TECHNIQUE. Le numero de ticket est la reference que
/// le module donne aux TROIS autres modules : elle devient la reference de l'encaissement en
/// tresorerie, la reference d'idempotence de la sortie de stock, et la cle d'idempotence de la
/// ligne posee sur le folio. Un identifiant technique ferait le meme travail pour la machine et
/// aucun pour l'humain : personne ne rapproche un bordereau de caisse avec un GUID.
///
/// Le compteur repart a 1 CHAQUE JOURNEE METIER et par point de vente : c'est ce que lit un
/// caissier ("ticket 42 du bar, service du 14"), et cela evite un compteur unique qui deviendrait
/// un point de contention entre tous les points de vente d'un groupe.
///
/// <see cref="LastNumber"/> est un jeton de concurrence : deux ouvertures simultanees ne peuvent
/// pas allouer le meme numero, la seconde est refusee et rejoue. Meme mecanique que
/// <c>JournalSequence</c> en comptabilite, pour la meme raison.
/// </summary>
public sealed class PosTicketSequence
{
    private PosTicketSequence()
    {
    }

    public PosTicketSequence(Guid outletId, DateOnly businessDate)
    {
        OutletId = outletId;
        BusinessDate = businessDate;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid OutletId { get; private set; }

    public DateOnly BusinessDate { get; private set; }

    public int LastNumber { get; private set; }

    /// <summary>
    /// Alloue le numero suivant et rend le libelle complet du ticket, de la forme
    /// <c>T-20260914-0042</c> : la journee metier puis le rang du jour, tries naturellement.
    /// </summary>
    public string AllocateNext()
    {
        if (LastNumber >= 9999)
        {
            throw new InvalidOperationException(
                "Le compteur de tickets de la journee est epuise (9999). Cloturez la journee metier du point de vente.");
        }

        LastNumber++;

        return $"T-{BusinessDate:yyyyMMdd}-{LastNumber:D4}";
    }
}
