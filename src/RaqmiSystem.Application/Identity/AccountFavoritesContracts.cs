namespace RaqmiSystem.Application.Identity;

/// <summary>
/// « Mes favoris » : les écrans épinglés que le compte peut ouvrir aujourd'hui, dans son ordre.
/// </summary>
/// <param name="Favorites">Les favoris visibles, dans l'ordre choisi.</param>
/// <param name="HiddenCount">
/// Favoris masqués : écrans que le compte ne peut plus ouvrir (permission retirée, écran disparu).
/// Ils restent enregistrés et reviennent à leur place si le droit revient.
/// </param>
/// <param name="MaxFavorites">Nombre maximal de favoris visibles.</param>
public sealed record AccountFavoritesResponse(
    IReadOnlyList<FavoriteScreen> Favorites,
    int HiddenCount,
    int MaxFavorites);

/// <summary>Un écran épinglé : son identifiant stable, son onglet, son libellé et son chemin.</summary>
public sealed record FavoriteScreen(string ScreenId, int TabIndex, string Label, string Path);

/// <summary>
/// La liste ordonnée ENTIÈRE des favoris visibles voulus. Ce qui n'y figure plus est retiré ; les
/// favoris masqués, que le client ne voit pas, ne sont pas touchés.
/// </summary>
public sealed record UpdateAccountFavoritesRequest(IReadOnlyList<string>? ScreenIds);
