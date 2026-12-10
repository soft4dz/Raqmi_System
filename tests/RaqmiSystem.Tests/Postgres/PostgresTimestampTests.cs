using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Crm;
using RaqmiSystem.Domain.Mice;

namespace RaqmiSystem.Tests.Postgres;

/// <summary>
/// Les dates qui passent de l'API a PostgreSQL. SQLite accepte n'importe quel DateTime ou
/// DateTimeOffset ; Npgsql, lui, refuse d'ecrire un decalage autre que 0 dans un timestamptz et un
/// DateTime sans fuseau (Kind=Unspecified) dans un timestamptz. Ces deux refus faisaient tomber en
/// 500 la saisie d'une interaction CRM (heure d'Alger, +01:00) et TOUTE creation d'evenement MICE :
/// la suite SQLite etait verte, le jeu de demonstration sur PostgreSQL ne l'etait pas.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class PostgresTimestampTests(PostgresDatabaseFixture fixture)
{
    [PostgresFact]
    public async Task Une_interaction_CRM_a_l_heure_d_Alger_s_enregistre_au_meme_instant()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var algiers = new DateTimeOffset(2026, 12, 10, 9, 30, 0, TimeSpan.FromHours(1));
        var interaction = new GuestInteraction(
            $"CLI-{suffix}",
            algiers,
            InteractionChannel.Phone,
            InteractionDirection.Inbound,
            "Demande de devis",
            "tests");

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.Customers.Add(new Customer($"CLI-{suffix}", "Client PostgreSQL", CustomerType.Individual));
            dbContext.GuestInteractions.Add(interaction);
            await dbContext.SaveChangesAsync();
        }

        await using var reader = fixture.CreateDbContext();
        var saved = await reader.GuestInteractions.SingleAsync(item => item.Id == interaction.Id);

        Assert.Equal(algiers.UtcDateTime, saved.OccurredAt.UtcDateTime);
    }

    [PostgresFact]
    public async Task Un_evenement_MICE_garde_l_heure_murale_de_sa_salle()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var booking = new EventBooking(
            $"U{suffix}",
            $"EVT-{suffix}",
            $"SALLE-{suffix}",
            $"CLI-{suffix}",
            "Seminaire",
            new DateOnly(2027, 3, 15),
            new TimeOnly(9, 0),
            durationMinutes: 240,
            setupMinutes: 60,
            teardownMinutes: 30,
            EventSetupStyle.Theatre,
            expectedAttendance: 40);
        booking.MarkCreated("tests", DateTimeOffset.UtcNow);

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.EventBookings.Add(booking);
            await dbContext.SaveChangesAsync();
        }

        await using var reader = fixture.CreateDbContext();
        var saved = await reader.EventBookings.SingleAsync(item => item.Id == booking.Id);

        // 9 h moins une heure de mise en place, 13 h plus une demi-heure de rangement : l'heure
        // de la salle, sans conversion de fuseau a l'aller ni au retour.
        Assert.Equal(new DateTime(2027, 3, 15, 8, 0, 0), saved.OccupiedFrom);
        Assert.Equal(new DateTime(2027, 3, 15, 13, 30, 0), saved.OccupiedTo);
    }
}
