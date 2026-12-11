using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Navigation;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop;

/// <summary>
/// Navigation de la fenetre principale : l'accueil (cartes du catalogue regroupees
/// Domaine → Module), la barre laterale (Domaine › Écran, presente sur tous les ecrans),
/// le fil d'Ariane de l'ecran actif, et le garde de permission des onglets.
///
/// Une seule source pour la structure : <see cref="FunctionalArchitectureCatalog.Tree"/>,
/// elague par <see cref="NavigationTreeBuilder"/> avec les permissions du JWT. Ce que le
/// profil ne peut pas ouvrir n'apparait pas dans la barre laterale ; l'accueil, lui, montre
/// tout, cadenas compris - c'est la reponse a « ou en est le produit ? », pas un menu.
///
/// Le masquage n'est jamais une securite : chaque route reste protegee par sa politique
/// cote serveur, et chaque onglet reste desactive par ApplyModuleAccess.
/// </summary>
public partial class MainWindow
{
    // Ordre des onglets de MainTabs : 0=Mon Espace, 1=Unités hôtelières,
    // 2=Recettes journalières, 3=Tableau de bord, 4=Journal d'audit,
    // 5=Clôture journalière, 6=Trésorerie, 7=Clients, 8=Facturation,
    // 9=Paramétrage global, 10=Administration & utilisateurs,
    // 11=Comptabilité SCF, 12=Budget & prévisions, 13=Créances & recouvrement,
    // 14=Tarifs & conventions, 15=Hébergement & occupation,
    // 16=Validations, 17=Rapports, 18=Sauvegarde,
    // 19=Tableau de bord PDG, 20=Cockpit DEC, 21=Housekeeping & chambres,
    // 22=RH & paie, 23=CRM & expérience client, 24=Stocks, 25=Achats, 26=Cuisine,
    // 27=Postes & erreurs, 28=Groupes & MICE, 29=Bibliothèque KPI, 30=PMS front office,
    // 31=Fiscalité DGI & SIFEC.
    //
    // Cet ordre est celui des TabItem, pas celui de la barre latérale : l'index d'un
    // onglet est l'identité d'un module dans tout le code (ModuleCatalog.TabIndex y
    // compris), donc les nouveaux modules s'ajoutent à la fin. La barre latérale, elle,
    // les présente à leur place métier, celle que l'arbre de navigation leur donne
    // (ScreenNode.LegacyTabIndex est l'adaptateur entre les deux).
    private const int HomeTabIndex = 0;

    // Sessions de caisse (P1-13).
    private const int CashSessionTabIndex = 60;

    // Delai avant d'ecrire l'etat deplie de la barre sur le disque : un clic sur trois
    // en-tetes de suite ne doit produire qu'une ecriture.
    private static readonly TimeSpan SidebarExpansionSaveDelay = TimeSpan.FromMilliseconds(500);

    // Les 50 modules du catalogue, exposes une seule fois et partages par la barre
    // laterale et le catalogue de l'onglet 0 : une seule collection, donc pas de
    // clignotement quand un changement de profil repose les cadenas, et jamais deux
    // etats differents du meme module sur deux surfaces.
    private readonly IReadOnlyList<ModuleTile> moduleTiles =
        ModuleCatalog.Entries.Select((entry, index) => new ModuleTile(entry, index)).ToList();

    // Barre laterale : un groupe par domaine qui possede un ecran ouvrable, construit une
    // fois depuis l'arbre complet. Ce qu'un groupe montre est rejoue a chaque changement
    // de permissions ou de recherche (RefreshSidebar).
    private readonly IReadOnlyList<ModuleNavigationGroup> sidebarGroups;

    // Onglet de MainTabs -> tuile de l'accueil qui le porte (celle du chemin primaire) :
    // le garde de permission de la navigation (CanOpenModule), quel que soit le chemin
    // emprunte, et l'etat vivant (IsActive) des boutons de la barre laterale.
    private readonly IReadOnlyDictionary<int, ModuleTile> tilesByTab;

    // Sections ouvertes avant le debut d'une recherche : une recherche ouvre celles
    // qui ont un resultat, et l'effacer doit rendre la barre laterale telle que
    // l'utilisateur l'avait laissee, pas la replier arbitrairement.
    private readonly HashSet<ModuleNavigationGroup> groupsExpandedBeforeSearch = [];
    private bool isSidebarSearchActive;

    // Ecriture differee de l'etat deplie (DesktopSettings.SidebarExpandedDomains) : arme a
    // chaque changement d'IsExpanded hors recherche, ecrit une seule fois apres le delai.
    private DispatcherTimer? sidebarExpansionSaveTimer;

    // L'arbre que le profil peut ouvrir (permissions seules, sans la recherche) : l'ordre
    // des raccourcis module precedent / suivant. Vide tant que rien n'a ete calcule.
    private NavigationTree navigableTree = NavigationTree.Empty;

    // Perimetre d'unites de la session (lot 2.2), lu dans le jeton a la connexion : null hors
    // session. Il alimente le bandeau et le point d'extension ScopeAllows de l'elagage.
    private UnitScopeResponse? sessionUnitScope;

    // Le libelle du perimetre dans le bandeau de session. Cree ici et insere a cote de
    // CurrentUserTextBlock plutot que declare dans MainWindow.xaml : le bandeau existant
    // n'est pas touche, le libelle en herite la visibilite (RefreshAuthState).
    private TextBlock? sessionScopeTextBlock;

