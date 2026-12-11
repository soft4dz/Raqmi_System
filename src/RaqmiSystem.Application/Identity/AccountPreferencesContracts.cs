using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Application.Identity;

/// <summary>
/// « Mes préférences » : ce que le compte a choisi, ce qui s'applique réellement aujourd'hui, et
/// les choix permis. Les choix voyagent avec les valeurs pour que l'écran ne propose jamais ce que
/// le serveur refuserait : un écran sans la permission, une unité hors du périmètre.
/// </summary>
/// <param name="HomeScreenKey">Écran d'accueil choisi ; nul = l'accueil.</param>
/// <param name="HomeTabIndex">
/// Onglet à ouvrir après la connexion : celui de l'écran choisi s'il est encore permis, sinon nul
/// (l'accueil).
/// </param>
/// <param name="HomeScreenUnavailable">
/// Vrai quand l'écran choisi n'est plus permis (permission retirée) : le client ouvre l'accueil et
/// l'écran de préférences le signale.
/// </param>
/// <param name="DefaultUnitCode">Unité choisie, telle qu'enregistrée.</param>
/// <param name="EffectiveDefaultUnitCode">
/// Unité réellement présélectionnée : la choisie si elle est encore permise ; sinon, pour un compte
/// restreint, la première unité affectée ; sinon aucune.
/// </param>
public sealed record AccountPreferencesResponse(
    string? HomeScreenKey,
    int? HomeTabIndex,
    bool HomeScreenUnavailable,
    string? DefaultUnitCode,
    string? EffectiveDefaultUnitCode,
    AppearancePreference? Appearance,
    DensityPreference? Density,
    NumberFormatPreference NumberFormat,
    IReadOnlyList<AlertSourceKind> MutedAlertKinds,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<HomeScreenChoice> HomeScreenChoices,
    IReadOnlyList<DefaultUnitChoice> UnitChoices,
    IReadOnlyList<AlertSourceKind> MuteableAlertKinds);

/// <summary>Un écran que le compte peut choisir comme accueil.</summary>
/// <param name="Path">« Domaine › Module », pour distinguer deux écrans de même nom.</param>
public sealed record HomeScreenChoice(string Key, int TabIndex, string Label, string Path);

/// <summary>Une unité que le compte peut choisir par défaut.</summary>
public sealed record DefaultUnitChoice(string Code, string Name);

/// <summary>
/// Remplace TOUTES les préférences (PUT). Un champ nul efface la préférence correspondante ; une
/// liste d'alertes nulle vaut liste vide.
/// </summary>
public sealed record UpdateAccountPreferencesRequest(
    string? HomeScreenKey,
    string? DefaultUnitCode,
    AppearancePreference? Appearance,
    DensityPreference? Density,
    NumberFormatPreference? NumberFormat,
    IReadOnlyList<AlertSourceKind>? MutedAlertKinds);
