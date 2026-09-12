using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Crm;
using RaqmiSystem.Domain.Directives;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Domain.Quality;
using RaqmiSystem.Domain.Regulatory;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Alerts;

/// <summary>
/// Outils communs aux sources : la gravite d'une echeance, et la cle stable d'une alerte.
/// </summary>
internal static class AlertRules
{
    /// <summary>
    /// La gravite d'une echeance. TROIS PALIERS, et le seuil d'attention est RELATIF au delai de
    /// prevenance : sur un preavis annonce trente jours a l'avance, passer en « attention » des le
    /// premier jour rendrait le niveau inutile ; sur une anomalie annoncee trois jours avant, il
    /// faut y passer vite. Le tiers restant est le compromis.
    /// </summary>
    public static AlertSeverity Severity(int daysRemaining, int leadDays) => daysRemaining switch
    {
        < 0 => AlertSeverity.Urgent,
        0 => AlertSeverity.Urgent,
        _ when daysRemaining <= Math.Max(1, leadDays / 3) => AlertSeverity.Attention,
        _ => AlertSeverity.Information
    };

    /// <summary>
    /// La cle d'une alerte : source, objet, et nature de l'echeance.
    ///
    /// ELLE NE CONTIENT NI DATE NI NOMBRE DE JOURS, a dessein. Un ecartement pose aujourd'hui doit
    /// retrouver la meme alerte demain, alors que son libelle aura change (« dans 12 jours » ->
    /// « dans 11 jours »). Une cle qui bougerait avec l'affichage rendrait l'ecartement inutile des
    /// le lendemain.
    /// </summary>
    public static string Key(AlertSourceKind kind, Guid id, string aspect) =>
        $"{kind}:{id:N}:{aspect}";

    /// <summary>« dans 12 jours », « aujourd'hui », « en retard de 3 jours ».</summary>
    public static string Horizon(int daysRemaining) => daysRemaining switch
    {
        < -1 => $"en retard de {-daysRemaining} jours",
        -1 => "en retard d'un jour",
        0 => "aujourd'hui",
        1 => "demain",
        _ => $"dans {daysRemaining.ToString(CultureInfo.CurrentCulture)} jours"
    };
}

/// <summary>Anomalies dont l'echeance de traitement approche ou est passee.</summary>
public sealed class AnomalyAlertSource(RaqmiDbContext db, ICurrentUnitScope scope) : IAlertSource
{
    public AlertSourceKind Kind => AlertSourceKind.Anomaly;

    public string ReadPermission => PermissionCatalog.AnomalyRead;

    public async Task<IReadOnlyList<Alert>> ScanAsync(DateOnly today, int leadDays, CancellationToken ct)
    {
        var horizon = today.AddDays(leadDays);

        var anomalies = await db.Set<AnomalyReport>().AsNoTracking()
            .Where(anomaly => anomaly.DueOn != null
                && anomaly.DueOn <= horizon
                // CLOTUREE OU SANS SUITE N'ALERTE PLUS : c'est precisement ce qui permet a une
                // alerte calculee de disparaitre d'elle-meme, sans menage.
                && anomaly.Status != AnomalyStatus.Cloturee
                && anomaly.Status != AnomalyStatus.SansSuite
                && (scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(anomaly.HotelUnitCode)))
            .OrderBy(anomaly => anomaly.DueOn)
            .Take(200)
            .ToListAsync(ct);

        return anomalies.Select(anomaly =>
        {
            var remaining = anomaly.DueOn!.Value.DayNumber - today.DayNumber;

            return new Alert(
                AlertRules.Key(Kind, anomaly.Id, "due"),
                Kind,
                AlertRules.Severity(remaining, leadDays),
                $"Anomalie {anomaly.Reference} à traiter {AlertRules.Horizon(remaining)}",
                $"{anomaly.Title} — {(anomaly.Assignee is null ? "affectée à personne" : "affectée à " + anomaly.Assignee)}",
                anomaly.Id,
                anomaly.Reference,
                anomaly.HotelUnitCode,
                anomaly.DueOn,
                remaining,
                TabIndex: 40);
        }).ToList();
    }
}

/// <summary>
/// Clients qui attendent encore une PREMIERE REPONSE.
///
/// LA SEULE SOURCE QUI NE COMPTE PAS EN JOURS. Un client qu'on n'a pas rappele depuis six heures
/// est deja un probleme ; le compter en jours le noierait. Le reglage donne des jours, cette source
/// les lit en heures - et la fiche du module le dit.
/// </summary>
public sealed class ComplaintAlertSource(RaqmiDbContext db, ICurrentUnitScope scope) : IAlertSource
{
    public AlertSourceKind Kind => AlertSourceKind.Complaint;

    public string ReadPermission => PermissionCatalog.ComplaintRead;

