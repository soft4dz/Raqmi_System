using RaqmiSystem.Domain.Workspace;

namespace RaqmiSystem.Tests;

/// <summary>
/// Règles de la ligne d'un événement personnel (module 1.11) : bornes, durée, rappel, et le calcul
/// à la lecture du rappel dû.
/// </summary>
public sealed class CalendarEventTests
{
    private static readonly Guid Owner = Guid.NewGuid();

    private static readonly DateTimeOffset Nine = new(2026, 12, 15, 9, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void Un_evenement_garde_ses_bornes_en_UTC_et_normalise_ses_textes()
    {
        var calendarEvent = new CalendarEvent(Owner, "  Banque  ", Nine, Nine.AddHours(1), false, "  Agence  ", "   ", 15);

        Assert.Equal("Banque", calendarEvent.Title);
        Assert.Equal("Agence", calendarEvent.Location);
        Assert.Null(calendarEvent.Note);
        Assert.Equal(TimeSpan.Zero, calendarEvent.StartsAt.Offset);
        Assert.Equal(Nine.UtcDateTime, calendarEvent.StartsAt.UtcDateTime);
        Assert.Equal(Nine.AddMinutes(-15), calendarEvent.ReminderAt);
    }

    [Fact]
    public void Les_bornes_et_le_rappel_sont_controles()
    {
        Assert.Throws<ArgumentException>(() => new CalendarEvent(Guid.Empty, "x", Nine, Nine, false, null, null, null));
        Assert.Throws<ArgumentException>(() => new CalendarEvent(Owner, " ", Nine, Nine, false, null, null, null));
        Assert.Throws<ArgumentException>(() => new CalendarEvent(Owner, new string('a', CalendarEvent.TitleMaxLength + 1), Nine, Nine, false, null, null, null));

        // Une fin avant le début, jamais ; un événement sans durée, oui.
        Assert.Throws<ArgumentException>(() => new CalendarEvent(Owner, "x", Nine, Nine.AddMinutes(-1), false, null, null, null));
        Assert.Equal(Nine.UtcDateTime, new CalendarEvent(Owner, "Appel", Nine, Nine, false, null, null, null).EndsAt.UtcDateTime);

        // Une journée entière dure ; un événement ne dépasse pas trente et un jours.
        Assert.Throws<ArgumentException>(() => new CalendarEvent(Owner, "x", Nine, Nine, true, null, null, null));
        Assert.Throws<ArgumentException>(() => new CalendarEvent(Owner, "x", Nine, Nine.AddDays(CalendarEvent.MaxDurationDays).AddMinutes(1), false, null, null, null));
        _ = new CalendarEvent(Owner, "x", Nine, Nine.AddDays(CalendarEvent.MaxDurationDays), false, null, null, null);

        // Un rappel entre l'heure même et quatorze jours avant.
        Assert.Throws<ArgumentException>(() => new CalendarEvent(Owner, "x", Nine, Nine, false, null, null, -1));
        Assert.Throws<ArgumentException>(() => new CalendarEvent(Owner, "x", Nine, Nine, false, null, null, CalendarEvent.MaxReminderMinutes + 1));
        _ = new CalendarEvent(Owner, "x", Nine, Nine, false, null, null, 0);
        _ = new CalendarEvent(Owner, "x", Nine, Nine, false, null, null, CalendarEvent.MaxReminderMinutes);
    }

    [Fact]
    public void Le_rappel_est_du_de_son_heure_a_la_fin_de_l_evenement()
    {
        var meeting = new CalendarEvent(Owner, "Comité", Nine, Nine.AddHours(2), false, null, null, 30);

        Assert.False(meeting.IsReminderDue(Nine.AddMinutes(-31)));
        Assert.True(meeting.IsReminderDue(Nine.AddMinutes(-30)));
        Assert.True(meeting.IsReminderDue(Nine.AddMinutes(90)));
        Assert.False(meeting.IsReminderDue(Nine.AddHours(2)));

        // Sans durée, le rappel tient une heure après le début.
        var call = new CalendarEvent(Owner, "Appel", Nine, Nine, false, null, null, 0);
        Assert.True(call.IsReminderDue(Nine.AddMinutes(59)));
        Assert.False(call.IsReminderDue(Nine.AddHours(1)));

        // Sans rappel, jamais.
        var silent = new CalendarEvent(Owner, "Silence", Nine, Nine.AddHours(1), false, null, null, null);
        Assert.Null(silent.ReminderAt);
        Assert.False(silent.IsReminderDue(Nine));
    }

    [Fact]
    public void Modifier_deplace_le_rappel_avec_l_evenement()
    {
        var calendarEvent = new CalendarEvent(Owner, "Visite", Nine, Nine.AddHours(1), false, null, null, 60);

        calendarEvent.Update("Visite reportée", Nine.AddDays(1), Nine.AddDays(1).AddHours(1), false, "Salle B", "Apporter le dossier", 60);

        Assert.Equal("Visite reportée", calendarEvent.Title);
        Assert.Equal(Nine.AddDays(1).AddHours(-1), calendarEvent.ReminderAt);
        Assert.False(calendarEvent.IsReminderDue(Nine));

        // Un refus ne modifie rien.
        Assert.Throws<ArgumentException>(() => calendarEvent.Update("x", Nine, Nine.AddMinutes(-5), false, null, null, null));
        Assert.Equal("Visite reportée", calendarEvent.Title);
    }

    [Fact]
    public void Le_chevauchement_exclut_la_fin_sauf_pour_un_evenement_sans_duree()
    {
        var dayStart = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.FromHours(1));
        var nextDay = dayStart.AddDays(1);

        var allDay = new CalendarEvent(Owner, "Séminaire", dayStart, nextDay, true, null, null, null);
        Assert.True(allDay.Overlaps(dayStart, nextDay));
        Assert.False(allDay.Overlaps(nextDay, nextDay.AddDays(1)));

        var call = new CalendarEvent(Owner, "Appel", dayStart, dayStart, false, null, null, null);
        Assert.True(call.Overlaps(dayStart, nextDay));
        Assert.False(call.Overlaps(dayStart.AddDays(-1), dayStart));
    }
}
