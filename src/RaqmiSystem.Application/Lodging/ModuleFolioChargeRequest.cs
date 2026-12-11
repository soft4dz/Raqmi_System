using RaqmiSystem.Domain.Lodging;

namespace RaqmiSystem.Application.Lodging;

/// <summary>
/// Une ligne de folio posee AU NOM D'UN AUTRE MODULE - un ticket de point de vente transfere sur
/// la note d'une chambre, demain une prestation de spa ou de blanchisserie.
///
/// POURQUOI CE CONTRAT EST DISTINCT DE <see cref="AddFolioChargeRequest"/>, ET NON UN CHAMP DE
/// PLUS SUR LUI. <see cref="AddFolioChargeRequest"/> est lie DIRECTEMENT au corps HTTP de
/// <c>POST /reservations/{id}/folio/charges</c>. Y ajouter <see cref="SourceReference"/> le
/// rendrait choisissable par le client : n'importe quel porteur de <c>lodging.folio.manage</c>
/// pourrait poser une ligne portant la cle d'un geste automatique - par exemple celle d'une
/// nuitee du night audit - et l'index unique ferait alors SAUTER EN SILENCE le geste legitime
/// quand il passerait. La cle d'idempotence doit rester decidee par le serveur, module par
/// module ; ce contrat n'est donc atteignable que depuis le code, jamais depuis le reseau.
///
/// <see cref="SourceReference"/> est obligatoire ici, contrairement a la saisie manuelle : un
/// module qui poste sans cle rejouerait sa ligne au premier appel repris.
/// </summary>
public sealed record ModuleFolioChargeRequest(
    DateOnly ChargeDate,
    string Label,
    decimal Amount,
    ChargeKind Kind,
    string SourceReference,
    string? Reference = null,
    Guid? FolioId = null,
    decimal Quantity = 1m,
    decimal? VatRate = null);
