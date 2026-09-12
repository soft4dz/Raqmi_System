using RaqmiSystem.Desktop.Api;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Ce que la fenetre principale prete a une vue de module : le client API, l'URL
/// courante du serveur, et les deux services transverses (message d'etat, execution
/// d'un appel API avec curseur d'attente et traduction des erreurs).
///
/// Les vues de module sont des UserControl autonomes : elles ne connaissent ni
/// MainWindow ni les autres vues, elles recoivent ce contexte via Initialize().
/// </summary>
public sealed class ModuleViewContext(
    RaqmiApiClient apiClient,
    Func<string> apiBaseUrlProvider,
    Action<string, bool> setStatus,
    Func<Func<Task>, Task> runApiActionAsync,
    Func<string, bool> hasPermission,
    Func<Guid?> currentUserIdProvider,
    Action<int> navigateToTab)
{
    public RaqmiApiClient ApiClient { get; } = apiClient;

    /// <summary>URL du serveur telle que saisie sur l'ecran de connexion.</summary>
    public string ApiBaseUrl => apiBaseUrlProvider();

    /// <summary>
    /// Identifiant du compte connecte, ou null tant qu'aucune session n'est ouverte.
    /// Il permet a une vue de reconnaitre l'utilisateur courant dans ses propres
    /// donnees - ce dont l'administration des utilisateurs a besoin pour ne pas
    /// proposer a quelqu'un de desactiver son propre compte. Comme HasPermission,
    /// ce n'est qu'un confort d'interface : le refus fait autorite cote serveur.
    /// </summary>
    public Guid? CurrentUserId => currentUserIdProvider();

    /// <summary>
    /// Le profil connecte detient-il cette permission (cle de PermissionCatalog) ?
    /// A utiliser pour DESACTIVER les actions d'ecriture qu'un utilisateur en
    /// lecture seule ne peut pas effectuer, plutot que de le laisser decouvrir
    /// l'interdiction sur un 403 apres avoir saisi tout un formulaire.
    /// L'autorisation reste evidemment appliquee par le serveur : ceci n'est
    /// qu'un confort d'interface, jamais une mesure de securite.
    /// </summary>
    public bool HasPermission(string permission) => hasPermission(permission);

    /// <summary>
    /// Ouvre l'onglet d'un autre module.
    ///
    /// AJOUTE POUR LES ALERTES (module 25.2), ET UTILE A ELLES SEULES POUR L'INSTANT. Une alerte
    /// qui dit « ce préavis tombe dans 12 jours » sans mener au contrat dit qu'il y a un problème
    /// sans dire où - et l'opérateur doit alors retrouver l'écran à la main, ce que personne ne
    /// fait deux fois.
    ///
    /// Passe par le MEME chemin que la barre latérale et les cartes d'accueil
    /// (<c>NavigateToModule</c>) : une seconde façon de changer d'onglet désynchroniserait la
    /// barre latérale de l'écran affiché.
    /// </summary>
    public void NavigateTo(int tabIndex) => navigateToTab(tabIndex);

    /// <summary>Affiche un message dans le bandeau de session de la fenetre.</summary>
    public void SetStatus(string message, bool isError = false) => setStatus(message, isError);

    /// <summary>
    /// Execute un appel API : curseur d'attente, barre de progression, et
    /// traduction des erreurs (HTTP, reseau, validation) en message d'etat.
    /// Toute action declenchee par un bouton d'une vue de module doit passer par la.
    /// </summary>
    public Task RunAsync(Func<Task> action) => runApiActionAsync(action);
}
