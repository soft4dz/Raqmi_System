namespace RaqmiSystem.Domain.Ged;

/// <summary>
/// L'objet metier auquel une piece est rattachee.
///
/// CALQUE SUR <c>ApprovalSubjectType</c>, ET DELIBEREMENT. Le depot a deja une convention pour
/// « lien type vers un objet metier », dont le commentaire dit : brancher un nouveau sujet, c'est
/// un membre de plus ici et un appel de plus dans le service consommateur. En inventer une seconde
/// donnerait deux facons de designer la meme chose.
///
/// La valeur 0 n'existe pas : un lien non renseigne est un <c>null</c> sur la colonne, pas une
/// valeur d'enumeration qui voudrait dire « aucun ».
/// </summary>
public enum DocumentSubjectType
{
    /// <summary>Journal des anomalies (22.6) : la photo du defaut.</summary>
    Anomaly = 1,

    /// <summary>Reclamations clients (18) : photo, courriel d'origine.</summary>
    Complaint = 2,

    /// <summary>Contrats fournisseurs (20) : le contrat signe.</summary>
    SupplierContract = 3,

    /// <summary>Instructions de direction (22.8) : la piece jointe a la note.</summary>
    Instruction = 4,

    /// <summary>Veille juridique (23.6) : le texte officiel.</summary>
    RegulatoryText = 5,

    /// <summary>Dossier collaborateur (21). ATTENTION : donnees personnelles.</summary>
    Employee = 6,

    /// <summary>
    /// Factures fournisseurs (12.2) : LE PAPIER SCANNE.
    ///
    /// C'est le rattachement le plus evident du module : la facture saisie a l'ecran est la
    /// transcription d'une piece papier, et c'est cette piece qu'on ressort quand le
    /// rapprochement montre un ecart ou qu'un fournisseur conteste.
    /// </summary>
    SupplierInvoice = 7
}

/// <summary>
/// Le classement d'une piece. Grossier a dessein : une GED dont le classement est fin est une GED
/// ou personne ne classe. Le rattachement a l'objet metier fait l'essentiel du rangement ; cette
/// nature sert aux pieces qui n'ont pas d'objet, et au filtrage.
/// </summary>
public enum DocumentCategory
{
    Contrat = 1,
    Facture = 2,
    Courrier = 3,
    Photo = 4,
    PieceIdentite = 5,
    Reglementaire = 6,
    Rh = 7,
    Technique = 8,
    Autre = 9
}

/// <summary>Etat d'une piece dans la GED.</summary>
public enum DocumentStatus
{
    /// <summary>Vivante : elle se consulte, se verse, se retire.</summary>
    Active = 1,

    /// <summary>
    /// Retiree avec un motif. ELLE RESTE LISIBLE : effacer une piece, c'est effacer la preuve
    /// qu'elle a existe, et c'est exactement ce qu'un controle cherche.
    /// </summary>
    Withdrawn = 2
}

/// <summary>
/// Ce que l'extraction de texte a donne. QUATRE ISSUES DISTINCTES, parce qu'une recherche qui ne
/// trouve rien doit pouvoir dire POURQUOI : la piece n'a jamais ete analysee, elle l'a ete et ne
/// contient pas de texte, son format ne se lit pas, ou l'analyse a echoue. Un unique booleen
/// « indexe » melangerait les quatre, et l'utilisateur conclurait a tort que le document ne
/// contient pas ce qu'il cherche.
/// </summary>
public enum TextExtractionOutcome
{
    /// <summary>Jamais tentee. L'extraction se declenche a la demande, pas au depot.</summary>
    NotAttempted = 1,

    /// <summary>Du texte a ete obtenu.</summary>
    Extracted = 2,

    /// <summary>
    /// Format lisible, mais aucun texte dedans : PDF fait d'images scannees sans couche texte,
    /// ou photo sans OCR disponible. La piece est cherchable par ses metadonnees, pas par son
    /// contenu, et l'ecran le dit.
    /// </summary>
    NoTextFound = 3,

    /// <summary>Format dont ce produit ne sait pas lire le texte.</summary>
    Unsupported = 4,

    /// <summary>Tentee, echouee : fichier tronque, chiffre, corrompu.</summary>
    Failed = 5
}
