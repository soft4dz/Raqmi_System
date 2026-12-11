using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Navigation;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Mes favoris (module 1.8, domaine 01 Mon espace) : ranger, retirer et ajouter les écrans
/// épinglés du compte.
///
/// LA LISTE ENVOYÉE EST TOUJOURS ENTIÈRE (PUT) : chaque geste recompose la liste visible et la
/// remplace. Les favoris masqués (droit retiré) ne sont jamais envoyés, le serveur les garde à
/// leur place.
///
/// LA FENÊTRE POSSÈDE LES AUTRES SURFACES - barre latérale, accueil, étoile du fil d'Ariane : chaque
/// réponse du serveur lui est transmise par <see cref="FavoritesChanged"/>, et c'est elle qui
/// appelle <see cref="Show"/> quand l'étoile a changé la liste.
/// </summary>
public partial class AccountFavoritesView : UserControl
{
    private ModuleViewContext? context;

    private Func<int, bool> canOpenModule = _ => false;

    private AccountFavoritesResponse? shown;

    private int generation;

    private bool busy;

    // Glisser-déposer : la ligne saisie et le point de départ, pour ne démarrer qu'au-delà du
    // seuil système - un simple clic doit rester une sélection.
    private Point? dragStart;

    private FavoriteRow? dragged;

    public AccountFavoritesView() => InitializeComponent();

    /// <summary>Le serveur vient de rendre la liste (lecture ou enregistrement) : la fenêtre l'applique.</summary>
    public event EventHandler<AccountFavoritesResponse>? FavoritesChanged;

    public void Initialize(ModuleViewContext value, Func<int, bool> canOpen)
    {
        context = value;
        canOpenModule = canOpen;
    }

    public void ResetState()
    {
        generation++;
        shown = null;
        dragStart = null;
        dragged = null;
        FavoritesListBox.ItemsSource = null;
        AddScreenComboBox.ItemsSource = null;
        CountText.Text = string.Empty;
        EmptyText.Visibility = Visibility.Collapsed;
        HiddenNoticeText.Visibility = Visibility.Collapsed;
        LimitText.Visibility = Visibility.Collapsed;
        RefreshButtons();
    }

