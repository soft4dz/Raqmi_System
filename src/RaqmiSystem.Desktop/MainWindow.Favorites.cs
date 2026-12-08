using System.Collections.ObjectModel;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Navigation;
using RaqmiSystem.Desktop.Api;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop;

// « Mes favoris » (module 1.8) dans la fenetre : l'etoile du fil d'Ariane, la section en tete de
// la barre laterale et celle de l'accueil. Les trois surfaces lisent la MEME liste, celle que le
// serveur a rendue en dernier, et aucune ne la modifie sans passer par lui : un favori affiche est
// toujours un favori enregistre.
public partial class MainWindow
{
    // La derniere liste rendue par le serveur ; null = favoris indisponibles (hors session, profil
    // sans Mon espace, serveur anterieur au lot). L'etoile est alors masquee.
    private AccountFavoritesResponse? accountFavorites;

    // Les rangees de la section « Mes favoris » de la barre laterale : memes objets que les
    // rangees de domaine (ecran de l'arbre + tuile partagee), donc meme gabarit et meme etat actif.
    private readonly ObservableCollection<ModuleNavigationScreen> sidebarFavoriteRows = [];

    // AU MIEUX, comme les preferences : un serveur plus ancien ou un reseau capricieux laissent le
    // poste sans favoris, sans bloquer la connexion.
    private async Task LoadAccountFavoritesAsync()
    {
        if (!HasModulePermission(PermissionCatalog.WorkspaceRead))
        {
            ApplyAccountFavorites(null);
            return;
        }

        try
        {
            ApplyAccountFavorites(await apiClient.GetMyFavoritesAsync(ApiBaseUrlTextBox.Text));
        }
        catch (Exception exception) when (exception is ApiRequestFailedException
            or HttpRequestException
            or TaskCanceledException)
        {
            ApplyAccountFavorites(null);
        }
    }

    private void ApplyAccountFavorites(AccountFavoritesResponse? favorites)
    {
        accountFavorites = favorites;

        sidebarFavoriteRows.Clear();
        var tabs = new List<int>();

        // Le serveur ne rend que les ecrans permis ; le poste verifie encore qu'il sait les ouvrir
        // (onglet connu, tuile, garde de navigation) - une rangee qui ne mene nulle part est pire
        // que pas de rangee.
        foreach (var favorite in favorites?.Favorites ?? [])
        {
            if (CanOpenModule(favorite.TabIndex)
                && tilesByTab.TryGetValue(favorite.TabIndex, out var tile)
                && FunctionalArchitectureCatalog.TryGetPrimaryPath(favorite.TabIndex, out var path)
                && path is not null)
            {
                sidebarFavoriteRows.Add(new ModuleNavigationScreen(path.Screen, tile));
                tabs.Add(favorite.TabIndex);
            }
        }

        HomeView.ShowFavorites(tabs);
        RefreshSidebarFavoritesVisibility();
        RefreshFavoriteStar(MainTabs.SelectedIndex);
    }

    // Masquee sans favori, et pendant une recherche : celle-ci cherche dans les domaines, ou les
    // ecrans epingles figurent aussi.
    private void RefreshSidebarFavoritesVisibility()
    {
        SidebarFavoritesPanel.Visibility = sidebarFavoriteRows.Count > 0 && string.IsNullOrWhiteSpace(ModuleSearchTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    // L'etoile dit si l'ecran affiche est epingle. Rien sur l'accueil, qui n'est pas un ecran de
    // l'arbre et dont le fil d'Ariane est masque.
    private void RefreshFavoriteStar(int tabIndex)
    {
        if (accountFavorites is not { } favorites
            || tabIndex == HomeTabIndex
            || !FunctionalArchitectureCatalog.TryGetPrimaryPath(tabIndex, out var path)
            || path is null)
        {
            FavoriteStarButton.Visibility = Visibility.Collapsed;
            return;
        }

        var isFavorite = favorites.Favorites.Any(favorite => favorite.ScreenId == path.Screen.Id);
        var name = isFavorite
            ? $"Retirer « {path.Screen.Label} » de mes favoris"
            : $"Ajouter « {path.Screen.Label} » à mes favoris";

        FavoriteStarButton.IsChecked = isFavorite;
        FavoriteStarButton.ToolTip = name;
        AutomationProperties.SetName(FavoriteStarButton, name);
        FavoriteStarButton.Visibility = Visibility.Visible;
    }

    // Le clic a deja bascule l'etoile : elle reprend ensuite l'etat que le serveur a rendu, ou
    // l'etat d'avant si l'appel a echoue.
    private async void FavoriteStarButton_Click(object sender, RoutedEventArgs e)
    {
        var tabIndex = MainTabs.SelectedIndex;

        if (accountFavorites is not { } favorites
            || !FunctionalArchitectureCatalog.TryGetPrimaryPath(tabIndex, out var path)
            || path is null)
        {
            RefreshFavoriteStar(tabIndex);
            return;
        }

        var label = path.Screen.Label;
        var ids = favorites.Favorites.Select(favorite => favorite.ScreenId).ToList();
        var adding = !ids.Remove(path.Screen.Id);

        if (adding)
        {
            if (ids.Count >= favorites.MaxFavorites)
            {
                SetStatus(
                    $"Vous avez atteint les {favorites.MaxFavorites} favoris : retirez-en un dans « Mes favoris » pour épingler cet écran.",
                    isError: true);
                RefreshFavoriteStar(tabIndex);
                return;
            }

            ids.Add(path.Screen.Id);
        }

        await RunApiActionAsync(async () =>
        {
            var saved = await apiClient.UpdateMyFavoritesAsync(ApiBaseUrlTextBox.Text, ids);

            ApplyAccountFavorites(saved);
            AccountFavoritesView.Show(saved);
            SetStatus(adding ? $"« {label} » ajouté à vos favoris." : $"« {label} » retiré de vos favoris.");
        });

        RefreshFavoriteStar(MainTabs.SelectedIndex);
    }

    private void AccountFavoritesView_FavoritesChanged(object? sender, AccountFavoritesResponse favorites) =>
        ApplyAccountFavorites(favorites);
}