    public async Task<IReadOnlyList<Alert>> ScanAsync(DateOnly today, int leadDays, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var limit = now.AddHours(-Math.Max(1, leadDays) * 24 / 2.0);

        var complaints = await db.Set<CustomerComplaint>().AsNoTracking()
            .Where(complaint => complaint.FirstRespondedAt == null
                && complaint.Status != ComplaintStatus.Cloturee
                && complaint.Status != ComplaintStatus.SansSuite
                && complaint.ReceivedAt <= limit
                && (scope.Scope.IsGlobal || scope.Scope.AllowedUnitCodes.Contains(complaint.HotelUnitCode)))
            .OrderBy(complaint => complaint.ReceivedAt)
            .Take(200)
            .ToListAsync(ct);

        var urgentAfter = Math.Max(1, leadDays) * 24.0;

        return complaints.Select(complaint =>
        {
            var hours = complaint.HoursToFirstResponse(now);

            return new Alert(
                AlertRules.Key(Kind, complaint.Id, "first_response"),
                Kind,
                hours >= urgentAfter ? AlertSeverity.Urgent : AlertSeverity.Attention,
                $"Réclamation {complaint.Reference} sans réponse depuis {hours:N0} h",
                $"{complaint.Title} — personne n'a encore parlé à ce client",
                complaint.Id,
                complaint.Reference,
                complaint.HotelUnitCode,
                DueOn: null,
                DaysRemaining: null,
                TabIndex: 46);
        }).ToList();
    }
}

/// <summary>Contrats fournisseurs dont le preavis de denonciation approche.</summary>
public sealed class SupplierContractAlertSource(RaqmiDbContext db, ICurrentUnitScope scope) : IAlertSource
{
    public AlertSourceKind Kind => AlertSourceKind.SupplierContract;

    public string ReadPermission => PermissionCatalog.SupplierContractRead;

    public async Task<IReadOnlyList<Alert>> ScanAsync(DateOnly today, int leadDays, CancellationToken ct)
    {
        var contracts = await db.Set<SupplierContract>().AsNoTracking()
            .Where(contract => contract.Status == SupplierContractStatus.EnCours
                && (scope.Scope.IsGlobal
                    || contract.HotelUnitCode == null
                    || scope.Scope.AllowedUnitCodes.Contains(contract.HotelUnitCode)))
            .Take(400)
            .ToListAsync(ct);

        var horizon = today.AddDays(leadDays);

        // LE PREAVIS EST CALCULE PAR LE DOMAINE, pas recopie ici : NoticeDeadline connait la regle
        // (reconduction tacite, jours de preavis). La refaire donnerait deux verites.
        return contracts
            .Where(contract => contract.NoticeDeadline is { } deadline && deadline <= horizon)
            .Select(contract =>
            {
                var deadline = contract.NoticeDeadline!.Value;
                var remaining = deadline.DayNumber - today.DayNumber;

                return new Alert(
                    AlertRules.Key(Kind, contract.Id, "notice"),
                    Kind,
                    AlertRules.Severity(remaining, leadDays),
                    $"Contrat {contract.Reference} : préavis {AlertRules.Horizon(remaining)}",
                    // L'entite ne porte qu'un SupplierId : afficher l'OBJET du contrat est ce
                    // qu'un exploitant reconnait, et aller chercher le nom du fournisseur
                    // ajouterait une jointure a chaque calcul de boite.
                    $"{contract.Subject} — passé cette date, le contrat se reconduit tacitement",
                    contract.Id,
                    contract.Reference,
                    contract.HotelUnitCode,
                    deadline,
                    remaining,
                    TabIndex: 42);
            })
            .OrderBy(alert => alert.DueOn)
            .ToList();
    }
}

/// <summary>Echeances de mise en conformite de la veille juridique.</summary>
public sealed class RegulatoryAlertSource(RaqmiDbContext db, ICurrentUnitScope scope) : IAlertSource
{
    public AlertSourceKind Kind => AlertSourceKind.RegulatoryDeadline;

    public string ReadPermission => PermissionCatalog.RegulatoryRead;

    public async Task<IReadOnlyList<Alert>> ScanAsync(DateOnly today, int leadDays, CancellationToken ct)
    {
        var horizon = today.AddDays(leadDays);

        var deadlines = await db.Set<ComplianceDeadline>().AsNoTracking()
            .Where(deadline => deadline.Status == ComplianceDeadlineStatus.Open
                && deadline.DueOn <= horizon
                && (scope.Scope.IsGlobal
                    || deadline.HotelUnitCode == null
                    || scope.Scope.AllowedUnitCodes.Contains(deadline.HotelUnitCode)))
            .OrderBy(deadline => deadline.DueOn)
            .Take(200)
            .ToListAsync(ct);

        return deadlines.Select(deadline =>
        {
            var remaining = deadline.DueOn.DayNumber - today.DayNumber;

            return new Alert(
                AlertRules.Key(Kind, deadline.Id, "compliance"),
                Kind,
                AlertRules.Severity(remaining, leadDays),
                $"Mise en conformité {AlertRules.Horizon(remaining)}",
                deadline.Label,
                deadline.Id,
                null,
                deadline.HotelUnitCode,
                deadline.DueOn,
                remaining,
                TabIndex: 36);
        }).ToList();
    }
}

/// <summary>Instructions de direction diffusees dont l'echeance approche.</summary>
public sealed class InstructionAlertSource(RaqmiDbContext db, ICurrentUnitScope scope) : IAlertSource
{
    public AlertSourceKind Kind => AlertSourceKind.Instruction;