    public Task LoadAsync() => Run(async () =>
    {
        var current = context!;
        var token = generation;
        var favorites = await current.ApiClient.GetMyFavoritesAsync(current.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        Show(favorites);
        FavoritesChanged?.Invoke(this, favorites);
    });

    /// <summary>
    /// Affiche une liste rendue par le serveur, en gardant la sélection sur
    /// <paramref name="selectScreenId"/> (à défaut, sur l'écran déjà sélectionné).
    /// </summary>
    public void Show(AccountFavoritesResponse favorites, string? selectScreenId = null)
    {
        selectScreenId ??= (FavoritesListBox.SelectedItem as FavoriteRow)?.ScreenId;
        shown = favorites;

        var rows = favorites.Favorites
            .Select((favorite, index) => new FavoriteRow(favorite, index + 1, favorites.Favorites.Count))
            .ToList();

        FavoritesListBox.ItemsSource = rows;
        FavoritesListBox.SelectedItem = rows.FirstOrDefault(row => row.ScreenId == selectScreenId);

        CountText.Text = $"{rows.Count} / {favorites.MaxFavorites} favoris";
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        HiddenNoticeText.Text = favorites.HiddenCount == 1
            ? "Un favori est masqué : un écran que votre profil ne peut plus ouvrir. Il reviendra à sa place si le droit vous est rendu."
            : $"{favorites.HiddenCount} favoris sont masqués : des écrans que votre profil ne peut plus ouvrir. Ils reviendront à leur place si le droit vous est rendu.";
        HiddenNoticeText.Visibility = favorites.HiddenCount > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Les écrans que l'on peut encore épingler : ceux que la barre latérale laisse ouvrir, dans
        // l'ordre de l'arbre - les domaines restent groupés, comme dans la barre.
        var taken = rows.Select(row => row.ScreenId).ToHashSet(StringComparer.Ordinal);

        AddScreenComboBox.ItemsSource = FunctionalArchitectureCatalog.PrimaryPaths
            .Where(path => path.Screen.LegacyTabIndex is { } tab && canOpenModule(tab) && !taken.Contains(path.Screen.Id))
            .Select(path => new Choice(path.Screen.Id, path.Screen.Label, $"{path.Screen.Label}  —  {path.Domain.Label} › {path.Module.Label}"))
            .ToList();
        AddScreenComboBox.SelectedItem = null;

        LimitText.Text = $"Vous avez atteint les {favorites.MaxFavorites} favoris : retirez-en un pour en ajouter un autre.";
        LimitText.Visibility = rows.Count >= favorites.MaxFavorites ? Visibility.Visible : Visibility.Collapsed;

        RefreshButtons();
    }

    // ------------------------------------------------------------------ gestes

    private async void OpenClick(object sender, RoutedEventArgs e) => await OpenSelectedAsync();

    private async void MoveUpClick(object sender, RoutedEventArgs e) => await MoveSelectedAsync(-1);

    private async void MoveDownClick(object sender, RoutedEventArgs e) => await MoveSelectedAsync(+1);

    private async void RemoveClick(object sender, RoutedEventArgs e) => await RemoveSelectedAsync();

    private async void AddClick(object sender, RoutedEventArgs e)
    {
        if (busy || shown is null || AddScreenComboBox.SelectedItem is not Choice choice)
        {
            return;
        }

        var ids = CurrentIds();
        ids.Add(choice.ScreenId);

        await SaveAsync(ids, choice.ScreenId, $"« {choice.Label} » ajouté à vos favoris.");
    }

    private Task OpenSelectedAsync()
    {
        if (FavoritesListBox.SelectedItem is FavoriteRow row && canOpenModule(row.TabIndex))
        {
            context?.NavigateTo(row.TabIndex);
        }

        return Task.CompletedTask;
    }

    private async Task MoveSelectedAsync(int offset)
    {
        if (busy || FavoritesListBox.SelectedItem is not FavoriteRow row)
        {
            return;
        }

        var ids = CurrentIds();
        var from = ids.IndexOf(row.ScreenId);
        var to = from + offset;

        if (from < 0 || to < 0 || to >= ids.Count)
        {
            return;
        }

        ids.RemoveAt(from);
        ids.Insert(to, row.ScreenId);

        await SaveAsync(ids, row.ScreenId, $"« {row.Label} » est maintenant en position {to + 1}.");
        FocusSelected();
    }

    private async Task RemoveSelectedAsync()
    {
        if (busy || FavoritesListBox.SelectedItem is not FavoriteRow row)
        {
            return;
        }

        var ids = CurrentIds();
        var index = ids.IndexOf(row.ScreenId);
        ids.RemoveAt(index);

        // La sélection passe à la ligne qui prend la place de celle retirée, ou à la précédente.
        var next = ids.Count == 0 ? null : ids[Math.Min(index, ids.Count - 1)];

        await SaveAsync(ids, next, $"« {row.Label} » retiré de vos favoris.");
        FocusSelected();
    }

    private async Task MoveToAsync(FavoriteRow row, int targetIndex)
    {
        if (busy)
        {
            return;
        }

        var ids = CurrentIds();
        var from = ids.IndexOf(row.ScreenId);

        if (from < 0)
        {
            return;
        }

        ids.RemoveAt(from);
        targetIndex = Math.Clamp(targetIndex, 0, ids.Count);
        ids.Insert(targetIndex, row.ScreenId);

        if (from == targetIndex)
        {
            return;
        }

        await SaveAsync(ids, row.ScreenId, $"« {row.Label} » est maintenant en position {targetIndex + 1}.");
    }

    private Task SaveAsync(IReadOnlyList<string> screenIds, string? selectScreenId, string status) => Run(async () =>
    {
        var current = context!;
        var token = generation;
        var saved = await current.ApiClient.UpdateMyFavoritesAsync(current.ApiBaseUrl, screenIds);

        if (token != generation)
        {
            return;
        }

        Show(saved, selectScreenId);
        current.SetStatus(status);
        FavoritesChanged?.Invoke(this, saved);
    });

    private async Task Run(Func<Task> action)
    {
        if (context?.CurrentUserId is null || busy)
        {
            return;
        }

        busy = true;
        RefreshButtons();

        try
        {
            await context.RunAsync(action);
        }
        finally
        {
            busy = false;
            RefreshButtons();
        }
    }

    // ------------------------------------------------------------------ clavier

    private async void FavoritesListBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Avec Alt, WPF range la vraie touche dans SystemKey.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down)
        {
            e.Handled = true;
            await MoveSelectedAsync(key == Key.Up ? -1 : +1);
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && key == Key.Delete)
        {
            e.Handled = true;
            await RemoveSelectedAsync();
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && key == Key.Enter)
        {
            e.Handled = true;
            await OpenSelectedAsync();
        }
    }

    private async void FavoritesListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowFrom(e.OriginalSource) is not null)
        {
            await OpenSelectedAsync();
        }
    }

    // ------------------------------------------------------------------ glisser-déposer

    private void FavoritesListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        dragged = RowFrom(e.OriginalSource);
        dragStart = dragged is null ? null : e.GetPosition(FavoritesListBox);
    }

    private void FavoritesListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (busy || dragged is null || dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var offset = e.GetPosition(FavoritesListBox) - start;

        if (Math.Abs(offset.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(offset.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var row = dragged;
        dragged = null;
        dragStart = null;

        DragDrop.DoDragDrop(FavoritesListBox, new DataObject(typeof(FavoriteRow), row), DragDropEffects.Move);
    }

    private void FavoritesListBox_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !busy && e.Data.GetDataPresent(typeof(FavoriteRow)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private async void FavoritesListBox_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(FavoriteRow)) is not FavoriteRow row || shown is null)
        {
            return;
        }

        e.Handled = true;

        // Déposé sur une ligne : il prend sa place. Déposé sous la dernière : il passe à la fin.
        var target = RowFrom(e.OriginalSource);
        var targetIndex = target is null ? shown.Favorites.Count - 1 : target.Rank - 1;

        await MoveToAsync(row, targetIndex);
    }

    // ------------------------------------------------------------------ état

    private void FavoritesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshButtons();

    private void AddScreenComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshButtons();

    private void RefreshButtons()
    {
        var count = shown?.Favorites.Count ?? 0;
        var index = FavoritesListBox.SelectedIndex;
        var hasSelection = !busy && index >= 0;
        var underLimit = shown is not null && count < shown.MaxFavorites;

        OpenButton.IsEnabled = hasSelection;
        RemoveButton.IsEnabled = hasSelection;
        MoveUpButton.IsEnabled = hasSelection && index > 0;
        MoveDownButton.IsEnabled = hasSelection && index < count - 1;
        AddScreenComboBox.IsEnabled = !busy && underLimit;
        AddButton.IsEnabled = !busy && underLimit && AddScreenComboBox.SelectedItem is Choice;
    }

    private List<string> CurrentIds() =>
        shown?.Favorites.Select(favorite => favorite.ScreenId).ToList() ?? [];

    private FavoriteRow? RowFrom(object source) =>
        source is DependencyObject element
            && ItemsControl.ContainerFromElement(FavoritesListBox, element) is ListBoxItem { DataContext: FavoriteRow row }
                ? row
                : null;

    // Après un geste au clavier, le focus revient sur la ligne déplacée : l'appel a neutralisé les
    // onglets le temps de la requête, et Alt+Bas répété doit continuer de déplacer la même ligne.
    private void FocusSelected()
    {
        if (FavoritesListBox.SelectedItem is not { } selected)
        {
            FavoritesListBox.Focus();
            return;
        }

        FavoritesListBox.UpdateLayout();
        FavoritesListBox.ScrollIntoView(selected);

        if (FavoritesListBox.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem item)
        {
            item.Focus();
        }
    }

    /// <summary>Un écran proposé à l'ajout.</summary>
    private sealed record Choice(string ScreenId, string Label, string Display);

    /// <summary>Une ligne de la liste ordonnée.</summary>
    private sealed record FavoriteRow(FavoriteScreen Screen, int Rank, int Count)
    {
        public string ScreenId => Screen.ScreenId;

        public int TabIndex => Screen.TabIndex;

        public string Label => Screen.Label;

        public string Path => Screen.Path;

        public string AccessibleName => $"{Rank} sur {Count} : {Label}, {Path}";
    }
}
