using Microsoft.Win32;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Domain.Identity;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Gestion des roles (module 1.2). Voir l'en-tete du XAML pour ce que l'ecran montre, pourquoi les
/// roles systeme y sont en lecture seule, et les deux choix de mise en page qui ne sont pas
/// decoratifs (barre d'actions unique, cochage en bloc du resultat filtre).
///
/// LES GARDES SONT CELLES DU SERVEUR. Tout ce que fait ce fichier - griser un bouton, poser une
/// info-bulle d'explication, demander confirmation - est un miroir : cela evite de decouvrir un
/// refus apres avoir saisi un formulaire, cela ne remplace aucune regle.
/// </summary>
public partial class RolesView : UserControl
{
    private ModuleViewContext? context;
    private bool canRead;
    private bool canWrite;

    private readonly Dictionary<Button, object?> originalToolTips = [];

    // Catalogue complet des permissions du produit, charge une fois par session : il ne bouge
    // pas d'une requete a l'autre, et le recharger a chaque selection de role ferait 229 lignes
    // de trafic pour rien.
    private IReadOnlyList<PermissionSummary> permissionCatalog = [];

    private IReadOnlyList<RoleAdministrationResponse> roles = [];
    private RoleDetailResponse? selected;

    // Permissions cochees, tenues HORS de la liste affichee : le filtre de recherche reconstruit
    // les cases a cocher, et un etat qui vivrait dans ces objets serait perdu a chaque frappe.
    private readonly HashSet<string> checkedPermissions = new(StringComparer.Ordinal);

    // Ce que le filtre laisse voir a cet instant : c'est sur CE sous-ensemble, et non sur le
    // catalogue entier, que « Tout cocher » agit.
    private IReadOnlyList<PermissionOption> visibleOptions = [];

    public RolesView()
    {
        InitializeComponent();
    }

    // ============================== Contrat de vue ==============================

    public void Initialize(ModuleViewContext moduleContext)
    {
        context = moduleContext;
        canRead = moduleContext.HasPermission(PermissionCatalog.RolesRead);
        canWrite = moduleContext.HasPermission(PermissionCatalog.RolesWrite);

        ResetForm();
        UpdateActionStates();
    }

