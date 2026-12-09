using RaqmiSystem.Domain.Treasury;

namespace RaqmiSystem.Application.Billing;

/// <summary>
/// Parametres de l'emission. Le corps est optionnel sur la route : une facture qui ne porte
/// aucune ligne d'article suivi en stock s'emet comme avant, sans rien preciser.
/// </summary>
/// <param name="WarehouseCode">
/// Magasin d'ou sortent les quantites des lignes d'articles suivis en stock. Obligatoire des
/// qu'une telle ligne existe ; ignore sinon.
/// </param>
/// <param name="SettlementMethod">
/// Mode de reglement prevu. <see cref="PaymentMethod.Cash"/> : la facture porte des son emission
/// le droit de timbre (ligne distincte, « Net a payer » = TTC + timbre). Null ou autre mode :
/// aucun droit a l'emission ; un reglement ulterieur en especes le determinera.
/// </param>
public sealed record IssueInvoiceRequest(string? WarehouseCode = null, PaymentMethod? SettlementMethod = null);
