namespace RaqmiSystem.Domain.Alerts;

/// <summary>
/// D'où vient une alerte ou une notification.
///
/// UNE VALEUR PAR MODULE QUI EN PRODUIT, et c'est aussi la cle de reglage : on regle le delai de
/// prevenance PAR NATURE de source, parce qu'un preavis de contrat se prepare des semaines a
/// l'avance alors qu'une anomalie en retard se traite le jour meme.
/// </summary>
public enum AlertSourceKind
{
    /// <summary>Journal des anomalies (22.6) : echeance de traitement.</summary>
    Anomaly = 1,

    /// <summary>Reclamations clients (18) : client sans premiere reponse.</summary>
    Complaint = 2,

    /// <summary>Contrats fournisseurs (20) : preavis de denonciation.</summary>
    SupplierContract = 3,

    /// <summary>Veille juridique (23.6) : echeance de mise en conformite.</summary>
    RegulatoryDeadline = 4,

    /// <summary>Instructions de direction (22.8) : echeance, accuses manquants.</summary>
    Instruction = 5,

    /// <summary>Prospection (20.2) : relance prevue sur une affaire.</summary>
    Opportunity = 6,

    /// <summary>Gestion documentaire (27) : fin de duree de conservation.</summary>
    Document = 7,

    /// <summary>Un fait qu'un module a signale : affectation, depot, decision.</summary>
    Event = 8,

    /// <summary>
    /// Mon agenda (1.11) : le rappel d'un evenement personnel. Comme <see cref="Event"/>, il ne se
    /// regle pas au niveau du groupe - son delai est choisi evenement par evenement par son auteur.
    /// </summary>
    Agenda = 9
}

/// <summary>
/// Ce que l'alerte demande. TROIS NIVEAUX SEULEMENT : au-dela, plus personne ne fait la difference,
/// et une echelle que personne ne lit vaut une echelle a un seul niveau.
/// </summary>
public enum AlertSeverity
{
    /// <summary>Pour information : l'echeance approche.</summary>
    Information = 1,

    /// <summary>À traiter : l'echeance est proche ou le delai court.</summary>
    Attention = 2,

    /// <summary>En retard : la date est passee, ou le client attend depuis trop longtemps.</summary>
    Urgent = 3
}