    // Hors session, l'accueil est dans son etat par defaut (tout accessible) : l'elagage
    // recoit alors l'ensemble des cles connues plutot qu'un cas particulier « pas de filtre ».
    private static readonly IReadOnlySet<string> AllPermissionKeys =
        PermissionCatalog.All.Select(permission => permission.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Tuile de l'accueil de chaque onglet, par le chemin primaire de l'arbre. Deux entrees
    // du catalogue peuvent partager un onglet (« Audit & controle interne » et
    // « Journalisation & tracabilite ») : c'est celle que l'arbre designe qui le represente.
    private static IReadOnlyDictionary<int, ModuleTile> BuildTilesByTab(IReadOnlyList<ModuleTile> tiles)
    {
        var byOrder = tiles.ToDictionary(tile => tile.Order, StringComparer.Ordinal);
        var byTab = new Dictionary<int, ModuleTile>();

        foreach (var path in FunctionalArchitectureCatalog.PrimaryPaths)
        {
            if (path.Screen.LegacyTabIndex is { } tab
                && path.Screen.LegacyOrder is { } order
                && byOrder.TryGetValue(order, out var tile))
            {
                byTab[tab] = tile;
            }
        }

        // Garde de compatibilite : un onglet que l'arbre ne connaitrait pas encore reste
        // ouvrable depuis l'accueil par sa premiere tuile. Le test de couverture doit
        // normalement rendre ce chemin vide.
        foreach (var tile in tiles)
        {
            if (tile.TabIndex is { } tab)
            {
                byTab.TryAdd(tab, tile);
            }
        }

        return byTab;
    }

    // Mise en place de tout ce qui depend du XAML : appelee une fois, apres
    // InitializeComponent, par InitializeDefaults.
    private void InitializeNavigation()
    {
        // Mon Espace vit dans sa propre vue : la fenetre lui prete les tuiles qu'elle
        // partage avec la barre laterale et les cles du profil, et garde pour elle le
        // seul chemin de navigation. Hors session, l'abonnement suffit : le contexte de
        // vue, lui, arrive a la connexion (InitializeModuleViews).
        HomeView.InitializeCatalog(moduleTiles, GrantedPermissionKeys, CanOpenModule);
        HomeView.NavigateRequested -= HomeNavigateRequested;
        HomeView.NavigateRequested += HomeNavigateRequested;

        // Trois strates : les ecrans de Mon Espace sous la rangee fixe (le domaine 01 n'est
        // pas dans la liste, il y figurerait deux fois), les domaines metier qui defilent,
        // l'administration systeme epinglee en pied de panneau.
        SidebarHomeScreensItemsControl.ItemsSource = sidebarGroups.FirstOrDefault(group => group.IsHome)?.Rows;
        SidebarFavoritesItemsControl.ItemsSource = sidebarFavoriteRows;
        SidebarGroupsItemsControl.ItemsSource = sidebarGroups.Where(group => !group.IsHome && !group.IsPinned).ToList();
        SidebarPinnedGroupsItemsControl.ItemsSource = sidebarGroups.Where(group => group.IsPinned).ToList();
        ApplyModulePermissions();

        // L'application demarre sur l'accueil, meme avant la premiere connexion :
        // le TabControl n'a pas d'en-tetes, sa selection doit donc etre explicite.
        NavigateToModule(HomeTabIndex);
    }

    // ==================== Navigation entre onglets ====================

    // Unique chemin de navigation entre modules : selection de l'onglet + remise en
    // phase de la barre laterale. Utilise par la barre laterale ET par les cartes de
    // l'ecran d'accueil, pour ne jamais desynchroniser les deux.
    private void NavigateToModule(int tabIndex)
    {
        MainTabs.SelectedIndex = tabIndex;
        SyncSidebarToTab(tabIndex);

        // Les « derniers ecrans ouverts » de Mon Espace sont ceux de CE POSTE : l'accueil
        // lui-meme n'en est pas un, et ce ne sont pas les favoris du compte (module 1.8),
        // qui vivent sur le serveur (MainWindow.Favorites.cs).
        if (tabIndex != HomeTabIndex)
        {
            HomeView.RecordVisit(tabIndex);
        }
    }

    // Aligne la barre laterale et le fil d'Ariane sur l'onglet affiche : surbrillance de
    // l'ecran courant (le style ModuleNavButton reagit a Tag="Active" : filet accent de
    // 3 px, fond doux, texte en semi-gras), ouverture de son domaine, et marquage de ce
    // domaine (icone en accent, point s'il est replie).
    //
    // La barre est presente sur TOUS les ecrans, Mon Espace compris : sur l'onglet 0, seule
    // la rangee « Mon Espace » prend l'etat actif. Ni la visibilite du panneau ni les
    // colonnes de la grille ne sont touchees ici - l'ecran ne bouge pas d'un pixel quand on
    // revient a l'accueil, ce qu'on fait dix fois par jour.
    private void SyncSidebarToTab(int tabIndex)
    {
        ShowHomeButton.Tag = tabIndex == HomeTabIndex ? "Active" : null;

        // Le module courant est marque sur la tuile, que la barre laterale et l'accueil
        // partagent ; les deux entrees d'un ecran partage s'allument ensemble, c'est voulu.
        foreach (var tile in moduleTiles)
        {
            tile.IsActive = tile.TabIndex == tabIndex;
        }

        foreach (var group in sidebarGroups)
        {
            var owns = group.Owns(tabIndex);
            group.ContainsActiveScreen = owns;

            // Ouvrir la section du module courant sans replier les autres : la barre
            // laterale suit la navigation, elle ne defait pas ce que l'utilisateur a
            // ouvert lui-meme. Le domaine epingle (22) est traite comme les autres.
            if (owns)
            {
                group.IsExpanded = true;
            }
        }

        UpdateBreadcrumb(tabIndex);
        RefreshFavoriteStar(tabIndex);
    }

    // Fil d'Ariane de l'ecran actif : « Domaine → Module → Sous-module → Écran », par le
    // chemin primaire de l'arbre. Masque sur l'accueil, qui a son propre en-tete, mais
    // sans rendre sa ligne (Hidden, pas Collapsed) : le contenu ne saute pas. Le dernier
    // segment est mis en avant : c'est la ou l'on est, le reste dit d'ou l'on vient.
    private void UpdateBreadcrumb(int tabIndex)
    {
        BreadcrumbTextBlock.Inlines.Clear();

        if (tabIndex == HomeTabIndex
            || !FunctionalArchitectureCatalog.TryGetPrimaryPath(tabIndex, out var path)
            || path is null)
        {
            BreadcrumbBorder.Visibility = Visibility.Hidden;
            AutomationProperties.SetName(BreadcrumbTextBlock, string.Empty);
            return;
        }

        string[] segments =
        [
            $"{path.Domain.Id} {path.Domain.Label}",
            path.Module.Label,
            path.Submodule.Label,
            path.Screen.Label
        ];

        for (var index = 0; index < segments.Length; index++)
        {
            if (index > 0)
            {
                // Reference au theme, pas valeur copiee : le fil suit une bascule clair /
                // sombre sans etre reconstruit.
                var separator = new Run("  →  ");
                separator.SetResourceReference(TextElement.ForegroundProperty, "TextMutedBrush");
                BreadcrumbTextBlock.Inlines.Add(separator);
            }

            var run = new Run(segments[index]);

            if (index == segments.Length - 1)
            {
                run.FontWeight = FontWeights.SemiBold;
                run.SetResourceReference(TextElement.ForegroundProperty, "TextPrimaryBrush");
            }

            BreadcrumbTextBlock.Inlines.Add(run);
        }

        // Le lecteur d'ecran annonce le chemin en une phrase, sans les fleches decoratives.
        AutomationProperties.SetName(BreadcrumbTextBlock, string.Join(" → ", segments));
        BreadcrumbBorder.Visibility = Visibility.Visible;
    }

    // Un module ne s'ouvre que s'il a un ecran connu du catalogue ET que le profil a
    // le droit de le lire. L'accueil n'est garde par aucune permission : c'est le
    // point de repli de toute navigation refusee.
    private bool CanOpenModule(int tabIndex) =>
        tabIndex == HomeTabIndex
        || (tilesByTab.TryGetValue(tabIndex, out var tile) && tile.IsClickable);

    // Fondu discret (150 ms) du contenu a chaque changement de module, et
    // resynchronisation de la surbrillance de la sidebar : quel que soit le chemin
    // de navigation (cartes, sidebar, cycle clavier), les deux restent alignes.
    private async void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // SelectionChanged est un evenement routé : ignorer ceux qui remontent des
        // DataGrid/ComboBox internes.
        if (!ReferenceEquals(e.OriginalSource, MainTabs))
        {
            return;
        }

        // Ceinture et bretelles en plus des TabItem desactives : si un chemin de
        // navigation futur atteint un module non autorise, retour a l'accueil - la
        // nouvelle selection repasse aussitot par ce meme handler.
        if (!CanOpenModule(MainTabs.SelectedIndex))
        {
            MainTabs.SelectedIndex = HomeTabIndex;
            return;
        }

        SyncSidebarToTab(MainTabs.SelectedIndex);

        var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };

