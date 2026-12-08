namespace RaqmiSystem.Application.Security;

/// <summary>
/// Les permissions du jeton courant, pour un service qui doit en TESTER une sans etre une route.
///
/// POURQUOI CE PORT EXISTE. L'acces aux routes reste tenu par <c>RequireAuthorization</c> : c'est
/// la, et nulle part ailleurs, que se decide si un appel passe. Mais la boite d'alertes agrege
/// SEPT sources appartenant a sept modules differents, et rendre l'alerte d'un contrat fournisseur
/// a quelqu'un qui n'a pas le droit de lire les contrats reviendrait a contourner les sept
/// politiques d'un coup - la boite deviendrait une fenetre sur tout le produit.
///
/// Une seule route porte la boite ; c'est donc au SERVICE de retirer ce que l'appelant n'a pas le
/// droit de voir, et il lui faut pour cela la meme information que la politique d'autorisation.
///
/// MEME PATRON QUE <see cref="ICurrentUnitScope"/> : declare ici, implemente cote API a partir du
/// jeton. La couche Application ne connait ni HTTP ni ClaimsPrincipal.
/// </summary>
public interface ICurrentPermissions
{
    /// <summary>
    /// L'appelant detient-il cette cle ? Evaluee avec la MEME regle que la politique du meme nom
    /// (couverture par les cles historiques incluse) : une alerte ne doit pas etre plus difficile
    /// a obtenir que l'ecran dont elle parle.
    /// </summary>
    bool Has(string permissionKey);
}