    public string ReadPermission => PermissionCatalog.InstructionRead;

    public async Task<IReadOnlyList<Alert>> ScanAsync(DateOnly today, int leadDays, CancellationToken ct)
    {
        var horizon = today.AddDays(leadDays);

        var instructions = await db.Set<DirectionInstruction>().AsNoTracking()
            .Where(instruction => instruction.Status == InstructionStatus.Issued
                && instruction.DueOn != null
                && instruction.DueOn <= horizon
                && (scope.Scope.IsGlobal
                    || instruction.HotelUnitCode == null
                    || scope.Scope.AllowedUnitCodes.Contains(instruction.HotelUnitCode)))
            .OrderBy(instruction => instruction.DueOn)
            .Take(200)
            .ToListAsync(ct);

        return instructions.Select(instruction =>
        {
            var remaining = instruction.DueOn!.Value.DayNumber - today.DayNumber;

            return new Alert(
                AlertRules.Key(Kind, instruction.Id, "due"),
                Kind,
                AlertRules.Severity(remaining, leadDays),
                $"Instruction à appliquer {AlertRules.Horizon(remaining)}",
                instruction.Title,
                instruction.Id,
                null,
                instruction.HotelUnitCode,
                instruction.DueOn,
                remaining,
                TabIndex: 37);
        }).ToList();
    }
}

/// <summary>Affaires commerciales dont la relance prevue arrive.</summary>
public sealed class OpportunityAlertSource(RaqmiDbContext db, ICurrentUnitScope scope) : IAlertSource
{
    public AlertSourceKind Kind => AlertSourceKind.Opportunity;

    public string ReadPermission => PermissionCatalog.OpportunityRead;

    public async Task<IReadOnlyList<Alert>> ScanAsync(DateOnly today, int leadDays, CancellationToken ct)
    {
        var horizon = today.AddDays(leadDays);

        var opportunities = await db.Set<Opportunity>().AsNoTracking()
            .Where(opportunity => opportunity.NextActionOn != null
                && opportunity.NextActionOn <= horizon
                && opportunity.Stage != OpportunityStage.Gagne
                && opportunity.Stage != OpportunityStage.Perdu
                && (scope.Scope.IsGlobal
                    || opportunity.HotelUnitCode == null
                    || scope.Scope.AllowedUnitCodes.Contains(opportunity.HotelUnitCode)))
            .OrderBy(opportunity => opportunity.NextActionOn)
            .Take(200)
            .ToListAsync(ct);

        return opportunities.Select(opportunity =>
        {
            var remaining = opportunity.NextActionOn!.Value.DayNumber - today.DayNumber;

            return new Alert(
                AlertRules.Key(Kind, opportunity.Id, "next_action"),
                Kind,
                AlertRules.Severity(remaining, leadDays),
                $"Relance {AlertRules.Horizon(remaining)} — {opportunity.Reference}",
                $"{opportunity.ProspectName} — {opportunity.Title}",
                opportunity.Id,
                opportunity.Reference,
                opportunity.HotelUnitCode,
                opportunity.NextActionOn,
                remaining,
                TabIndex: 43);
        }).ToList();
    }
}

/// <summary>
/// Pieces documentaires dont la duree de conservation arrive a terme.
///
/// L'ALERTE NE DECLENCHE RIEN. La GED ne purge pas, et ce module ne purge pas davantage : il
/// signale, un humain decide. Une alerte qui effacerait serait la seule operation destructrice
/// automatique du produit.
/// </summary>
public sealed class DocumentAlertSource(RaqmiDbContext db, ICurrentUnitScope scope) : IAlertSource
{
    public AlertSourceKind Kind => AlertSourceKind.Document;

    public string ReadPermission => PermissionCatalog.DocumentRead;

    public async Task<IReadOnlyList<Alert>> ScanAsync(DateOnly today, int leadDays, CancellationToken ct)
    {
        var horizon = today.AddDays(leadDays);

        var documents = await db.Set<StoredDocument>().AsNoTracking()
            .Where(document => document.RetentionUntil != null
                && document.RetentionUntil <= horizon
                && document.Status == DocumentStatus.Active
                && (scope.Scope.IsGlobal
                    || document.HotelUnitCode == null
                    || scope.Scope.AllowedUnitCodes.Contains(document.HotelUnitCode)))
            .OrderBy(document => document.RetentionUntil)
            .Take(200)
            .ToListAsync(ct);

        return documents.Select(document =>
        {
            var remaining = document.RetentionUntil!.Value.DayNumber - today.DayNumber;

            return new Alert(
                AlertRules.Key(Kind, document.Id, "retention"),
                Kind,
                AlertRules.Severity(remaining, leadDays),
                $"Conservation de {document.Reference} échue {AlertRules.Horizon(remaining)}",
                $"{document.Title} — aucune purge automatique : la décision de garder ou de détruire vous revient",
                document.Id,
                document.Reference,
                document.HotelUnitCode,
                document.RetentionUntil,
                remaining,
                TabIndex: 47);
        }).ToList();
    }
}