    public async Task LoadAsync()
    {
        if (context is null || !context.ApiClient.IsAuthenticated)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            if (permissionCatalog.Count == 0)
            {
                permissionCatalog = [.. await context.ApiClient.GetPermissionCatalogAsync(context.ApiBaseUrl)];
            }

            await ReloadRolesAsync();

            // LES CASES A COCHER SE RECONSTRUISENT ICI, ET PAS AILLEURS. Initialize() les a deja
            // batties une fois - sur un catalogue encore VIDE, puisqu'il n'arrive qu'ici. Sans ce
            // rappel, l'ecran affiche « Aucune permission a afficher » sur les 229 permissions
            // chargees, et ReloadRolesAsync ne le rattrape pas : sa restauration de selection sort
            // immediatement quand aucun role n'etait selectionne.
            RefreshPermissionOptions();
        });
    }

    /// <summary>
    /// Vide tout ce qui a ete affiche pour le profil precedent. Les vues survivent a la
    /// deconnexion et resservent au suivant : un catalogue de permissions ou une matrice de
    /// roles laisses en place seraient lus par quelqu'un d'autre.
    /// </summary>
    public void ResetState()
    {
        roles = [];
        permissionCatalog = [];
        selected = null;
        checkedPermissions.Clear();
        visibleOptions = [];

        RolesDataGrid.ItemsSource = null;
        PermissionsItemsControl.ItemsSource = null;
        CopyFromComboBox.ItemsSource = null;
        PermissionFilterTextBox.Text = string.Empty;
        IncludeInactiveRolesCheckBox.IsChecked = false;

        canRead = false;
        canWrite = false;

        ResetForm();
        UpdateActionStates();
    }

    // ============================== Chargement ==============================

    private async Task ReloadRolesAsync()
    {
        if (context is null)
        {
            return;
        }

        var previous = selected?.Role.Name;

        roles = [.. await context.ApiClient.GetRoleAdministrationAsync(
            context.ApiBaseUrl,
            IncludeInactiveRolesCheckBox.IsChecked == true)];

        RolesDataGrid.ItemsSource = roles.Select(RoleRow.From).ToArray();

        // Le selecteur « dupliquer depuis » propose TOUS les roles, systeme compris : c'est son
        // unique raison d'etre - partir d'un role qu'on ne peut pas modifier.
        CopyFromComboBox.ItemsSource = roles
            .Select(role => new CopySource(role.Name, $"{role.DisplayName} ({role.PermissionCount} permissions)"))
            .ToArray();

        RestoreSelection(previous);
    }

    // Retrouve la ligne selectionnee par sa clef stable apres un rechargement : sans cela, toute
    // action renvoie l'administrateur en haut de la liste, sur un autre role que le sien.
    private void RestoreSelection(string? name)
    {
        if (name is null)
        {
            return;
        }

        var row = RolesDataGrid.ItemsSource?
            .OfType<RoleRow>()
            .FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal));

        if (row is null)
        {
            ResetForm();
            return;
        }

        RolesDataGrid.SelectedItem = row;
    }

    private async Task SelectAsync(string name)
    {
        if (context is null)
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            selected = await context.ApiClient.GetRoleAsync(context.ApiBaseUrl, name);
            ShowSelected();
        });
    }

    // ============================== Formulaire ==============================

    private void ResetForm()
    {
        selected = null;

        NameTextBox.Text = string.Empty;
        DisplayNameTextBox.Text = string.Empty;
        DescriptionTextBox.Text = string.Empty;
        CopyFromComboBox.SelectedItem = null;

        checkedPermissions.Clear();

        FormTitleTextBlock.Text = "Nouveau rôle";
        SaveRoleButton.Content = "Créer le rôle";
        SystemRoleNotice.Visibility = Visibility.Collapsed;
        NameTextBox.IsReadOnly = false;

        PermissionsTitleTextBlock.Text = "Permissions du nouveau rôle";
        PermissionsHintTextBlock.Text =
            "Cochez ce que ce rôle autorise. Elles seront accordées à sa création.";
        StateHintTextBlock.Text = "Sélectionnez un rôle dans la liste pour le modifier ou le retirer du service.";

        RefreshPermissionOptions();
        UpdateActionStates();
    }

    private void ShowSelected()
    {
        if (selected is null)
        {
            ResetForm();
            return;
        }

        var role = selected.Role;

        NameTextBox.Text = role.Name;
        NameTextBox.IsReadOnly = true;
        DisplayNameTextBox.Text = role.DisplayName;
        DescriptionTextBox.Text = role.Description;
        CopyFromComboBox.SelectedItem = null;

        checkedPermissions.Clear();

        foreach (var permission in selected.Permissions)
        {
            checkedPermissions.Add(permission);
        }

        FormTitleTextBlock.Text = $"Modifier {role.DisplayName}";
        SaveRoleButton.Content = "Enregistrer le rôle";
        SystemRoleNotice.Visibility = role.IsSystem ? Visibility.Visible : Visibility.Collapsed;

        PermissionsTitleTextBlock.Text = $"Permissions de {role.DisplayName}";
        PermissionsHintTextBlock.Text = role.IsSystem
            ? "Rôle système : lecture seule. Dupliquez-le pour obtenir une version modifiable."
            : "Enregistrer REMPLACE les permissions du rôle : ce qui n'est pas coché est retiré.";

        StateHintTextBlock.Text = DescribeState(role);

        RefreshPermissionOptions();
        UpdateActionStates();
    }

    private static string DescribeState(RoleAdministrationResponse role)
    {
        if (role.IsSystem)
        {
            return "Rôle système : il reste en service tant que le produit le déclare.";
        }

        var holders = role.ActiveUserCount switch
        {
            0 => "Aucun compte actif ne le porte",
            1 => "1 compte actif le porte",
            _ => $"{role.ActiveUserCount} comptes actifs le portent"
        };

        return role.IsActive
            ? $"{holders}. Le retirer du service lui fait cesser d'accorder quoi que ce soit, sans effacer les affectations."
            : $"{holders}. Rôle retiré du service : il n'accorde plus rien et n'est plus proposé.";
    }

    // ============================== Permissions ==============================

    // Reconstruit les cases a cocher a partir du catalogue et du filtre. Reconstruire plutot que
    // muter evite d'avoir a notifier l'interface ; l'etat coche vit dans checkedPermissions, donc
    // il survit au filtre.
    private void RefreshPermissionOptions()
    {
        var filter = PermissionFilterTextBox.Text?.Trim() ?? string.Empty;
        var editable = canWrite && selected?.Role.IsSystem != true;

        visibleOptions = permissionCatalog
            .Where(permission => Matches(permission, filter))
            .OrderBy(permission => permission.Category, StringComparer.Ordinal)
            .ThenBy(permission => permission.Key, StringComparer.Ordinal)
            .Select(permission => new PermissionOption(
                permission.Key,
                $"{permission.Name} · {permission.Key}",
                permission.Description,
                checkedPermissions.Contains(permission.Key),
                editable,
                OnPermissionToggled))
            .ToArray();

        PermissionsItemsControl.ItemsSource = visibleOptions;
        PermissionsEmptyPanel.Visibility = visibleOptions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Le libelle NOMME le nombre exact : « Tout cocher » sur une liste filtree a douze lignes
        // et « Tout cocher » sur les 229 du catalogue ne sont pas le meme geste, et rien d'autre
        // a l'ecran ne les distingue.
        CheckAllButton.Content = $"Tout cocher ({visibleOptions.Count})";
        UncheckAllButton.Content = $"Tout décocher ({visibleOptions.Count})";

        RefreshCounters();
    }

    private static bool Matches(PermissionSummary permission, string filter)
    {
        return filter.Length == 0
            || permission.Key.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || permission.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || permission.Category.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private void OnPermissionToggled(string key, bool isChecked)
    {
        if (isChecked)
        {
            checkedPermissions.Add(key);
        }
        else
        {
            checkedPermissions.Remove(key);
        }

        RefreshCounters();
    }

    /// <summary>
    /// Compteur d'accordées et indicateur de modification non enregistrée. Une liste de 229 cases
    /// se compose sur plusieurs minutes : sans cet indicateur, rien à l'écran ne distingue « ce que
    /// le rôle accorde » de « ce que je viens de cocher sans l'avoir enregistré ».
    /// </summary>
    private void RefreshCounters()
    {
        PermissionsCountTextBlock.Text = checkedPermissions.Count switch
        {
            0 => "aucune accordée",
            1 => "1 accordée",
            _ => $"{checkedPermissions.Count} accordées"
        };

        if (selected is not { } current || current.Role.IsSystem)
        {
            PendingChangesTextBlock.Visibility = Visibility.Collapsed;
            UpdateSavePermissionsState();
            return;
        }

        var granted = checkedPermissions.Except(current.Permissions, StringComparer.Ordinal).Count();
        var revoked = current.Permissions.Except(checkedPermissions, StringComparer.Ordinal).Count();

        if (granted == 0 && revoked == 0)
        {
            PendingChangesTextBlock.Visibility = Visibility.Collapsed;
            UpdateSavePermissionsState();
            return;
        }

        var parts = new List<string>(2);

        if (granted > 0)
        {
            parts.Add($"{granted} à accorder");
        }

        if (revoked > 0)
        {
            parts.Add($"{revoked} à retirer");
        }

        PendingChangesTextBlock.Text = string.Join(", ", parts) + " — non enregistré.";
        PendingChangesTextBlock.Visibility = Visibility.Visible;

        UpdateSavePermissionsState();
    }

    // ============================== Actions ==============================

    private async void RefreshRolesButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null)
        {
            return;
        }

        await context.RunAsync(ReloadRolesAsync);
    }

    private async void IncludeInactiveRolesCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (context is null)
        {
            return;
        }

        await context.RunAsync(ReloadRolesAsync);
    }

    private void NewRoleButton_Click(object sender, RoutedEventArgs e)
    {
        RolesDataGrid.SelectedItem = null;
        ResetForm();
    }

    private void CheckAllButton_Click(object sender, RoutedEventArgs e) => SetAllVisible(true);

    private void UncheckAllButton_Click(object sender, RoutedEventArgs e) => SetAllVisible(false);

    // Agit sur le RESULTAT FILTRE, jamais sur le catalogue entier : c'est ce que le libelle
    // annonce, et c'est ce qui rend le filtre utile - « tresorerie » puis « Tout cocher (9) ».
    private void SetAllVisible(bool isChecked)
    {
        foreach (var option in visibleOptions.Where(option => option.IsEditable))
        {
            option.IsSelected = isChecked;
        }

        RefreshCounters();
    }

    private void CopyFromComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // La duplication ne s'applique qu'a une CREATION : sur un role existant, la case
        // « dupliquer depuis » ecraserait une selection que l'administrateur vient de composer.
        if (selected is not null || CopyFromComboBox.SelectedItem is not CopySource source || context is null)
        {
            return;
        }

        _ = context.RunAsync(async () =>
        {
            var detail = await context.ApiClient.GetRoleAsync(context.ApiBaseUrl, source.Name);

            checkedPermissions.Clear();

            foreach (var permission in detail.Permissions)
            {
                checkedPermissions.Add(permission);
            }

            RefreshPermissionOptions();
            context.SetStatus(
                $"{detail.Permissions.Count} permission(s) reprises de « {detail.Role.DisplayName} ». "
                + "Le rôle d'origine n'est pas modifié.",
                false);
        });
    }

    private async void RolesDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RolesDataGrid.SelectedItem is not RoleRow row)
        {
            return;
        }

        await SelectAsync(row.Name);
    }

    private void PermissionFilterTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshPermissionOptions();
    }

    private async void SaveRoleButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null)
        {
            return;
        }

        var displayName = DisplayNameTextBox.Text.Trim();
        var description = DescriptionTextBox.Text.Trim();

        if (displayName.Length == 0 || description.Length == 0)
        {
            context.SetStatus("Le libellé et la description du rôle sont obligatoires.", true);
            return;
        }

        if (selected is { } current)
        {
            await context.RunAsync(async () =>
            {
                await context.ApiClient.UpdateRoleAsync(
                    context.ApiBaseUrl,
                    current.Role.Name,
                    new UpdateRoleRequest(displayName, description));

                await ReloadRolesAsync();
                context.SetStatus($"Rôle « {current.Role.Name} » enregistré.", false);
            });

            return;
        }

        var name = NameTextBox.Text.Trim().ToLowerInvariant();

        if (name.Length == 0)
        {
            context.SetStatus("La clé du rôle est obligatoire : elle est définitive, choisissez-la avec soin.", true);
            return;
        }

        if (!Confirm(
                $"Créer le rôle « {name} » avec {checkedPermissions.Count} permission(s) ?\n\n"
                + "La clé d'un rôle est DÉFINITIVE : elle figure dans chaque trace d'audit et ne peut "
                + "plus être changée. Seuls le libellé et la description resteront modifiables.",
                "Créer un rôle"))
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            var created = await context.ApiClient.CreateRoleAsync(
                context.ApiBaseUrl,
                new CreateRoleRequest(name, displayName, description, checkedPermissions.Order(StringComparer.Ordinal).ToArray()));

            await ReloadRolesAsync();
            RestoreSelection(created.Role.Name);
            context.SetStatus($"Rôle « {created.Role.Name} » créé.", false);
        });
    }

    private async void SavePermissionsButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || selected is not { } current)
        {
            return;
        }

        var wanted = checkedPermissions.Order(StringComparer.Ordinal).ToArray();
        var revoked = current.Permissions.Except(wanted, StringComparer.Ordinal).ToArray();
        var granted = wanted.Except(current.Permissions, StringComparer.Ordinal).ToArray();

        if (revoked.Length == 0 && granted.Length == 0)
        {
            context.SetStatus("Les permissions de ce rôle sont déjà celles qui sont cochées.", false);
            return;
        }

        // Le message dit ce qui devient effectif, et NOMME ce qui est retire : une permission
        // retiree ne se voit nulle part ailleurs, et c'est celle qui coupera un accès demain.
        var summary = revoked.Length == 0
            ? $"{granted.Length} permission(s) accordée(s)."
            : $"{granted.Length} accordée(s), {revoked.Length} RETIRÉE(S) :\n  · "
              + string.Join("\n  · ", revoked);

        if (!Confirm(
                $"Remplacer les permissions du rôle « {current.Role.Name} » ?\n\n{summary}\n\n"
                + $"{current.Role.ActiveUserCount} compte(s) actif(s) portent ce rôle et seront "
                + "affectés à leur prochaine connexion.",
                "Modifier les permissions d'un rôle"))
        {
            return;
        }

        await context.RunAsync(async () =>
        {
            var updated = await context.ApiClient.SetRolePermissionsAsync(
                context.ApiBaseUrl, current.Role.Name, wanted);

            selected = updated;
            await ReloadRolesAsync();
            ShowSelected();
            context.SetStatus($"Permissions du rôle « {updated.Role.Name} » enregistrées.", false);
        });
    }

    private Task SetActiveAsync(bool isActive)
    {
        if (context is null || selected is not { } current)
        {
            return Task.CompletedTask;
        }

        var caption = isActive ? "Remettre un rôle en service" : "Retirer un rôle du service";

        var message = isActive
            ? $"Remettre le rôle « {current.Role.Name} » en service ?\n\n"
              + "Il redeviendra accordable et rendra ses permissions aux comptes qui le portent encore."
            : $"Retirer le rôle « {current.Role.Name} » du service ?\n\n"
              + $"Il cessera d'accorder ses {current.Permissions.Count} permission(s) et ne sera plus proposé. "
              + $"{current.Role.ActiveUserCount} compte(s) actif(s) le portent aujourd'hui et perdront ce qu'il "
              + "leur donnait. Le rôle n'est pas supprimé : les affectations restent lisibles dans l'audit.";

        if (!Confirm(message, caption))
        {
            return Task.CompletedTask;
        }

        return context.RunAsync(async () =>
        {
            var updated = await context.ApiClient.SetRoleActiveAsync(
                context.ApiBaseUrl, current.Role.Name, isActive);

            selected = updated;
            await ReloadRolesAsync();
            ShowSelected();
            context.SetStatus(
                isActive
                    ? $"Rôle « {updated.Role.Name} » remis en service."
                    : $"Rôle « {updated.Role.Name} » retiré du service.",
                false);
        });
    }

    private async void ActivateRoleButton_Click(object sender, RoutedEventArgs e) => await SetActiveAsync(true);

    private async void DeactivateRoleButton_Click(object sender, RoutedEventArgs e) => await SetActiveAsync(false);

    private async void ExportRolesButton_Click(object sender, RoutedEventArgs e)
    {
        if (context is null || roles.Count == 0)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "Fichiers CSV (*.csv)|*.csv",
            FileName = $"roles-permissions-{DateTime.Today:yyyy-MM-dd}.csv"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        // L'export demande le detail de CHAQUE role : la liste n'en porte que le compte. C'est le
        // seul endroit du module ou N appels valent mieux qu'un - une route d'export cote serveur
        // serait la bonne reponse le jour ou le produit comptera des centaines de roles.
        await context.RunAsync(async () =>
        {
            var lines = new List<(string, string, string, string, IReadOnlyCollection<string>)>(roles.Count);

            foreach (var role in roles)
            {
                var detail = await context.ApiClient.GetRoleAsync(context.ApiBaseUrl, role.Name);

                lines.Add((
                    role.Name,
                    role.DisplayName,
                    role.IsSystem ? "Système" : "Personnalisé",
                    role.IsActive ? "En service" : "Retiré",
                    detail.Permissions));
            }

            var csv = CsvExportHelper.BuildRolePermissionMatrixCsv(lines);
            CsvExportHelper.WriteCsvFile(dialog.FileName, csv);

            context.SetStatus($"Matrice exportée vers {Path.GetFileName(dialog.FileName)}.", false);
        });
    }

    // ============================== Etats des actions ==============================

    // Les actions d'ecriture sont grisees quand le droit manque, plutot que de laisser decouvrir
    // un 403 apres avoir compose tout un jeu de permissions. L'info-bulle explicative est posee
    // quand l'action est condamnee et RESTAUREE des qu'elle redevient possible : les vues
    // survivent a la deconnexion et resservent au profil suivant.
    private void UpdateActionStates()
    {
        var isSystem = selected?.Role.IsSystem == true;
        var hasSelection = selected is not null;
        var editable = canWrite && !isSystem;

        var writeReason = canWrite ? null : "Permission « roles.write » requise pour modifier les rôles.";
        var systemReason = "Rôle système : dupliquez-le pour obtenir une version modifiable.";

        SetActionState(
            SaveRoleButton,
            editable,
            writeReason ?? (isSystem ? systemReason : null));

        SetActionState(
            ActivateRoleButton,
            editable && hasSelection && selected?.Role.IsActive == false,
            writeReason
                ?? (isSystem ? systemReason : null)
                ?? (hasSelection ? "Ce rôle est déjà en service." : "Sélectionnez un rôle dans la liste."));

        SetActionState(
            DeactivateRoleButton,
            editable && hasSelection && selected?.Role.IsActive == true,
            writeReason
                ?? (isSystem ? systemReason : null)
                ?? (hasSelection ? "Ce rôle est déjà retiré du service." : "Sélectionnez un rôle dans la liste."));

        SetActionState(
            ExportRolesButton,
            canRead && roles.Count > 0,
            canRead ? (roles.Count > 0 ? null : "Aucun rôle à exporter.") : "Permission « roles.read » requise.");

        var blockReason = writeReason ?? (isSystem ? systemReason : null);

        SetActionState(CheckAllButton, editable && visibleOptions.Count > 0, blockReason);
        SetActionState(UncheckAllButton, editable && visibleOptions.Count > 0, blockReason);

        NewRoleButton.IsEnabled = canWrite;
        CopyFromComboBox.IsEnabled = canWrite && !hasSelection;

        UpdateSavePermissionsState();
    }

    // Enregistrer les permissions reste gris tant que RIEN n'a change : un bouton actif sur un
    // formulaire intact promet une action qui n'en est pas une, et fait douter de ce qui est
    // enregistre.
    private void UpdateSavePermissionsState()
    {
        var isSystem = selected?.Role.IsSystem == true;
        var dirty = PendingChangesTextBlock.Visibility == Visibility.Visible;

        SetActionState(
            SavePermissionsButton,
            canWrite && selected is not null && !isSystem && dirty,
            canWrite
                ? (isSystem ? "Rôle système : dupliquez-le pour obtenir une version modifiable."
                    : selected is null ? "Sélectionnez un rôle dans la liste."
                    : dirty ? null : "Aucune modification à enregistrer.")
                : "Permission « roles.write » requise pour modifier les rôles.");
    }

    private void SetActionState(Button button, bool enabled, string? reason)
    {
        if (!originalToolTips.ContainsKey(button))
        {
            originalToolTips[button] = button.ToolTip;
        }

        button.IsEnabled = enabled;
        button.ToolTip = reason ?? originalToolTips[button];
    }

    // ============================== Outils ==============================

    // Gabarit de confirmation des actes engageants : fenetre proprietaire, icone
    // d'avertissement, defaut sur Non - la touche Entree ne suffit jamais a engager l'action.
    private bool Confirm(string message, string caption)
    {
        var owner = Window.GetWindow(this);

        var result = owner is null
            ? MessageBox.Show(message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    // ============================== Modeles d'affichage ==============================

    /// <summary>Une ligne de la grille des roles.</summary>
    private sealed record RoleRow(
        string Name,
        string DisplayName,
        string Description,
        bool IsSystem,
        bool IsActive,
        int PermissionCount,
        int ActiveUserCount)
    {
        public string OriginLabel => IsSystem ? "Système" : "Personnalisé";

        public string StateLabel => IsActive ? "En service" : "Retiré";

        public static RoleRow From(RoleAdministrationResponse role) => new(
            role.Name,
            role.DisplayName,
            role.Description,
            role.IsSystem,
            role.IsActive,
            role.PermissionCount,
            role.ActiveUserCount);
    }

    /// <summary>Une entrée du sélecteur « dupliquer depuis ».</summary>
    private sealed record CopySource(string Name, string DisplayName);

    /// <summary>
    /// Une case a cocher du catalogue des permissions. Elle notifie son proprietaire a chaque
    /// bascule plutot que d'attendre l'enregistrement : les compteurs doivent suivre la frappe, et
    /// l'etat doit survivre au filtre qui reconstruit la liste.
    /// </summary>
    private sealed class PermissionOption(
        string key,
        string displayName,
        string description,
        bool isSelected,
        bool isEditable,
        Action<string, bool> onToggled) : INotifyPropertyChanged
    {
        private bool selected = isSelected;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Key { get; } = key;

        public string DisplayName { get; } = displayName;

        public string Description { get; } = description;

        public bool IsEditable { get; } = isEditable;

        /// <summary>
        /// Ce qu'un lecteur d'ecran annonce. Le gabarit visuel empile deux TextBlock dans la case
        /// a cocher : sans nom explicite, l'annonce est la concatenation brute des deux, sans la
        /// ponctuation qui les separe a l'oreille.
        /// </summary>
        public string AccessibleName => $"{DisplayName}. {Description}";

        public bool IsSelected
        {
            get => selected;
            set
            {
                if (selected == value)
                {
                    return;
                }

                selected = value;
                onToggled(Key, value);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }
}
