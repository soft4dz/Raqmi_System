using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Treasury;

public enum CashSessionStatus
{
    Open = 1,
    Closed = 2,
    Validated = 3
}

/// <summary>
/// UNE SESSION DE CAISSE : un caissier, une caisse, un fond de caisse declare a l'ouverture,
/// les encaissements qu'il fait pendant son service, et la cloture ou il compte ce qu'il rend,
/// mode de paiement par mode de paiement.
///
/// CE QUE LA CLOTURE COMPARE. Pour chaque mode, le THEORIQUE est la somme des encaissements
/// confirmes rattaches a la session (plus le fond de caisse pour les especes) ; le COMPTE est ce
/// que le caissier declare avoir en main ; l'ECART = compte - theorique, signe (negatif : il
/// manque). Les trois sont figes ensemble a la cloture, ligne par ligne
/// (<see cref="CashSessionCount"/>, rendues par <see cref="Close"/> et enregistrees par le service) : on ne corrige jamais le theorique pour faire tomber l'ecart.
///
/// JUSTIFICATION. Un ecart dont la valeur absolue depasse le seuil de la caisse, sur un mode
/// quelconque, exige une justification ecrite ; sans elle la cloture est refusee.
///
/// IMMUABILITE. Une session close ne change plus : ni ses lignes, ni son fond, ni ses
/// encaissements (le service refuse d'annuler ou de confirmer un encaissement d'une session
/// close). Seule la validation par un responsable s'y ajoute - et ce responsable n'est jamais
/// le caissier lui-meme.
///
/// CONCURRENCE. <see cref="Version"/> est un jeton de concurrence optimiste : chaque encaissement
/// rattache « touche » la session (<see cref="Touch"/>), si bien qu'un encaissement et une
/// cloture simultanes ne peuvent pas aboutir tous les deux - sinon l'encaissement tomberait dans
/// une session deja comptee, hors de tout comptage.
/// </summary>
public sealed class CashSession : AuditableEntity
{
    public const int ActorMaxLength = 160;

    public const int JustificationMaxLength = 1000;

    public const int NotesMaxLength = 1000;

    private CashSession()
    {
    }

    public CashSession(
        Guid cashRegisterId,
        string hotelUnitCode,
        string cashierUserName,
        DateOnly businessDate,
        decimal openingFloat,
        DateTimeOffset openedAt)
    {
        CashRegisterId = cashRegisterId;
        HotelUnitCode = CashMoney.RequireText(hotelUnitCode, nameof(hotelUnitCode), 40).ToUpperInvariant();
        CashierUserName = CashMoney.RequireText(cashierUserName, nameof(cashierUserName), ActorMaxLength);
        BusinessDate = businessDate;
        OpeningFloat = CashMoney.Require(openingFloat, nameof(openingFloat));
        OpenedAt = openedAt;
        Status = CashSessionStatus.Open;
    }

    public Guid CashRegisterId { get; private set; }

    public string HotelUnitCode { get; private set; } = string.Empty;

    /// <summary>Le compte qui a ouvert la session et qui seul y encaisse.</summary>
    public string CashierUserName { get; private set; } = string.Empty;

    /// <summary>Date metier (Alger) de l'ouverture.</summary>
    public DateOnly BusinessDate { get; private set; }

    /// <summary>Fond de caisse depose dans le tiroir a l'ouverture.</summary>
    public decimal OpeningFloat { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public CashSessionStatus Status { get; private set; } = CashSessionStatus.Open;

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosedBy { get; private set; }

    /// <summary>Seuil de la caisse au moment de la cloture, fige avec elle.</summary>
    public decimal? VarianceThreshold { get; private set; }

    /// <summary>Somme des ecarts de tous les modes, figee a la cloture.</summary>
    public decimal? TotalVariance { get; private set; }

    public string? Justification { get; private set; }

    public DateTimeOffset? ValidatedAt { get; private set; }

    public string? ValidatedBy { get; private set; }

    public string? ValidationNotes { get; private set; }

    /// <summary>Nombre d'encaissements rattaches ou modifies : sert aussi de temoin de concurrence.</summary>
    public int Version { get; private set; }

    public bool IsOpen => Status == CashSessionStatus.Open;

    /// <summary>
    /// Marque un mouvement sur la session (encaissement rattache, confirme, modifie ou annule).
    /// Refuse sur une session close : c'est la garde d'immuabilite.
    /// </summary>
    public void Touch()
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("La session de caisse est close : elle n'accepte plus aucun mouvement.");
        }

