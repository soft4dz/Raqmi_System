using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Mes preferences (module 1.7, domaine 01 Mon espace).
///
/// Lecture et enregistrement en BLOC : le serveur remplace toutes les preferences a chaque
/// enregistrement (PUT), l'ecran envoie donc toujours l'ensemble de ce qu'il affiche. Une
/// preference « aucune » est envoyee nulle et efface celle du compte.
///
/// APRES L'ENREGISTREMENT, la fenetre applique aussitot ce qui peut l'etre sur ce poste (format
/// des nombres, apparence, densite) : c'est elle qui possede la fenetre et les ecrans a mettre a
/// jour, d'ou l'evenement <see cref="PreferencesSaved"/>.
/// </summary>
public partial class AccountPreferencesView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    private bool loading;

    private bool dirty;

    public AccountPreferencesView() => InitializeComponent();

    /// <summary>Les preferences viennent d'etre enregistrees : la fenetre les applique.</summary>
    public event EventHandler<AccountPreferencesResponse>? PreferencesSaved;

    public void Initialize(ModuleViewContext value) => context = value;

    public void ResetState()
    {
        generation++;
        loading = true;

        try
        {
            HomeScreenComboBox.ItemsSource = null;
            UnitComboBox.ItemsSource = null;
            MutedKindsList.ItemsSource = null;
            HomeScreenNoticeText.Visibility = Visibility.Collapsed;
            UnitNoticeText.Visibility = Visibility.Collapsed;
            NoMuteableKindsText.Visibility = Visibility.Collapsed;
            UpdatedText.Text = string.Empty;
            AppearanceNoneRadio.IsChecked = true;
            DensityNoneRadio.IsChecked = true;
            NumberWindowsRadio.IsChecked = true;
        }
        finally
        {
            loading = false;
        }

        SetDirty(false);
    }

    public Task LoadAsync() => Run(LoadInnerAsync);

    private async Task Run(Func<Task> action)
    {
        if (context?.CurrentUserId is null || busy)
        {
            return;
        }

        busy = true;
        IsEnabled = false;

        try
        {
            await context.RunAsync(action);
        }
        finally
        {
            busy = false;
            IsEnabled = true;
        }
    }

    private async Task LoadInnerAsync()
    {
        var current = context!;
        var token = generation;
        var preferences = await current.ApiClient.GetMyPreferencesAsync(current.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        Show(preferences);
    }

    private void Show(AccountPreferencesResponse preferences)
    {
        loading = true;

        try
        {
            // ---- Ecran d'accueil : « Accueil » d'abord, puis les ecrans permis.
            var screens = new List<Choice> { new(null, "Accueil (Mon espace du jour)") };
            screens.AddRange(preferences.HomeScreenChoices
                .OrderBy(screen => screen.Path, StringComparer.CurrentCulture)
                .ThenBy(screen => screen.Label, StringComparer.CurrentCulture)
                .Select(screen => new Choice(screen.Key, $"{screen.Label}  —  {screen.Path}")));

            HomeScreenComboBox.ItemsSource = screens;
            HomeScreenComboBox.SelectedItem = screens.FirstOrDefault(choice => choice.Value == preferences.HomeScreenKey)
                ?? screens[0];

            HomeScreenNoticeText.Text = "L'écran choisi n'est plus autorisé pour votre profil : l'application s'ouvre sur l'accueil. Choisissez un autre écran.";
            HomeScreenNoticeText.Visibility = preferences.HomeScreenUnavailable ? Visibility.Visible : Visibility.Collapsed;

            // ---- Unite par defaut.
            var units = new List<Choice> { new(null, "Aucune") };
            units.AddRange(preferences.UnitChoices.Select(unit => new Choice(unit.Code, $"{unit.Code} — {unit.Name}")));

            UnitComboBox.ItemsSource = units;

            var replaced = preferences.DefaultUnitCode is not null
                && !string.Equals(preferences.DefaultUnitCode, preferences.EffectiveDefaultUnitCode, StringComparison.OrdinalIgnoreCase);

            // L'unite affichee est celle qui s'APPLIQUE : si l'unite choisie n'est plus permise,
            // enregistrer tel quel adopte la valeur de repli plutot qu'une unite refusee.
            UnitComboBox.SelectedItem = units.FirstOrDefault(choice =>
                    string.Equals(choice.Value, preferences.EffectiveDefaultUnitCode, StringComparison.OrdinalIgnoreCase))
                ?? units[0];

            UnitNoticeText.Text = preferences.EffectiveDefaultUnitCode is { } fallback
                ? $"L'unité {preferences.DefaultUnitCode} n'est plus active ou ne vous est plus affectée : {fallback} la remplace."
                : $"L'unité {preferences.DefaultUnitCode} n'est plus active ou ne vous est plus affectée.";
            UnitNoticeText.Visibility = replaced ? Visibility.Visible : Visibility.Collapsed;

            // ---- Apparence et densite.
            AppearanceNoneRadio.IsChecked = preferences.Appearance is null;
            AppearanceSystemRadio.IsChecked = preferences.Appearance == AppearancePreference.System;
            AppearanceLightRadio.IsChecked = preferences.Appearance == AppearancePreference.Light;
            AppearanceDarkRadio.IsChecked = preferences.Appearance == AppearancePreference.Dark;

            DensityNoneRadio.IsChecked = preferences.Density is null;
            DensityComfortableRadio.IsChecked = preferences.Density == DensityPreference.Comfortable;
            DensityCompactRadio.IsChecked = preferences.Density == DensityPreference.Compact;

            // ---- Format des nombres.
            NumberWindowsRadio.IsChecked = preferences.NumberFormat != NumberFormatPreference.Standard;
            NumberStandardRadio.IsChecked = preferences.NumberFormat == NumberFormatPreference.Standard;

            // ---- Alertes coupees.
            var muted = preferences.MutedAlertKinds.ToHashSet();
            var kinds = preferences.MuteableAlertKinds
                .Select(kind => new MutedKindRow(kind, ModuleEnumLabels.Describe(kind), muted.Contains(kind)))
                .ToList();

            // La coche passe par la liaison, pas par un evenement de la case : les cases sont
            // generees APRES ce chargement, et leur premier affichage ne doit rien salir.
            foreach (var kind in kinds)
            {
                kind.PropertyChanged += (_, _) => SetDirty(true);
            }

            MutedKindsList.ItemsSource = kinds;
            NoMuteableKindsText.Visibility = kinds.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            UpdatedText.Text = preferences.UpdatedAt is { } updated
                ? $"Dernier enregistrement le {updated.ToString("dd/MM/yyyy à HH:mm", CultureInfo.CurrentCulture)}."
                : "Aucune préférence enregistrée : chaque poste applique ses propres réglages.";
        }
        finally
        {
            loading = false;
        }

        SetDirty(false);
    }

    private UpdateAccountPreferencesRequest BuildRequest()
    {
        AppearancePreference? appearance =
            AppearanceSystemRadio.IsChecked == true ? AppearancePreference.System
            : AppearanceLightRadio.IsChecked == true ? AppearancePreference.Light
            : AppearanceDarkRadio.IsChecked == true ? AppearancePreference.Dark
            : null;

        DensityPreference? density =
            DensityComfortableRadio.IsChecked == true ? DensityPreference.Comfortable
            : DensityCompactRadio.IsChecked == true ? DensityPreference.Compact
            : null;

        var muted = (MutedKindsList.ItemsSource as IEnumerable<MutedKindRow> ?? [])
            .Where(row => row.IsMuted)
            .Select(row => row.Kind)
            .ToList();

        return new UpdateAccountPreferencesRequest(
            (HomeScreenComboBox.SelectedItem as Choice)?.Value,
            (UnitComboBox.SelectedItem as Choice)?.Value,
            appearance,
            density,
            NumberStandardRadio.IsChecked == true ? NumberFormatPreference.Standard : NumberFormatPreference.Windows,
            muted);
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        await Run(async () =>
        {
            var current = context!;
            var token = generation;
            var saved = await current.ApiClient.UpdateMyPreferencesAsync(current.ApiBaseUrl, BuildRequest());

            if (token != generation)
            {
                return;
            }

            Show(saved);
            current.SetStatus("Préférences enregistrées. Elles vous suivront sur tous les postes.");
            PreferencesSaved?.Invoke(this, saved);
        });
    }

    private async void ReloadClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private void FieldChanged(object sender, RoutedEventArgs e)
    {
        if (!loading)
        {
            SetDirty(true);
        }
    }

    private void SetDirty(bool value)
    {
        dirty = value;
        SaveButton.IsEnabled = dirty;
        ReloadButton.IsEnabled = dirty;
    }

    /// <summary>Une entree de liste : la valeur envoyee au serveur (null = aucune) et son libelle.</summary>
    private sealed record Choice(string? Value, string Display);

    /// <summary>Une nature d'alerte, cochee quand le compte ne veut plus la recevoir.</summary>
    private sealed class MutedKindRow(AlertSourceKind kind, string label, bool isMuted) : INotifyPropertyChanged
    {
        private bool muted = isMuted;

        public event PropertyChangedEventHandler? PropertyChanged;

        public AlertSourceKind Kind { get; } = kind;

        public string Label { get; } = $"Alertes « {label} »";

        public bool IsMuted
        {
            get => muted;
            set
            {
                if (muted == value)
                {
                    return;
                }

                muted = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMuted)));
            }
        }
    }
}
