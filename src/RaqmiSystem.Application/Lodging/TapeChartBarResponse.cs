namespace RaqmiSystem.Application.Lodging;

/// <summary>
/// Un bloc du planning. <paramref name="Kind"/> vaut "Reservation", "OutOfOrder", "OutOfService"
/// ou "Allotment" : les quatre choses qui peuvent occuper une ligne de plan, et qui ne se
/// deplacent pas de la meme facon.
///
/// AUCUNE COULEUR ICI, ET C'EST DELIBERE. Ce contrat portait un <c>Colour</c> hexadecimal calcule
/// par l'infrastructure : une decision d'apparence prise dans une couche qui ignore l'apparence
/// choisie sur le poste, d'ou un planning qui restait clair sur un ecran de nuit. Le client a
/// <c>Kind</c>, <c>Status</c> et <c>IsOverbooking</c> - tout ce qu'il faut pour decider lui-meme,
/// et il le fait dans PlanningBarPalette, contre les jetons du theme.
/// </summary>
public sealed record TapeChartBarResponse(
    string Kind,
    Guid? ReservationId,
    Guid? BlockId,
    string? Number,
    string? Label,
    string? Status,
    DateOnly From,
    DateOnly To,
    int Nights,
    string? CustomerCode,
    string? CustomerName,
    string? RoomTypeCode,
    int GuestCount,
    decimal? TotalAmount,
    decimal? Balance,
    bool IsOverbooking);
