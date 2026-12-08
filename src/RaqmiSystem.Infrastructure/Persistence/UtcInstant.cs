using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace RaqmiSystem.Infrastructure.Persistence;

/// <summary>
/// Conversion d'un instant <see cref="DateTimeOffset"/> vers son UTC, et retour.
///
/// POURQUOI ELLE EXISTE. PostgreSQL stocke nativement un <c>DateTimeOffset</c> en
/// <c>timestamptz</c>, mais le fournisseur SQLite - celui sur lequel tourne l'essentiel de la
/// suite de tests - REFUSE de trier sur ce type : <c>ORDER BY</c> leve
/// <c>NotSupportedException</c>. Sans conversion, lister des lignes par date d'enregistrement
/// casse en test alors que la meme requete fonctionne en production, et le defaut n'apparait
/// qu'apres la mise en service.
///
/// Elle ne change RIEN au stockage PostgreSQL (la colonne reste <c>timestamp with time zone</c>)
/// ni a la semantique : ces modules n'ont jamais eu besoin de l'offset d'origine, seulement de
/// l'instant.
///
/// Le module Points de vente porte la meme conversion sous <c>PosInstant</c>, ecrite avant
/// celle-ci ; elle n'est pas rapatriee ici pour ne pas toucher un module livre sans raison.
/// </summary>
public static class UtcInstant
{
    public static readonly ValueConverter<DateTimeOffset, DateTime> Converter = new(
        value => value.UtcDateTime,
        value => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)));
}
