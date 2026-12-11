namespace RaqmiSystem.Domain.Pos;

/// <summary>
/// Une table du plan de salle.
///
/// POURQUOI UNE TABLE PLUTOT QU'UN SIMPLE COMPTEUR. Le module ne connaissait qu'un nombre de
/// tables et un numero libre saisi a la main : rien ne disait qu'une table existait, combien elle
/// asseyait, ni ou elle se trouvait. Un serveur qui ouvre la table 14 dans un restaurant qui en
/// compte douze n'etait refuse que par une comparaison de bornes, et la salle n'etait affichable
/// nulle part.
///
/// <see cref="Row"/> et <see cref="Column"/> sont des coordonnees de GRILLE, pas des pixels : le
/// plan est une grille de salle, pas un dessin. C'est volontaire - une grille se saisit sans
/// souris, se relit sur un ecran tactile de mauvaise qualite, et ne se casse pas quand la fenetre
/// change de taille. Un vrai plan vectoriel serait plus joli et moins utilisable au comptoir.
///
/// Le numero 0 n'est jamais une table : il designe le COMPTOIR, une vente sans table, et c'est
/// pour cela qu'aucune <see cref="PosTable"/> ne porte le numero 0.
/// </summary>
public sealed class PosTable
{
    public const int LabelMaxLength = 40;

    public const int MaxNumber = 500;

    private PosTable()
    {
    }

    public PosTable(Guid outletId, int number, string label, int seats, int row, int column)
    {
        OutletId = outletId;
        Number = RequireNumber(number);
        Label = PosText.Require(label, nameof(label), LabelMaxLength);
        Seats = RequireSeats(seats);
        Row = RequireCoordinate(row, nameof(row));
        Column = RequireCoordinate(column, nameof(column));
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid OutletId { get; private set; }

    /// <summary>Numero affiche et saisi par le serveur. Unique par point de vente, jamais 0.</summary>
    public int Number { get; private set; }

    public string Label { get; private set; } = string.Empty;

    public int Seats { get; private set; }

    public int Row { get; private set; }

    public int Column { get; private set; }

    public bool IsActive { get; private set; } = true;

    public void Move(int row, int column)
    {
        Row = RequireCoordinate(row, nameof(row));
        Column = RequireCoordinate(column, nameof(column));
    }

    public void Describe(string label, int seats)
    {
        Label = PosText.Require(label, nameof(label), LabelMaxLength);
        Seats = RequireSeats(seats);
    }

    /// <summary>
    /// Retire la table du plan sans la supprimer : les tickets passes citent son numero, et le
    /// numero doit rester interdit a la reutilisation tant qu'ils existent.
    /// </summary>
    public void Retire()
    {
        IsActive = false;
    }

    public void Restore()
    {
        IsActive = true;
    }

    internal static int RequireNumber(int number)
    {
        if (number is < 1 or > MaxNumber)
        {
            throw new ArgumentException(
                $"Le numero de table doit etre compris entre 1 et {MaxNumber}. Le 0 designe le comptoir et n'est pas une table.",
                nameof(number));
        }

        return number;
    }

    private static int RequireSeats(int seats)
    {
        if (seats is < 1 or > 50)
        {
            throw new ArgumentException("Une table asseoit de 1 a 50 couverts.", nameof(seats));
        }

        return seats;
    }

    private static int RequireCoordinate(int value, string argumentName)
    {
        if (value is < 0 or > 49)
        {
            throw new ArgumentException("La grille du plan de salle va de 0 a 49.", argumentName);
        }

        return value;
    }
}
