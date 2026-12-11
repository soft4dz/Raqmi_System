using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Directives;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.HumanResources;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Domain.Quality;
using RaqmiSystem.Domain.Regulatory;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Ged;

/// <summary>
/// Repond a la seule question que la GED pose aux autres modules : « cet objet existe-t-il, et le
/// jeton courant y a-t-il acces ? ».
///
/// UN SEUL FICHIER, UN BRANCHEMENT PAR TYPE. On aurait pu poser une implementation du port dans
/// chacun des modules concernes ; ca aurait fait sept classes de huit lignes, toutes identiques
/// a la requete pres, et surtout ca aurait oblige a ROUVRIR autant de modules deja livres et testes.
/// Ici, brancher un sujet de plus est un membre d'enumeration et un <c>case</c> - la
/// facture fournisseur, septieme sujet, a coute exactement cela - exactement ce
/// que promet le commentaire d'<c>ApprovalSubjectType</c>, dont ce module reprend la convention.
///
/// LE RESOLVEUR NE LIT QUE. Il ne modifie aucun objet metier, n'appelle aucun service, et se
/// contente de projeter deux colonnes - c'est ce qui rend acceptable qu'il connaisse autant d'entites.
///
/// L'UNITE RENDUE PEUT ETRE NULLE, et ce n'est pas un echec : un texte reglementaire, une note au
/// groupe entier ou un contrat-cadre n'appartiennent a aucun hotel. La piece herite de cette
/// portee ; lui en inventer une la rangerait dans un hotel au hasard.
/// </summary>
public sealed class DocumentSubjectResolver(RaqmiDbContext db, ICurrentUnitScope currentScope)
    : IDocumentSubjectResolver
{
    public async Task<DocumentSubject?> ResolveAsync(DocumentSubjectType type, Guid id, CancellationToken ct)
    {
        // Chaque branche projette (unite, reference lisible) SANS materialiser l'entite : une
        // anomalie porte sa description complete, et la charger pour lire deux colonnes serait du
        // gaspillage a chaque depot.
        var found = type switch
        {
            DocumentSubjectType.Anomaly => await db.Set<AnomalyReport>().AsNoTracking()
                .Where(anomaly => anomaly.Id == id)
                .Select(anomaly => new Projection(anomaly.HotelUnitCode, anomaly.Reference))
                .SingleOrDefaultAsync(ct),

            DocumentSubjectType.Complaint => await db.Set<CustomerComplaint>().AsNoTracking()
                .Where(complaint => complaint.Id == id)
                .Select(complaint => new Projection(complaint.HotelUnitCode, complaint.Reference))
                .SingleOrDefaultAsync(ct),

            DocumentSubjectType.SupplierContract => await db.Set<SupplierContract>().AsNoTracking()
                .Where(contract => contract.Id == id)
                .Select(contract => new Projection(contract.HotelUnitCode, contract.Reference))
                .SingleOrDefaultAsync(ct),

            // Une instruction n'a PAS de reference : elle se designe par son titre. On le tronque
            // ici plutot que de laisser le domaine refuser une reference trop longue.
            DocumentSubjectType.Instruction => await db.Set<DirectionInstruction>().AsNoTracking()
                .Where(instruction => instruction.Id == id)
                .Select(instruction => new Projection(instruction.HotelUnitCode, instruction.Title))
                .SingleOrDefaultAsync(ct),

            // Un texte reglementaire ne porte aucune unite : il s'applique au groupe.
            DocumentSubjectType.RegulatoryText => await db.Set<RegulatoryText>().AsNoTracking()
                .Where(text => text.Id == id)
                .Select(text => new Projection(null, text.Reference))
                .SingleOrDefaultAsync(ct),

            // La facture porte TOUJOURS une unite : c'est l'hotel qui paie.
            DocumentSubjectType.SupplierInvoice => await db.Set<SupplierInvoice>().AsNoTracking()
                .Where(invoice => invoice.Id == id)
                .Select(invoice => new Projection(invoice.HotelUnitCode, invoice.Reference))
                .SingleOrDefaultAsync(ct),

            DocumentSubjectType.Employee => await db.Set<Employee>().AsNoTracking()
                .Where(employee => employee.Id == id)
                .Select(employee => new Projection(employee.HotelUnitCode, employee.EmployeeNumber))
                .SingleOrDefaultAsync(ct),

            _ => null
        };

        if (found is null)
        {
            return null;
        }

        // LE PERIMETRE EST VERIFIE ICI, PAS DANS LA REQUETE. Le faire dans chaque branche
        // repeterait la meme clause dans chaque branche, et une seule oubliee ouvrirait un acces a l'unite
        // d'a cote sans que rien ne le signale.
        if (found.HotelUnitCode is { } unit && !currentScope.Scope.Allows(unit))
        {
            return null;
        }

        var reference = found.Reference.Trim();

        return new DocumentSubject(
            found.HotelUnitCode,
            reference.Length <= 40 ? reference : reference[..40]);
    }

    /// <summary>Projection interne : deux colonnes, jamais l'entite entiere.</summary>
    private sealed record Projection(string? HotelUnitCode, string Reference);
}
