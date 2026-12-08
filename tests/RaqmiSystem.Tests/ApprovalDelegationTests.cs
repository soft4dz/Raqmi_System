using RaqmiSystem.Domain.Approvals;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// « Mes délégations » (module 1.9), règles de domaine : ce que la ligne seule permet de dire
/// (période, 90 jours, comptes distincts, rôle délégable, état au jour dit) et la règle du
/// créateur portée par <see cref="ApprovalInstance.Decide"/> (décision 4 du cahier des charges).
/// </summary>
public sealed class ApprovalDelegationTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);

    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    private static readonly Guid Delegator = Guid.NewGuid();

    private static readonly Guid Delegate = Guid.NewGuid();

    [Fact]
    public void Une_delegation_valide_garde_ses_bornes_son_role_canonique_et_son_motif()
    {
        var delegation = new ApprovalDelegation(Delegator, Delegate, " DIRECTION ", Today, Today.AddDays(89), "  Congé annuel ", Today);

        Assert.Equal(RoleCatalog.Direction, delegation.Role);
        Assert.Equal(Today, delegation.StartsOn);
        Assert.Equal(Today.AddDays(89), delegation.EndsOn);
        Assert.Equal("Congé annuel", delegation.Reason);
        Assert.Null(delegation.RevokedAt);
    }

    [Fact]
    public void Tous_les_roles_se_disent_par_un_role_nul()
    {
        var delegation = new ApprovalDelegation(Delegator, Delegate, "  ", Today, Today, null, Today);

        Assert.Null(delegation.Role);
        Assert.Null(delegation.Reason);

        foreach (var role in RoleCatalog.ApprovalDeciderRoles)
        {
            Assert.True(delegation.Covers(role));
        }
    }

    [Fact]
    public void Les_regles_de_la_ligne_sont_refusees_a_la_construction()
    {
        // Soi-même.
        Assert.Throws<ArgumentException>(() => new ApprovalDelegation(Delegator, Delegator, null, Today, Today, null, Today));

        // Un compte manquant.
        Assert.Throws<ArgumentException>(() => new ApprovalDelegation(Guid.Empty, Delegate, null, Today, Today, null, Today));

        // Pas de départ dans le passé.
        Assert.Throws<ArgumentException>(() => new ApprovalDelegation(Delegator, Delegate, null, Today.AddDays(-1), Today, null, Today));

        // La fin avant le début.
        Assert.Throws<ArgumentException>(() => new ApprovalDelegation(Delegator, Delegate, null, Today.AddDays(3), Today.AddDays(2), null, Today));

        // 91 jours, bornes comprises : un de trop.
        var tooLong = Assert.Throws<ArgumentException>(() =>
            new ApprovalDelegation(Delegator, Delegate, null, Today, Today.AddDays(ApprovalDelegation.MaxDays), null, Today));
        Assert.Contains("90 jours", tooLong.Message);

        // Un rôle qui ne décide rien.
        Assert.Throws<ArgumentException>(() => new ApprovalDelegation(Delegator, Delegate, RoleCatalog.Cashier, Today, Today, null, Today));
        Assert.Throws<ArgumentException>(() => new ApprovalDelegation(Delegator, Delegate, "chef.du.bonheur", Today, Today, null, Today));

        // Un motif trop long.
        Assert.Throws<ArgumentException>(() =>
            new ApprovalDelegation(Delegator, Delegate, null, Today, Today, new string('m', ApprovalDelegation.ReasonMaxLength + 1), Today));
    }

    [Fact]
    public void L_etat_se_calcule_au_jour_dit()
    {
        var delegation = new ApprovalDelegation(Delegator, Delegate, RoleCatalog.Direction, Today.AddDays(2), Today.AddDays(4), null, Today);

        Assert.Equal(ApprovalDelegationStatus.Upcoming, delegation.StatusOn(Today.AddDays(1)));
        Assert.Equal(ApprovalDelegationStatus.Active, delegation.StatusOn(Today.AddDays(2)));
        Assert.Equal(ApprovalDelegationStatus.Active, delegation.StatusOn(Today.AddDays(4)));
        Assert.Equal(ApprovalDelegationStatus.Expired, delegation.StatusOn(Today.AddDays(5)));

        Assert.False(delegation.IsActiveOn(Today.AddDays(1)));
        Assert.True(delegation.IsActiveOn(Today.AddDays(3)));

        delegation.Revoke("admin", Now, Today);

        Assert.Equal(ApprovalDelegationStatus.Revoked, delegation.StatusOn(Today.AddDays(3)));
        Assert.False(delegation.IsActiveOn(Today.AddDays(3)));
        Assert.Equal("admin", delegation.RevokedBy);
    }

    [Fact]
    public void Une_delegation_se_revoque_une_fois_et_jamais_apres_sa_fin()
    {
        var delegation = new ApprovalDelegation(Delegator, Delegate, null, Today, Today.AddDays(1), null, Today);

        delegation.Revoke("delegant", Now, Today);

        Assert.Throws<InvalidOperationException>(() => delegation.Revoke("delegant", Now, Today));

        var finished = new ApprovalDelegation(Delegator, Delegate, null, Today, Today.AddDays(1), null, Today);

        Assert.Throws<InvalidOperationException>(() => finished.Revoke("delegant", Now.AddDays(3), Today.AddDays(2)));
    }

    [Theory]
    [InlineData(RoleCatalog.Direction, 0, 2, true)]          // même rôle, jours communs
    [InlineData(null, 0, 2, true)]                           // « tous » recouvre tout rôle
    [InlineData(RoleCatalog.UnitManager, 0, 2, false)]       // autre rôle
    [InlineData(RoleCatalog.Direction, 5, 6, false)]         // jours disjoints
    [InlineData(RoleCatalog.Direction, 3, 6, true)]          // un jour commun, la borne
    public void Deux_delegations_se_recouvrent_par_un_role_et_un_jour_communs(string? role, int fromOffset, int toOffset, bool expected)
    {
        var existing = new ApprovalDelegation(Delegator, Delegate, RoleCatalog.Direction, Today, Today.AddDays(3), null, Today);

        Assert.Equal(expected, existing.Overlaps(role, Today.AddDays(fromOffset), Today.AddDays(toOffset)));

        existing.Revoke("delegant", Now, Today);

        // Une délégation révoquée ne recouvre plus rien.
        Assert.False(existing.Overlaps(role, Today.AddDays(fromOffset), Today.AddDays(toOffset)));
    }

    // ------------------------------------------------- la règle du créateur (décision 4)

    [Fact]
    public void Celui_qui_ouvre_une_demande_ne_la_decide_pas_lui_meme()
    {
        var instance = OpenedBy("controle");

        var direct = Assert.Throws<InvalidOperationException>(() =>
            instance.Decide("CONTROLE", [RoleCatalog.Direction], approved: true, comment: null, Now));
        Assert.Contains("ouvert cette demande", direct.Message);

        Assert.Empty(instance.Decisions);
        Assert.Equal(ApprovalInstanceStatus.InProgress, instance.Status);
    }

    [Fact]
    public void Personne_ne_decide_pour_le_compte_de_celui_qui_a_ouvert_la_demande()
    {
        var instance = OpenedBy("dg");

        var onBehalf = Assert.Throws<InvalidOperationException>(() =>
            instance.Decide("adjoint", [RoleCatalog.Direction], approved: true, comment: null, Now, onBehalfOf: "dg"));
        Assert.Contains("pour son compte", onBehalf.Message);

        Assert.Empty(instance.Decisions);
    }

    [Fact]
    public void Une_decision_par_delegation_nomme_les_deux_comptes()
    {
        var instance = OpenedBy("controle");

        instance.Decide("adjoint", [RoleCatalog.Direction], approved: true, comment: "Pour le DG absent", Now, onBehalfOf: " dg ");

        var decision = Assert.Single(instance.Decisions);
        Assert.Equal("adjoint", decision.DecidedBy);
        Assert.Equal("dg", decision.OnBehalfOf);
        Assert.Equal(ApprovalInstanceStatus.Approved, instance.Status);
    }

    [Fact]
    public void Une_demande_ouverte_par_le_systeme_n_ecarte_personne()
    {
        // Sans MarkCreated, l'auteur est « system » : aucun compte ne s'appelle ainsi, et la règle
        // ne doit pas refuser un décideur au motif d'un auteur qui n'est personne.
        var instance = new ApprovalInstance(ActiveCircuit(), "REF-SYS");

        Assert.False(instance.IsOpenedBy("system"));

        instance.Decide("dg", [RoleCatalog.Direction], approved: true, comment: null, Now);

        Assert.Null(Assert.Single(instance.Decisions).OnBehalfOf);
    }

    private static ApprovalInstance OpenedBy(string userName)
    {
        var instance = new ApprovalInstance(ActiveCircuit(), "REF-" + Guid.NewGuid().ToString("N")[..8]);
        instance.MarkCreated(userName, Now);

        return instance;
    }

    private static ApprovalCircuit ActiveCircuit()
    {
        var circuit = new ApprovalCircuit("CIRC-DELEG", "Signature direction", ApprovalSubjectType.PaymentOrder);
        circuit.ReplaceSteps([new ApprovalStep("Signature de la direction", RoleCatalog.Direction)]);
        circuit.Activate();

        return circuit;
    }
}
