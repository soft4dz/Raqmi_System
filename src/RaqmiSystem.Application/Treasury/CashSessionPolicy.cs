namespace RaqmiSystem.Application.Treasury;

/// <summary>
/// Comment un encaissement se place face au controle de caisse (P1-13).
/// </summary>
public enum CashSessionPolicy
{
    /// <summary>
    /// Regle commune : l'encaissement est rattache a la session ouverte du caissier dans
    /// l'unite ; en especes, dans une unite sous controle de caisse, il est refuse sans elle.
    /// C'est la valeur de toute route publique.
    /// </summary>
    CashierSession = 0,

    /// <summary>
    /// Encaissement du tiroir d'un point de vente : il est deja tenu par la session POS
    /// (<c>PosCashSession</c>), qui le compte a son Z. Le rattacher aussi a une session de
    /// caisse le ferait compter deux fois.
    /// </summary>
    PosDrawer = 1
}