        Version++;
    }

    /// <summary>
    /// Cloture. <paramref name="collectedByMethod"/> : encaissements confirmes de la session, par
    /// mode (le service les calcule, la session ajoute le fond aux especes).
    /// <paramref name="countedByMethod"/> : ce que le caissier a compte. Les especes doivent
    /// toujours etre comptees ; tout mode qui a recu de l'argent aussi.
    /// </summary>
    public IReadOnlyList<CashSessionCount> Close(
        IReadOnlyDictionary<PaymentMethod, decimal> collectedByMethod,
        IReadOnlyDictionary<PaymentMethod, decimal> countedByMethod,
        decimal varianceThreshold,
        string? justification,
        string closedBy,
        DateTimeOffset now)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette session de caisse est déjà close.");
        }

        var threshold = CashMoney.Require(varianceThreshold, nameof(varianceThreshold));

        foreach (var method in countedByMethod.Keys)
        {
            if (!Enum.IsDefined(method))
            {
                throw new ArgumentException("Mode de paiement inconnu dans le comptage.", nameof(countedByMethod));
            }
        }

        var methods = collectedByMethod
            .Where(pair => pair.Value != 0m)
            .Select(pair => pair.Key)
            .Concat(countedByMethod.Keys)
            .Append(PaymentMethod.Cash)
            .Distinct()
            .Order()
            .ToArray();

        var lines = new List<CashSessionCount>();

        foreach (var method in methods)
        {
            if (!countedByMethod.TryGetValue(method, out var counted))
            {
                throw new ArgumentException(
                    $"Le comptage du mode {MethodLabel(method)} est obligatoire : la session en a encaissé.",
                    nameof(countedByMethod));
            }

            collectedByMethod.TryGetValue(method, out var collected);
            var expected = method == PaymentMethod.Cash ? collected + OpeningFloat : collected;

            lines.Add(new CashSessionCount(
                Id,
                method,
                collected,
                expected,
                CashMoney.Require(counted, nameof(countedByMethod))));
        }

        var normalizedJustification = CashMoney.OptionalText(justification, nameof(justification), JustificationMaxLength);

        if (lines.Any(line => Math.Abs(line.Variance) > threshold) && normalizedJustification is null)
        {
            throw new ArgumentException(
                $"Un écart dépasse le seuil de la caisse ({threshold:0.00}) : une justification est obligatoire.",
                nameof(justification));
        }

        VarianceThreshold = threshold;
        TotalVariance = lines.Sum(line => line.Variance);
        Justification = normalizedJustification;
        ClosedAt = now;
        ClosedBy = CashMoney.RequireText(closedBy, nameof(closedBy), ActorMaxLength);
        Status = CashSessionStatus.Closed;
        Version++;

        return lines;
    }

    /// <summary>
    /// Validation de la cloture par un responsable. Separation des taches : celui qui a tenu la
    /// caisse ne valide jamais son propre ecart.
    /// </summary>
    public void Validate(string validatedBy, string? notes, DateTimeOffset now)
    {
        if (Status == CashSessionStatus.Open)
        {
            throw new InvalidOperationException("Une session ouverte ne se valide pas : elle doit d'abord être clôturée.");
        }

        if (Status == CashSessionStatus.Validated)
        {
            throw new InvalidOperationException("Cette session de caisse est déjà validée.");
        }

        var validator = CashMoney.RequireText(validatedBy, nameof(validatedBy), ActorMaxLength);

        if (string.Equals(validator, CashierUserName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Le caissier ne valide pas sa propre session : un autre responsable doit le faire.");
        }

        ValidationNotes = CashMoney.OptionalText(notes, nameof(notes), NotesMaxLength);
        ValidatedBy = validator;
        ValidatedAt = now;
        Status = CashSessionStatus.Validated;
        Version++;
    }

    public static string MethodLabel(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "espèces",
        PaymentMethod.Card => "carte",
        PaymentMethod.Cheque => "chèque",
        PaymentMethod.BankTransfer => "virement",
        _ => method.ToString()
    };
}

/// <summary>
/// Une ligne du comptage de cloture : un mode de paiement, ce que la session a encaisse, ce
/// qu'elle devait contenir (fond compris pour les especes), ce qui a ete compte, et l'ecart.
/// Ecrite une fois, a la cloture ; jamais modifiee.
/// </summary>
public sealed class CashSessionCount
{
    private CashSessionCount()
    {
    }

    public CashSessionCount(Guid cashSessionId, PaymentMethod method, decimal collected, decimal expected, decimal counted)
    {
        CashSessionId = cashSessionId;
        Method = method;
        Collected = collected;
        Expected = expected;
        Counted = counted;
        Variance = counted - expected;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CashSessionId { get; private set; }

    public PaymentMethod Method { get; private set; }

    /// <summary>Encaissements confirmes de la session pour ce mode.</summary>
    public decimal Collected { get; private set; }

    /// <summary>Theorique : encaisse, plus le fond de caisse pour les especes.</summary>
    public decimal Expected { get; private set; }

    public decimal Counted { get; private set; }

    /// <summary>Compte - theorique : negatif, il manque ; positif, il y a trop.</summary>
    public decimal Variance { get; private set; }
}
