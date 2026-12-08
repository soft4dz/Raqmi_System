using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// Les règles de forme de « Mes préférences » que le domaine tient seul : normalisation, valeurs
/// d'énumération, et la règle qui ne dépend de rien d'autre - une alerte urgente ne se coupe pas.
/// </summary>
public sealed class UserPreferencesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Un_compte_neuf_n_impose_rien()
    {
        var preferences = new UserPreferences(Guid.NewGuid(), Now);

        Assert.Null(preferences.HomeScreenKey);
        Assert.Null(preferences.DefaultUnitCode);
        Assert.Null(preferences.Appearance);
        Assert.Null(preferences.Density);
        Assert.Equal(NumberFormatPreference.Windows, preferences.NumberFormat);
        Assert.Empty(preferences.MutedAlertKinds);
        Assert.Throws<ArgumentException>(() => new UserPreferences(Guid.Empty, Now));
    }

    [Fact]
    public void Les_valeurs_sont_normalisees()
    {
        var preferences = new UserPreferences(Guid.NewGuid(), Now);

        preferences.Update(
            "  01.compte.securite.ma-securite  ",
            " alg-cen ",
            AppearancePreference.Light,
            DensityPreference.Comfortable,
            NumberFormatPreference.Standard,
            [AlertSourceKind.Opportunity, AlertSourceKind.Anomaly, AlertSourceKind.Opportunity],
            Now.AddHours(1));

        Assert.Equal("01.compte.securite.ma-securite", preferences.HomeScreenKey);
        Assert.Equal("ALG-CEN", preferences.DefaultUnitCode);
        Assert.Equal("Anomaly,Opportunity", preferences.MutedAlertKindCodes);
        Assert.Equal(Now.AddHours(1), preferences.UpdatedAt);

        // Une valeur blanche efface la préférence.
        preferences.Update(" ", "", null, null, NumberFormatPreference.Windows, [], Now);

        Assert.Null(preferences.HomeScreenKey);
        Assert.Null(preferences.DefaultUnitCode);
        Assert.Equal(string.Empty, preferences.MutedAlertKindCodes);
    }

    [Fact]
    public void Une_alerte_urgente_n_est_jamais_tue()
    {
        var preferences = new UserPreferences(Guid.NewGuid(), Now);
        preferences.Update(null, null, null, null, NumberFormatPreference.Windows, [AlertSourceKind.Anomaly], Now);

        Assert.True(preferences.Mutes(AlertSourceKind.Anomaly, AlertSeverity.Information));
        Assert.True(preferences.Mutes(AlertSourceKind.Anomaly, AlertSeverity.Attention));
        Assert.False(preferences.Mutes(AlertSourceKind.Anomaly, AlertSeverity.Urgent));
        Assert.False(preferences.Mutes(AlertSourceKind.Complaint, AlertSeverity.Information));
    }

    [Fact]
    public void Les_valeurs_hors_regles_sont_refusees()
    {
        var preferences = new UserPreferences(Guid.NewGuid(), Now);

        Assert.Throws<ArgumentException>(() => preferences.Update(
            null, null, null, null, NumberFormatPreference.Windows, [AlertSourceKind.Event], Now));

        Assert.Throws<ArgumentException>(() => preferences.Update(
            null, null, null, null, NumberFormatPreference.Windows, [(AlertSourceKind)99], Now));

        Assert.Throws<ArgumentOutOfRangeException>(() => preferences.Update(
            null, null, (AppearancePreference)9, null, NumberFormatPreference.Windows, [], Now));

        Assert.Throws<ArgumentOutOfRangeException>(() => preferences.Update(
            null, null, null, null, (NumberFormatPreference)0, [], Now));

        Assert.Throws<ArgumentException>(() => preferences.Update(
            new string('x', UserPreferences.HomeScreenKeyMaxLength + 1), null, null, null, NumberFormatPreference.Windows, [], Now));

        // Rien n'a été écrit par les tentatives refusées.
        Assert.Null(preferences.Appearance);
        Assert.Empty(preferences.MutedAlertKinds);
    }
}