        MainTabs.BeginAnimation(OpacityProperty, fade);

        // Chargement paresseux des vues de module autonomes : la premiere
        // ouverture de leur onglet declenche leur LoadAsync, les suivantes non.
        await EnsureModuleTabLoadedAsync(MainTabs.SelectedIndex);
    }

    // Declenche le premier chargement de la vue hebergee par l'onglet demande.
    // Les vues sortent d'elles-memes si le contexte n'a pas ete fourni ou si la
    // session est fermee : rien a garder ici en plus de l'index deja charge.
    private async Task EnsureModuleTabLoadedAsync(int tabIndex)
    {
        if (!apiClient.IsAuthenticated || !loadedModuleTabs.Add(tabIndex))
        {
            return;
        }

        switch (tabIndex)
        {
            case HomeTabIndex:
                // Mon Espace n'est pas « charge une fois » : on y revient dix fois par
                // jour, et un compteur perime est pire qu'un rechargement borne et
                // annonce. Au-dela de cinq minutes seulement, et sans aucun Timer.
                loadedModuleTabs.Remove(HomeTabIndex);
                await HomeView.RefreshIfStaleAsync();
                break;
            case 3:
                await DirectionalDashboardView.LoadAsync();
                break;
            case 5:
                await ClosingView.LoadAsync();
                break;
            case 6:
                await TreasuryView.LoadAsync();
                break;
            case 7:
                await CustomersView.LoadAsync();
                break;
            case 8:
                await InvoicesView.LoadAsync();
                break;
            case 9:
                await SettingsView.LoadAsync();
                break;
            case 10:
                await UsersView.LoadAsync();
                break;
            case 11:
                await AccountingView.LoadAsync();
                break;
            case 12:
                await BudgetView.LoadAsync();
                break;
            case 13:
                await ReceivablesView.LoadAsync();
                break;
            case 14:
                await TariffsView.LoadAsync();
                break;
            case 15:
                await LodgingView.LoadAsync();
                break;
            case 16:
                await ApprovalsView.LoadAsync();
                break;
            case 17:
                await ReportsView.LoadAsync();
                break;
            case 18:
                await BackupView.LoadAsync();
                break;
            case 19:
                await GroupDashboardView.LoadAsync();
                break;
            case 20:
                await DecCockpitView.LoadAsync();
                break;
            case 21:
                await HousekeepingView.LoadAsync();
                break;
            case 22:
                await HumanResourcesView.LoadAsync();
                break;
            case 23:
                await CrmView.LoadAsync();
                break;
            case 24:
                await InventoryView.LoadAsync();
                break;
            case 25:
                await PurchasingView.LoadAsync();
                break;
            case 26:
                await KitchenView.LoadAsync();
                break;
            case 27:
                await SyncView.LoadAsync();
                break;
            case 28:
                await MiceView.LoadAsync();
                break;
            case 29:
                await KpiView.LoadAsync();
                break;
            case 30:
                await PmsView.LoadAsync();
                break;
            case 31:
                await FiscaliteView.LoadAsync();
                break;
            case 32:
                await PosView.LoadAsync();
                break;
            case 33:
                await TechnicalMaintenanceView.LoadAsync();
                break;
            case 34:
                await ChecklistsView.RefreshAsync();
                break;
            case 35:
                await MarinaView.LoadAsync();
                break;
            case 36:
                await RegulatoryView.LoadAsync();
                break;
            case 37:
                await DirectiveView.LoadAsync();
                break;
            case 38:
                await TimeClockView.LoadAsync();
                break;
            case 39:
                await DataProtectionView.LoadAsync();
                break;
            case 40:
                await AnomalyView.LoadAsync();
                break;
            case 41:
                await FixedAssetView.LoadAsync();
                break;
            case 42:
                await SupplierContractView.LoadAsync();
                break;
            case 43:
                await OpportunityView.LoadAsync();
                break;
            case 44:
                await AccountingFeedView.LoadAsync();
                break;
            case 45:
                await HotelComplianceView.LoadAsync();
                break;
            case 46:
                await QualityView.LoadAsync();
                break;
            case 47:
                await GedView.LoadAsync();
                break;
            case 48:
                await AlertsView.LoadAsync();
                break;
            case 49:
                await WorkspaceView.LoadAsync();
                break;
            case 50:
                await SupplierInvoiceView.LoadAsync();
                break;

            case 51:
                await RolesView.LoadAsync();
                break;

            case 52:
                await TendersView.LoadAsync();
                break;

            case 53:
                await DevicesView.LoadAsync();
                break;

            case 54:
                await AccountSecurityView.LoadAsync();
                break;

            case 55:
                await AccountPreferencesView.LoadAsync();
                break;

            case 56:
                await AccountFavoritesView.LoadAsync();
                break;

            case 57:
                await AccountDelegationsView.LoadAsync();
                break;

            case MessagingLaunch.TabIndex:
                // Comme l'accueil, la messagerie n'est pas « chargée une fois » : sans temps
                // réel, chaque ouverture relit la liste, et « Discuter de ce dossier » y dépose
                // sa demande juste avant d'y mener.
                loadedModuleTabs.Remove(MessagingLaunch.TabIndex);
                await MessagingView.LoadAsync();
                break;

            case AgendaTabIndex:
                // Relu à chaque ouverture, comme la messagerie : les échéances bougent dans les
                // autres modules, et un rappel peut être devenu dû depuis la dernière visite.
                loadedModuleTabs.Remove(AgendaTabIndex);
                await AgendaView.LoadAsync();
                break;

            case CashSessionTabIndex:
                // Relu a chaque ouverture : le theorique d'une caisse ouverte change avec chaque
                // encaissement fait ailleurs (facture, guichet de tresorerie).
                loadedModuleTabs.Remove(CashSessionTabIndex);
                await CashSessionView.LoadAsync();
                break;
            default:
                // Les onglets 0 a 4 vivent dans MainWindow et sont charges a la
                // connexion : rien a faire, et rien a retenir non plus.
                loadedModuleTabs.Remove(tabIndex);
                break;
        }
    }

    // Navigation demandee par le cockpit DEC (recettes=2, cloture=5, tresorerie=6). Le module
    // cible reste garde par sa propre permission de lecture : un bouton de sidebar desactive
    // signifie que le profil n'a pas le droit, et la demande est alors ignoree plutot que de
    // renvoyer l'utilisateur sur l'accueil sans explication.
    private void DecCockpitView_NavigateRequested(int tabIndex)
    {
        if (!CanOpenModule(tabIndex))
        {
            return;
        }

        NavigateToModule(tabIndex);
    }

    // Module cible d'une decision du cockpit du PDG (codes CockpitTargetModules) : l'onglet est
    // retrouve par son nom, jamais par un index en dur.
    private int CockpitModuleTabIndex(string module)
    {
        TabItem? tab = module switch
        {
            CockpitTargetModules.Treasury => TreasuryTabItem,
            CockpitTargetModules.Approvals => ApprovalsTabItem,
            CockpitTargetModules.Budget => BudgetTabItem,
            CockpitTargetModules.Closing => ClosingTabItem,
            CockpitTargetModules.Revenue => RevenueTabItem,
            _ => null
        };

        return tab is null ? -1 : MainTabs.Items.IndexOf(tab);
    }

    // Le cockpit masque une decision que le profil ne pourrait pas traiter.
    private bool CanOpenCockpitModule(string module)
    {
        var index = CockpitModuleTabIndex(module);
        return index >= 0 && CanOpenModule(index);
    }

    private void GroupDashboardView_OpenModuleRequested(string module)
    {
        var index = CockpitModuleTabIndex(module);

        if (index >= 0 && CanOpenModule(index))
        {
            NavigateToModule(index);
        }
    }

    // « Ouvrir dans Recettes » du detail d'unite du tableau directionnel : l'onglet Recettes
    // (index 2) s'ouvre sur la date et l'unite demandees, sous la meme garde de permission.
    // L'unite n'est preselectionnee que si la liste de saisie la propose (unite active).
    private async void DirectionalDashboardView_OpenRevenueRequested(string hotelUnitCode, DateOnly businessDate)
    {
        const int RevenueTabIndex = 2;

        if (!CanOpenModule(RevenueTabIndex))
        {
            return;
        }

        BusinessDatePicker.SelectedDate = businessDate.ToDateTime(TimeOnly.MinValue);

        if (RevenueUnitComboBox.ItemsSource is IEnumerable<RaqmiSystem.Application.Organization.HotelUnitResponse> units
            && units.FirstOrDefault(unit => string.Equals(unit.Code, hotelUnitCode, StringComparison.OrdinalIgnoreCase)) is { } match)
        {
            RevenueUnitComboBox.SelectedItem = match;
        }

        NavigateToModule(RevenueTabIndex);

        await RunApiActionAsync(async () =>
        {
            await LoadDailyRevenueAsync();
            SetStatus(string.Format(
                CultureInfo.CurrentCulture,
                "Recettes du {0:dd/MM/yyyy} — unité {1}.",
                BusinessDatePicker.SelectedDate,
                hotelUnitCode));
        });
    }

    // Ouverture demandee depuis l'onglet 0 (carte du catalogue, resultat de recherche,
    // plus tard carte de file de travail). Meme garde que partout ailleurs : la vue
    // demande, la fenetre decide.
    private void HomeNavigateRequested(int tabIndex)
    {
        if (!CanOpenModule(tabIndex))
        {
            return;
        }

        // La recherche de la barre laterale a rempli son office : elle revient a son
        // etat normal, ou le module qui vient de s'ouvrir se voit dans sa famille.
        ModuleSearchTextBox.Clear();
        NavigateToModule(tabIndex);
    }

    private void ShowHomeButton_Click(object sender, RoutedEventArgs e)
    {
        ModuleSearchTextBox.Clear();
        NavigateToModule(HomeTabIndex);
    }

    // Cartes de l'accueil ET boutons de la barre laterale : un seul handler, donc un
    // seul comportement. Une carte ou un bouton sans ecran ou sans permission est
    // desactive (IsClickable=False) et ne peut donc pas declencher ce handler ; le
    // test reste une securite si un chemin futur y arrivait autrement.
    private void ModuleTileNavigate_Click(object sender, RoutedEventArgs e)
    {
        var tabIndex = (sender as FrameworkElement)?.DataContext switch
        {
            ModuleTile tile => tile.TabIndex,
            ModuleNavigationScreen screen => screen.TabIndex,
            _ => null
        };

        if (tabIndex is { } target)
        {
            OpenScreenFromSidebar(target);
        }
    }

    // Ouverture d'un ecran depuis la barre laterale, par clic ou par Entree dans la
    // recherche : meme garde que partout ailleurs, puis la recherche a rempli son office
    // et la barre revient a son etat normal, ou l'ecran qui vient de s'ouvrir se voit dans
    // son domaine.
    private void OpenScreenFromSidebar(int tabIndex)
    {
        if (!CanOpenModule(tabIndex))
        {
            return;
        }

        ModuleSearchTextBox.Clear();
        NavigateToModule(tabIndex);
    }

    // « Ouvrir le catalogue » de l'etat vide de la recherche : la barre ne liste que les
    // ecrans ouvrables, le catalogue de l'accueil montre les 50 modules. La recherche de la
    // barre est effacee, comme apres toute navigation depuis la barre.
    private void OpenCatalogFromSidebarButton_Click(object sender, RoutedEventArgs e)
    {
        ModuleSearchTextBox.Clear();
        NavigateToModule(HomeTabIndex);
        HomeView.FocusCatalogSearch();
    }

    // ==================== Permissions ====================

    // Aligne l'ecran d'accueil et la sidebar sur les permissions de lecture du
    // profil connecte : carte verrouillee (cadenas + info-bulle explicite) quand
    // la permission manque, onglet desactive pour les modules qui ont un ecran, et
    // barre laterale reduite a ce qui s'ouvre. Appele au demarrage, apres connexion
    // et apres deconnexion (ou currentUserPermissions est null : tout revient a
    // l'etat par defaut).
    private void ApplyModulePermissions()
    {
        RefreshSessionUnitScope();

        // Un module sans cle de permission n'est jamais verrouille : son statut
        // d'avancement suffit a dire ce que l'utilisateur peut en faire.
        foreach (var tile in moduleTiles)
        {
            tile.IsLocked = tile.PermissionKey is { } permission && !HasModulePermission(permission);
        }

        ApplyModuleAccess(PermissionCatalog.UnitsRead, UnitsTabItem);
        ApplyModuleAccess(PermissionCatalog.RevenueRead, RevenueTabItem);
        ApplyModuleAccess(PermissionCatalog.DashboardRead, DashboardTabItem);
        ApplyModuleAccess(PermissionCatalog.AuditRead, AuditTabItem);
        ApplyModuleAccess(PermissionCatalog.ClosingRead, ClosingTabItem);
        ApplyModuleAccess(PermissionCatalog.TreasuryRead, TreasuryTabItem);
        ApplyModuleAccess(PermissionCatalog.CustomersRead, CustomersTabItem);
        ApplyModuleAccess(PermissionCatalog.InvoicesRead, InvoicesTabItem);
        ApplyModuleAccess(PermissionCatalog.SettingsRead, SettingsTabItem);
        ApplyModuleAccess(PermissionCatalog.UsersRead, UsersTabItem);
        ApplyModuleAccess(PermissionCatalog.AccountingRead, AccountingTabItem);
        ApplyModuleAccess(PermissionCatalog.BudgetRead, BudgetTabItem);
        ApplyModuleAccess(PermissionCatalog.ReceivablesRead, ReceivablesTabItem);
        ApplyModuleAccess(PermissionCatalog.TariffsRead, TariffsTabItem);
        ApplyModuleAccess(PermissionCatalog.LodgingRead, LodgingTabItem);
        ApplyModuleAccess(PermissionCatalog.ApprovalsRead, ApprovalsTabItem);
        ApplyModuleAccess(PermissionCatalog.ReportsRead, ReportsTabItem);
        ApplyModuleAccess(PermissionCatalog.MaintenanceRead, BackupTabItem);

        // Les deux ecrans de pilotage sont de l'agregation pure des modules existants : ils
        // reutilisent la cle dashboard.read deja semee, sans creer de permission a eux.
        ApplyModuleAccess(PermissionCatalog.DashboardRead, GroupDashboardTabItem);
        ApplyModuleAccess(PermissionCatalog.DashboardRead, DecCockpitTabItem);
        ApplyModuleAccess(PermissionCatalog.HousekeepingRead, HousekeepingTabItem);
        ApplyModuleAccess(PermissionCatalog.InventoryRead, InventoryTabItem);
        ApplyModuleAccess(PermissionCatalog.PurchasingRead, PurchasingTabItem);
        ApplyModuleAccess(PermissionCatalog.KitchenRead, KitchenTabItem);
        ApplyModuleAccess(PermissionCatalog.CrmRead, CrmTabItem);
        // Sans cette ligne l'onglet RH restait le SEUL module ouvert a tout profil
        // connecte, y compris par le cycle clavier Ctrl+Tab : les donnees de paie
        // sont parmi les plus sensibles du produit.
        ApplyModuleAccess(PermissionCatalog.HrRead, HumanResourcesTabItem);
        ApplyModuleAccess(PermissionCatalog.SyncRead, SyncTabItem);
        ApplyModuleAccess(PermissionCatalog.MiceRead, MiceTabItem);
        ApplyModuleAccess(PermissionCatalog.FinanceFiscalRead, FiscaliteTabItem);
        ApplyModuleAccess(PermissionCatalog.PosRead, PosTabItem);
        ApplyModuleAccess(PermissionCatalog.TechnicalMaintenanceRead, TechnicalMaintenanceTabItem);
        ApplyModuleAccess(PermissionCatalog.ChecklistsRead, ChecklistsTabItem);

        // Lot « modules autonomes ». La cle de LECTURE garde l'onglet ; les gestes qui engagent -
        // signer un contrat d'amarrage, accuser reception d'une instruction - sont gardes par
        // leurs propres cles a l'interieur de l'ecran, et par le serveur en dernier ressort.
        ApplyModuleAccess(PermissionCatalog.MarinaRead, MarinaTabItem);
        ApplyModuleAccess(PermissionCatalog.RegulatoryRead, RegulatoryTabItem);
        ApplyModuleAccess(PermissionCatalog.InstructionRead, DirectiveTabItem);
        ApplyModuleAccess(PermissionCatalog.ClockingRead, TimeClockTabItem);
        ApplyModuleAccess(PermissionCatalog.PrivacyRead, DataProtectionTabItem);
        ApplyModuleAccess(PermissionCatalog.AnomalyRead, AnomalyTabItem);
        ApplyModuleAccess(PermissionCatalog.FixedAssetRead, FixedAssetTabItem);
        ApplyModuleAccess(PermissionCatalog.SupplierContractRead, SupplierContractTabItem);
        ApplyModuleAccess(PermissionCatalog.SupplierInvoiceRead, SupplierInvoiceTabItem);
        ApplyModuleAccess(PermissionCatalog.OpportunityRead, OpportunityTabItem);
        ApplyModuleAccess(PermissionCatalog.PostingRead, AccountingFeedTabItem);
        ApplyModuleAccess(PermissionCatalog.PoliceRegisterRead, HotelComplianceTabItem);
        ApplyModuleAccess(PermissionCatalog.ComplaintRead, QualityTabItem);
        ApplyModuleAccess(PermissionCatalog.DocumentRead, GedTabItem);
        ApplyModuleAccess(PermissionCatalog.AlertRead, AlertsTabItem);
        ApplyModuleAccess(PermissionCatalog.WorkspaceRead, WorkspaceTabItem);
        ApplyModuleAccess(PermissionCatalog.RolesRead, RolesTabItem);
        ApplyModuleAccess(PermissionCatalog.TenderRead, TendersTabItem);
        ApplyModuleAccess(PermissionCatalog.DeviceRead, DevicesTabItem);
        ApplyModuleAccess(PermissionCatalog.WorkspaceRead, AccountSecurityTabItem);
        ApplyModuleAccess(PermissionCatalog.WorkspaceRead, AccountPreferencesTabItem);
        ApplyModuleAccess(PermissionCatalog.WorkspaceRead, AccountFavoritesTabItem);
        ApplyModuleAccess(PermissionCatalog.WorkspaceRead, AccountDelegationsTabItem);
        ApplyModuleAccess(PermissionCatalog.MessagingUse, MessagingTabItem);
        ApplyModuleAccess(PermissionCatalog.AgendaUse, AgendaTabItem);
        ApplyModuleAccess(PermissionCatalog.CashSessionRead, CashSessionTabItem);

        ApplyWriteActionStates();
        RefreshSidebar();

        // Les cadenas des cartes sont poses sur les tuiles partagees ; la liste des
        // resultats de recherche du catalogue, elle, doit etre recalculee.
        HomeView.RefreshPermissions();
    }

    // Le bouton de la barre laterale n'existe que si le profil peut ouvrir l'ecran
    // (RefreshSidebar) : il ne reste ici que l'onglet, dont la desactivation ferme le
    // chemin clavier Ctrl+Tab / Ctrl+Shift+Tab, qui cycle les onglets meme quand leurs
    // en-tetes ne sont pas affiches - un onglet desactive est saute par ce cycle.
    private void ApplyModuleAccess(string permission, TabItem tabItem)
    {
        tabItem.IsEnabled = HasModulePermission(permission);
    }

    // Les cles du profil, telles que l'elagage les compare (sans casse, comme
    // HasModulePermission). Hors session, toutes : l'accueil est alors dans son etat
    // par defaut, et la barre laterale avec lui.
    //
    // Le jeton porte les cles que le serveur y a mises ; l'arbre de navigation, lui, est
    // ecrit avec les cles CIBLES (domaine.ressource.action). Comparer les deux
    // litteralement masquerait a un role personnalise des ecrans que l'API lui ouvre :
    // l'ensemble est donc etendu de toute cle cible dont une claim acceptee est detenue,
    // exactement la regle que les politiques appliquent cote serveur.
    private IReadOnlySet<string> GrantedPermissionKeys()
    {
        if (currentUserPermissions is null)
        {
            return AllPermissionKeys;
        }

        // Les claims du jeton sont figees avant l'extension : une cle ajoutee ici ne doit
        // jamais en justifier une autre.
        var claims = currentUserPermissions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var granted = new HashSet<string>(claims, StringComparer.OrdinalIgnoreCase);

        foreach (var key in AllPermissionKeys)
        {
            if (PermissionRegistry.AcceptedClaims(key).Any(claims.Contains))
            {
                granted.Add(key);
            }
        }

        return granted;
    }

    // ==================== Perimetre de session (lot 2.2) ====================

    // Relit le perimetre dans le jeton de la session (null hors session) et l'affiche dans le
    // bandeau : « Toutes les unites », la liste des codes, ou « Aucune unite ». Le libelle est
    // cree une fois et insere juste apres CurrentUserTextBlock : il herite de la visibilite du
    // panneau de session, que RefreshAuthState continue de piloter seul.
    private void RefreshSessionUnitScope()
    {
        sessionUnitScope = apiClient.IsAuthenticated ? apiClient.TryGetSessionUnitScope() : null;

        if (sessionScopeTextBlock is null)
        {
            sessionScopeTextBlock = new TextBlock
            {
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0)
            };
            sessionScopeTextBlock.SetResourceReference(TextBlock.ForegroundProperty, "HeaderMutedBrush");

            var index = HeaderSessionPanel.Children.IndexOf(CurrentUserTextBlock);
            HeaderSessionPanel.Children.Insert(index + 1, sessionScopeTextBlock);
        }

        var (text, tooltip) = sessionUnitScope switch
        {
            null => (string.Empty, null),
            { IsGlobal: true } => (
                "Toutes les unités",
                "Périmètre global : cette session voit toutes les unités hôtelières."),
            { Units.Count: 0 } => (
                "Aucune unité",
                "Périmètre restreint sans unité en validité : demandez à un administrateur d'ajuster vos affectations."),
            var scope => (
                $"Unités : {string.Join(", ", scope.Units)}",
                "Périmètre restreint : cette session ne voit que ces unités ; le serveur refuse toute autre unité.")
        };

        sessionScopeTextBlock.Text = text;
        sessionScopeTextBlock.ToolTip = tooltip;
        sessionScopeTextBlock.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(sessionScopeTextBlock, tooltip ?? string.Empty);
    }

    // Point d'extension ScopeAllows de l'elagage. Un nœud global passe toujours ; un nœud
    // d'unite passe tant que la session a un perimetre global ou au moins une unite. Hors
    // session (null), tout passe : l'accueil est alors dans son etat par defaut.
    private bool ScopeAllowsNode(NavigationScope scope, string nodeId) =>
        scope == NavigationScope.Global
        || sessionUnitScope is null
        || sessionUnitScope.IsGlobal
        || sessionUnitScope.Units.Count > 0;

    // ==================== Barre laterale ====================

    private void ModuleSearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshSidebar();
    }

    // Echap efface la recherche sans quitter le champ : le raccourci attendu d'un
    // champ de recherche, et le seul moyen au clavier de retrouver la liste complete.
    // Entree ouvre le premier resultat ouvrable : taper trois lettres puis Entree, sans
    // descendre dans la liste. (Fleche bas, elle, est traitee par le panneau entier.)
    private void ModuleSearchTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when ModuleSearchTextBox.Text.Length > 0:
                ModuleSearchTextBox.Clear();
                e.Handled = true;
                break;
            case Key.Enter when isSidebarSearchActive:
                if (FirstOpenableSidebarScreen() is { } first)
                {
                    OpenScreenFromSidebar(first.TabIndex);
                }

                e.Handled = true;
                break;
        }
    }

    // Le premier ecran ouvrable dans l'ordre d'affichage : Mon Espace, la liste, le pied.
    private ModuleNavigationScreen? FirstOpenableSidebarScreen() =>
        sidebarGroups
            .SelectMany(group => group.Rows)
            .FirstOrDefault(screen => screen.Tile.IsClickable);

    private void ClearModuleSearchButton_Click(object sender, RoutedEventArgs e)
    {
        ModuleSearchTextBox.Clear();
        ModuleSearchTextBox.Focus();
    }

    // Rejoue l'arbre elague sur la barre laterale : permissions du profil, puis la
    // recherche. Les sections qui ont un resultat s'ouvrent, les autres disparaissent.
    // Effacer la recherche rend les sections a l'etat ou l'utilisateur les avait
    // laissees, plus celle du module affiche. Hors recherche (changement de profil), l'etat
    // deplie n'est pas touche : il est a l'utilisateur, et memorise par poste.
    private void RefreshSidebar()
    {
        var query = ModuleSearchTextBox.Text;
        var isSearching = !string.IsNullOrWhiteSpace(query);
        var granted = GrantedPermissionKeys();

        // L'arbre « ouvrable » ne depend pas de la recherche : c'est lui que suivent les
        // raccourcis module precedent / suivant. Une recherche aide a trouver, elle ne
        // change pas l'espace de travail.
        // Le point d'extension ScopeAllows recoit le perimetre de la session (lot 2.2) : un
        // nœud d'unite reste visible tant que la session a un perimetre global ou au moins
        // une unite - c'est-a-dire toujours, aujourd'hui. Le cablage prepare la suite (un
        // selecteur d'unite courante) sans inventer de regle ; le masquage n'est jamais une
        // securite, le filtre de perimetre du serveur l'est.
        var filter = NavigationFilter.Sidebar with { ScopeAllows = ScopeAllowsNode };

        navigableTree = NavigationTreeBuilder.Build(FunctionalArchitectureCatalog.Tree, granted, filter);

        var shown = isSearching
            ? NavigationTreeBuilder.Build(
                FunctionalArchitectureCatalog.Tree,
                granted,
                filter with { SearchText = query })
            : navigableTree;

        var wasSearching = isSidebarSearchActive;

        if (isSearching && !wasSearching)
        {
            groupsExpandedBeforeSearch.Clear();

            foreach (var group in sidebarGroups.Where(group => group.IsExpanded))
            {
                groupsExpandedBeforeSearch.Add(group);
            }

            // Le drapeau AVANT la premiere mutation d'IsExpanded : c'est lui que lit
            // SidebarGroup_PropertyChanged pour ne pas armer l'ecriture sur le disque. Pose
            // apres la boucle, le depliage force par la premiere frappe serait ecrit comme
            // un choix de l'utilisateur.
            isSidebarSearchActive = true;
        }

        var matches = 0;
        var domainsWithMatches = 0;

        foreach (var group in sidebarGroups)
        {
            var count = group.Apply(shown.FindDomain(group.Id), tab => tilesByTab.GetValueOrDefault(tab));
            matches += count;
            domainsWithMatches += count > 0 ? 1 : 0;
            group.ShowResultCount = isSearching && group.HasMatches;

            // Mon Espace n'a pas d'en-tete : ses ecrans sont toujours visibles, il n'est
            // jamais replie par une recherche ni par sa fin.
            if (group.IsHome)
            {
                continue;
            }

            if (isSearching)
            {
                group.IsExpanded = group.HasMatches;
            }
            else if (isSidebarSearchActive)
            {
                group.IsExpanded = groupsExpandedBeforeSearch.Contains(group);
            }
        }

        if (!isSearching)
        {
            groupsExpandedBeforeSearch.Clear();
        }

        isSidebarSearchActive = isSearching;

        if (!isSearching)
        {
            // Apres la restauration, et le drapeau baisse : l'ouverture du domaine courant
            // s'ajoute a l'etat rendu.
            SyncSidebarToTab(MainTabs.SelectedIndex);

            if (wasSearching)
            {
                // Une seule ecriture en fin de recherche, explicite : la restauration s'est
                // faite drapeau leve (rien d'arme), et un clic sur un en-tete juste avant la
                // premiere frappe a pu etre avale par la coupure. Le disque doit refleter
                // l'etat rendu, pas celui d'avant ce clic.
                ScheduleSidebarExpansionSave();
            }
        }

        // Le filet de separation du pied ne doit pas rester seul quand la recherche ne
        // retient rien dans l'administration systeme.
        SidebarPinnedPanel.Visibility = sidebarGroups.Any(group => group.IsPinned && group.HasMatches)
            ? Visibility.Visible
            : Visibility.Collapsed;

        ClearModuleSearchButton.Visibility = query.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SidebarSearchEmptyPanel.Visibility = isSearching && matches == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        // Annonce du filtrage, au lecteur d'ecran comme a l'oeil ; rien hors recherche. La
        // visibilite AVANT le texte : un element Collapsed n'a pas de pair UIA, le changement
        // de texte de la premiere frappe ne serait annonce a personne.
        SidebarSearchLiveTextBlock.Visibility = isSearching ? Visibility.Visible : Visibility.Collapsed;
        SidebarSearchLiveTextBlock.Text = isSearching
            ? matches == 0 ? "Aucun écran ne correspond" : SearchResultSummary(matches, domainsWithMatches)
            : string.Empty;

        RefreshSidebarFavoritesVisibility();
    }

    // « 1 écran dans 1 domaine », « 3 écrans dans 2 domaines ».
    private static string SearchResultSummary(int screens, int domains) =>
        $"{screens} écran{(screens > 1 ? "s" : string.Empty)} dans {domains} domaine{(domains > 1 ? "s" : string.Empty)}";

    // ==================== Clavier dans le panneau ====================

    // Fleches, Origine / Fin, → / ← et Echap dans la barre laterale. Un handler explicite
    // plutot que la navigation directionnelle de WPF : la liste est un ItemsControl
    // imbrique (domaines, puis rangees) dont les gabarits changent avec la recherche, et le
    // focus y sautait d'une strate a l'autre. Les rangees visibles sont relues a chaque
    // touche, dans l'ordre d'affichage : Mon Espace, ses ecrans, la liste, le pied. Une
    // rangee desactivee n'est pas focalisable en WPF : elle est sautee, son motif reste
    // lisible par l'info-bulle.
    private void SidebarList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.Escape))
        {
            return;
        }

        var rows = VisibleSidebarRows();
        var focused = Keyboard.FocusedElement as FrameworkElement;

        // Depuis le champ de recherche : seule Fleche bas descend, sur la premiere rangee de
        // la liste SOUS le champ - pas sur « Mon Espace », qui est au-dessus. Les autres
        // touches gardent leur sens dans un champ de texte (Echap y est deja traite).
        if (ReferenceEquals(focused, ModuleSearchTextBox))
        {
            if (e.Key == Key.Down && (FirstSidebarListRow() ?? rows.FirstOrDefault()) is { } first)
            {
                FocusSidebarRow(first);
                e.Handled = true;
            }

            return;
        }

        var index = focused is null ? -1 : rows.IndexOf(focused);

        if (index < 0)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                ModuleSearchTextBox.Focus();
                break;
            case Key.Up when ReferenceEquals(rows[index], FirstSidebarListRow()):
                // Symetrique de Fleche bas depuis le champ : remonter de la premiere rangee
                // de la liste rend le champ, qui est juste au-dessus.
                ModuleSearchTextBox.Focus();
                break;
            case Key.Up:
                FocusSidebarRow(rows[Math.Max(0, index - 1)]);
                break;
            case Key.Down:
                FocusSidebarRow(rows[Math.Min(rows.Count - 1, index + 1)]);
                break;
            case Key.Home:
                FocusSidebarRow(rows[0]);
                break;
            case Key.End:
                FocusSidebarRow(rows[^1]);
                break;
            case Key.Right when rows[index].DataContext is ModuleNavigationGroup { IsHome: false } group:
                // Convention de l'arborescence Windows : → deplie, un second → descend sur
                // le premier ecran.
                if (!group.IsExpanded)
                {
                    group.IsExpanded = true;
                }
                else if (index + 1 < rows.Count && rows[index + 1].DataContext is ModuleNavigationScreen)
                {
                    FocusSidebarRow(rows[index + 1]);
                }

                break;
            case Key.Left when rows[index].DataContext is ModuleNavigationGroup { IsHome: false } group:
                group.IsExpanded = false;
                break;
            case Key.Left when rows[index].DataContext is ModuleNavigationScreen:
                // ← sur un ecran remonte a l'en-tete de son domaine.
                for (var previous = index - 1; previous >= 0; previous--)
                {
                    if (rows[previous].DataContext is ModuleNavigationGroup)
                    {
                        FocusSidebarRow(rows[previous]);
                        break;
                    }
                }

                break;
            default:
                // → ou ← sur une rangee qui n'a rien a deplier : rien a faire, mais la touche
                // ne doit pas non plus deplacer le focus hors du panneau.
                break;
        }

        e.Handled = true;
    }

    private static void FocusSidebarRow(FrameworkElement row)
    {
        row.BringIntoView();
        row.Focus();
    }

    // Les rangees focalisables du panneau, visibles a l'ecran, dans l'ordre d'affichage :
    // les boutons d'ecran et les en-tetes de domaine (ToggleButton), sous la barre laterale.
    // Le champ de recherche et sa croix n'en font pas partie.
    private List<FrameworkElement> VisibleSidebarRows()
    {
        var rows = new List<FrameworkElement>();
        CollectSidebarRows(SidebarBorder, rows);
        return rows;
    }

    // La premiere rangee visible sous le champ de recherche : dans la liste des domaines,
    // sinon dans le pied. Null quand la recherche n'a rien laisse.
    private FrameworkElement? FirstSidebarListRow()
    {
        var rows = new List<FrameworkElement>();
        CollectSidebarRows(SidebarListScrollViewer, rows);

        if (rows.Count == 0)
        {
            CollectSidebarRows(SidebarPinnedPanel, rows);
        }

        return rows.FirstOrDefault();
    }

    private void CollectSidebarRows(DependencyObject parent, List<FrameworkElement> rows)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);

            if (child is ButtonBase { IsVisible: true, IsEnabled: true, Focusable: true } row && IsSidebarRow(row))
            {
                rows.Add(row);
                continue;
            }

            CollectSidebarRows(child, rows);
        }
    }

    // Une rangee : la rangee fixe « Mon Espace », un en-tete de domaine ou un ecran. Ni la
    // croix de la recherche, ni le bouton « Ouvrir le catalogue », qui restent au Tab.
    private bool IsSidebarRow(ButtonBase candidate) =>
        ReferenceEquals(candidate, ShowHomeButton)
        || candidate.DataContext is ModuleNavigationGroup or ModuleNavigationScreen;

    // ==================== Etat deplie, memorise par poste ====================

    // Restaure les domaines deplies au dernier lancement sur ce poste (identifiants
    // inconnus ignores), puis s'abonne aux changements pour les ecrire, en differe. Appele
    // une fois, des la construction des groupes ; le domaine de l'ecran courant s'ouvre
    // ensuite en plus, par SyncSidebarToTab, sans replier les autres.
    private void LoadSidebarExpandedDomains()
    {
        var expanded = DesktopSettings.LoadSidebarExpandedDomains();

        foreach (var group in sidebarGroups.Where(group => !group.IsHome))
        {
            group.IsExpanded = expanded.Contains(group.Id);
            group.PropertyChanged += SidebarGroup_PropertyChanged;
        }
    }

    // Une recherche ouvre et referme les domaines toute seule : cet etat-la n'est pas celui
    // de l'utilisateur, il n'est jamais ecrit. RefreshSidebar leve le drapeau avant de
    // toucher au premier IsExpanded et le rabaisse apres la restauration ; c'est lui qui
    // arme une ecriture en fin de recherche (ScheduleSidebarExpansionSave).
    private void SidebarGroup_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ModuleNavigationGroup.IsExpanded) || isSidebarSearchActive)
        {
            return;
        }

        ScheduleSidebarExpansionSave();
    }

    // Relance du delai a chaque changement : une rafale de clics = une ecriture.
    private void ScheduleSidebarExpansionSave()
    {
        if (sidebarExpansionSaveTimer is null)
        {
            sidebarExpansionSaveTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = SidebarExpansionSaveDelay
            };
            sidebarExpansionSaveTimer.Tick += SidebarExpansionSaveTimer_Tick;
        }

        sidebarExpansionSaveTimer.Stop();
        sidebarExpansionSaveTimer.Start();
    }

    private void SidebarExpansionSaveTimer_Tick(object? sender, EventArgs e)
    {
        sidebarExpansionSaveTimer?.Stop();

        // Un clic sur un en-tete suivi d'une frappe dans les 500 ms : le delai expire en
        // pleine recherche, avec les domaines deplies par le filtre. Rien n'est ecrit ; la
        // fin de recherche rearme une ecriture avec l'etat restaure.
        if (isSidebarSearchActive)
        {
            return;
        }

        DesktopSettings.SaveSidebarExpandedDomains(
            sidebarGroups.Where(group => !group.IsHome && group.IsExpanded).Select(group => group.Id));
    }

}
