using System.Text.Json;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Documents;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Application.Settings;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Documents;

namespace RaqmiSystem.Infrastructure.Documents;

/// <summary>
/// Orchestration de la chaine documentaire pour la facture : lire la facture PAR le module qui la
/// possede (IBillingService, jamais la table), servir l'archive si elle existe, sinon rendre,
/// archiver, auditer. Le service ne lit aucune entite Billing : le jour ou la facture change de
/// forme, c'est InvoiceResponse qui bouge, et ce service avec lui - pas une requete cachee ici.
/// </summary>
public sealed class DocumentService(
    IBillingService billingService,
    IApplicationSettingsService applicationSettingsService,
    IDocumentRenderer<InvoiceDocumentModel> invoiceRenderer,
    IDocumentArchive archive,
    IAuditLogWriter auditLogWriter) : IDocumentService
{
    public const string InvoiceRenderedAuditAction = "documents.invoice.rendered";

    public const string CreditNoteRenderedAuditAction = "documents.credit_note.rendered";

    public async Task<ApplicationResult<DocumentContentResponse>> GetInvoiceDocumentAsync(
        Guid invoiceId,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var result = await GetOrRenderInvoiceDocumentAsync(invoiceId, context, cancellationToken);

        if (!result.Succeeded || result.Value is null)
        {
            return Propagate<DocumentContentResponse>(result);
        }

        return ApplicationResult<DocumentContentResponse>.Success(
            new DocumentContentResponse(DocumentMetadataResponse.From(result.Value), result.Value.Content));
    }

    public async Task<ApplicationResult<DocumentMetadataResponse>> GetInvoiceDocumentMetadataAsync(
        Guid invoiceId,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var result = await GetOrRenderInvoiceDocumentAsync(invoiceId, context, cancellationToken);

        if (!result.Succeeded || result.Value is null)
        {
            return Propagate<DocumentMetadataResponse>(result);
        }

        return ApplicationResult<DocumentMetadataResponse>.Success(DocumentMetadataResponse.From(result.Value));
    }

    private async Task<ApplicationResult<RenderedDocument>> GetOrRenderInvoiceDocumentAsync(
        Guid invoiceId,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var invoiceResult = await billingService.GetInvoiceAsync(invoiceId, cancellationToken);

        if (!invoiceResult.Succeeded || invoiceResult.Value is null)
        {
            return ApplicationResult<RenderedDocument>.NotFound(invoiceResult.Error ?? "La facture est introuvable.");
        }

        var invoice = invoiceResult.Value;

        // Un brouillon n'a pas de numero, donc pas de document legal ; une facture annulee alors
        // qu'elle etait encore brouillon n'en a pas non plus (jamais numerotee). 404 et non 409 :
        // du point de vue du demandeur, le document n'existe pas.
        if (string.IsNullOrWhiteSpace(invoice.Number) || invoice.Status == InvoiceStatus.Draft)
        {
            return ApplicationResult<RenderedDocument>.NotFound(
                "Un brouillon n'a pas de document legal : la facture doit d'abord etre emise.");
        }

        return await ServeOrRenderAsync(
            DocumentType.Invoice,
            invoice.Number,
            InvoiceRenderedAuditAction,
            invoiceId,
            async () =>
            {
                // Premier rendu. La fiche client peut manquer (client desactive, code orphelin) :
                // le document s'imprime alors avec la raison sociale figee sur la facture et sans
                // adresse, plutot que de refuser une piece legale deja emise.
                var customerResult = await billingService.GetCustomerAsync(invoice.CustomerCode, cancellationToken);
                var settings = await applicationSettingsService.GetAsync(cancellationToken);

                return InvoiceDocumentModelBuilder.Build(
                    invoice,
                    customerResult.Succeeded ? customerResult.Value : null,
                    settings);
            },
            context,
            cancellationToken);
    }

    public async Task<ApplicationResult<DocumentContentResponse>> GetCreditNoteDocumentAsync(
        Guid creditNoteId,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var result = await GetOrRenderCreditNoteDocumentAsync(creditNoteId, context, cancellationToken);

        if (!result.Succeeded || result.Value is null)
        {
            return Propagate<DocumentContentResponse>(result);
        }

        return ApplicationResult<DocumentContentResponse>.Success(
            new DocumentContentResponse(DocumentMetadataResponse.From(result.Value), result.Value.Content));
    }

    public async Task<ApplicationResult<DocumentMetadataResponse>> GetCreditNoteDocumentMetadataAsync(
        Guid creditNoteId,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var result = await GetOrRenderCreditNoteDocumentAsync(creditNoteId, context, cancellationToken);

        if (!result.Succeeded || result.Value is null)
        {
            return Propagate<DocumentMetadataResponse>(result);
        }

        return ApplicationResult<DocumentMetadataResponse>.Success(DocumentMetadataResponse.From(result.Value));
    }

    /// <summary>
    /// La facture d'avoir : meme chaine que la facture (lue par IBillingService, archivee sous son
    /// numero AV-..., jamais re-rendue), meme gabarit avec le titre « FACTURE D'AVOIR ». Un avoir
    /// est emis des sa creation : il a toujours un document.
    /// </summary>
    private async Task<ApplicationResult<RenderedDocument>> GetOrRenderCreditNoteDocumentAsync(
        Guid creditNoteId,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var creditNoteResult = await billingService.GetCreditNoteAsync(creditNoteId, cancellationToken);

        if (!creditNoteResult.Succeeded || creditNoteResult.Value is null)
        {
            return ApplicationResult<RenderedDocument>.NotFound(creditNoteResult.Error ?? "La facture d'avoir est introuvable.");
        }

        var creditNote = creditNoteResult.Value;

        return await ServeOrRenderAsync(
            DocumentType.CreditNote,
            creditNote.Number,
            CreditNoteRenderedAuditAction,
            creditNoteId,
            async () =>
            {
                var customerResult = await billingService.GetCustomerAsync(creditNote.CustomerCode, cancellationToken);
                var settings = await applicationSettingsService.GetAsync(cancellationToken);

                return InvoiceDocumentModelBuilder.BuildCreditNote(
                    creditNote,
                    customerResult.Succeeded ? customerResult.Value : null,
                    settings);
            },
            context,
            cancellationToken);
    }

    /// <summary>
    /// L'archive si elle existe ; sinon rendu, archivage et audit de la remise. Commun a la facture
    /// et a l'avoir : seuls le type, la reference et le modele changent.
    /// </summary>
    private async Task<ApplicationResult<RenderedDocument>> ServeOrRenderAsync(
        DocumentType type,
        string reference,
        string auditAction,
        Guid sourceId,
        Func<Task<InvoiceDocumentModel>> buildModel,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var archived = await archive.FindAsync(type, reference, cancellationToken);

        if (archived is not null)
        {
            return ApplicationResult<RenderedDocument>.Success(archived);
        }

        var model = await buildModel();
        var content = invoiceRenderer.Render(model);

        var rendered = RenderedDocument.Create(
            type,
            reference,
            invoiceRenderer.TemplateVersion,
            content,
            context.UserName,
            DateTimeOffset.UtcNow);

        var stored = await archive.StoreAsync(rendered, cancellationToken);

        // Seul le rendu effectivement archive est audite : un rendu concurrent perdant (premier
        // ecrit gagne) n'a rien produit de durable et ne doit pas apparaitre comme une remise.
        if (ReferenceEquals(stored, rendered))
        {
            object details = type == DocumentType.Invoice
                ? new
                {
                    invoiceId = sourceId,
                    number = reference,
                    sha256 = stored.Sha256,
                    templateVersion = stored.TemplateVersion,
                    sizeBytes = stored.SizeBytes
                }
                : new
                {
                    creditNoteId = sourceId,
                    number = reference,
                    sha256 = stored.Sha256,
                    templateVersion = stored.TemplateVersion,
                    sizeBytes = stored.SizeBytes
                };

            await auditLogWriter.WriteAsync(
                new AuditLogEntry(
                    context.UserId,
                    context.UserName,
                    auditAction,
                    nameof(RenderedDocument),
                    stored.Id.ToString(),
                    context.IpAddress,
                    JsonSerializer.Serialize(details)),
                cancellationToken);
        }

        return ApplicationResult<RenderedDocument>.Success(stored);
    }

    private static ApplicationResult<T> Propagate<T>(ApplicationResult<RenderedDocument> failure)
    {
        var message = failure.Error ?? "Le document est indisponible.";

        return failure.ErrorType switch
        {
            ApplicationErrorType.NotFound => ApplicationResult<T>.NotFound(message),
            ApplicationErrorType.Conflict => ApplicationResult<T>.Conflict(message),
            _ => ApplicationResult<T>.Validation(message)
        };
    }
}
