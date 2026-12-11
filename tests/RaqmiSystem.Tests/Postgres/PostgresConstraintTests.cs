using Microsoft.EntityFrameworkCore;
using Npgsql;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Domain.Approvals;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Messaging;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Revenue;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Domain.Workspace;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests.Postgres;

/// <summary>
/// Les contraintes que le schema PostgreSQL tient reellement, provoquees une a une.
///
/// Chaque test fait deux choses : il declenche la violation avec des entites du domaine (ou en
/// SQL brut quand le domaine refuse de construire la donnee illegale, ce qui est precisement le
/// cas que la contrainte de base couvre), puis il verifie que l'exception remontee est celle sur
/// laquelle les services de production s'appuient - code SQLSTATE et nom de contrainte, tels que
/// <see cref="DbUpdateExceptionExtensions"/> les lit pour repondre 409 plutot que 500. SQLite
/// remonte ces memes violations sous une autre forme (message, pas de nom d'index) : c'est ici,
/// et ici seulement, que la lecture Npgsql de ce classifieur est exercee.
///
/// Les donnees sont isolees par des codes uniques par test : la base est partagee par la
/// collection et un nettoyage entre tests ajouterait de l'ordre la ou il n'en faut pas.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait(PostgresCollection.CategoryTraitName, PostgresCollection.CategoryTraitValue)]
public sealed class PostgresConstraintTests(PostgresDatabaseFixture fixture)
{
    [PostgresFact]
    public async Task Deux_comptes_utilisateur_ne_peuvent_pas_partager_le_meme_email()
    {
        var suffix = Suffix();
        var email = $"doublon-{suffix}@example.com";

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.Users.Add(new User($"premier-{suffix}", email, "Premier compte", "hash", mustChangePassword: false));
            await dbContext.SaveChangesAsync();
        }

        await using var second = fixture.CreateDbContext();

        // Casse differente a dessein : l'unicite porte sur normalized_email, pas sur la saisie.
        second.Users.Add(new User($"second-{suffix}", email.ToUpperInvariant(), "Second compte", "hash", mustChangePassword: false));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());

        AssertPostgresViolation(exception, PostgresErrorCodes.UniqueViolation, "IX_users_normalized_email");
        Assert.True(exception.IsUniqueViolation("IX_users_normalized_email"));
    }

    [PostgresFact]
    public async Task Un_ecran_ne_s_epingle_qu_une_fois_par_compte_et_les_favoris_partent_avec_lui()
    {
        var suffix = Suffix();
        var user = new User($"favoris-{suffix}", $"favoris-{suffix}@example.com", "Compte favoris", "hash", mustChangePassword: false);
        const string screen = "01.compte.securite.ma-securite";

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.Users.Add(user);
            dbContext.Add(new UserFavorite(user.Id, screen, 0, DateTimeOffset.UtcNow));
            dbContext.Add(new UserFavorite(user.Id, "01.compte.preferences.mes-preferences", 1, DateTimeOffset.UtcNow));
            await dbContext.SaveChangesAsync();
        }

        // La clé primaire (compte, écran) interdit le doublon.
        await using (var second = fixture.CreateDbContext())
        {
            second.Add(new UserFavorite(user.Id, screen, 2, DateTimeOffset.UtcNow));

            var exception = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());

            AssertPostgresViolation(exception, PostgresErrorCodes.UniqueViolation, "PK_user_favorites");
        }

        // La position n'est pas unique : échanger deux favoris dans une même transaction passe.
        await using (var swap = fixture.CreateDbContext())
        {
            var favorites = await swap.Set<UserFavorite>().Where(favorite => favorite.UserId == user.Id).ToListAsync();

            foreach (var favorite in favorites)
            {
                favorite.MoveTo(1 - favorite.Position);
            }

            await swap.SaveChangesAsync();
        }

        // Supprimer le compte supprime ses favoris.
        await using (var removal = fixture.CreateDbContext())
        {
            await removal.Users.Where(candidate => candidate.Id == user.Id).ExecuteDeleteAsync();
        }

        await using var verification = fixture.CreateDbContext();
        Assert.Equal(0, await verification.Set<UserFavorite>().CountAsync(favorite => favorite.UserId == user.Id));
    }

    [PostgresFact]
    public async Task Une_delegation_ecrite_hors_du_domaine_respecte_ses_regles_et_survit_aux_comptes()
    {
        var suffix = Suffix();
        var delegator = new User($"delegant-{suffix}", $"delegant-{suffix}@example.com", "Délégant", "hash", mustChangePassword: false);
        var delegate_ = new User($"delegataire-{suffix}", $"delegataire-{suffix}@example.com", "Délégataire", "hash", mustChangePassword: false);
        var today = new DateOnly(2030, 3, 1);

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.Users.AddRange(delegator, delegate_);
            dbContext.Add(new ApprovalDelegation(delegator.Id, delegate_.Id, RoleCatalog.Direction, today, today.AddDays(6), "Congé", today));
            await dbContext.SaveChangesAsync();
        }

        // Le constructeur refuse ces trois lignes ; c'est pour la donnée écrite SANS lui (script,
        // import, correction à la main) que les contraintes existent, d'où le SQL brut.
        var illegal = new (Guid From, Guid To, DateOnly Start, DateOnly End, string? Role, string Constraint)[]
        {
            (delegator.Id, delegator.Id, today, today, null, "ck_approval_delegations_distinct_accounts"),
            (delegator.Id, delegate_.Id, today.AddDays(3), today, null, "ck_approval_delegations_period"),
            (delegator.Id, delegate_.Id, today, today, RoleCatalog.Cashier, "ck_approval_delegations_role")
        };

        foreach (var (from, to, start, end, role, constraint) in illegal)
        {
            await using var dbContext = fixture.CreateDbContext();

            var exception = await Assert.ThrowsAsync<PostgresException>(() => dbContext.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO approvals.approval_delegations
                    (id, delegator_user_id, delegate_user_id, role, starts_on, ends_on, created_at, created_by)
                VALUES
                    ({Guid.NewGuid()}, {from}, {to}, {role}, {start}, {end}, {DateTimeOffset.UtcNow}, {"tests"})
                """));

            Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
            Assert.Equal(constraint, exception.ConstraintName);
        }

        // Une délégation est une trace : le compte qu'elle nomme ne se supprime pas sous elle.
        await using (var removal = fixture.CreateDbContext())
        {
            var exception = await Assert.ThrowsAnyAsync<Exception>(() =>
                removal.Users.Where(candidate => candidate.Id == delegate_.Id).ExecuteDeleteAsync());

            var postgres = Assert.IsType<PostgresException>(exception.GetBaseException());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, postgres.SqlState);
            Assert.Equal("fk_approval_delegations_delegate", postgres.ConstraintName);
        }

        await using var verification = fixture.CreateDbContext();
        Assert.Equal(1, await verification.Set<ApprovalDelegation>().CountAsync(delegation => delegation.DelegatorUserId == delegator.Id));
    }

    [PostgresFact]
    public async Task Un_message_ecrit_hors_du_domaine_respecte_ses_regles_et_retient_ses_auteurs()
    {
        var suffix = Suffix();
        var author = new User($"auteur-{suffix}", $"auteur-{suffix}@example.com", "Auteur", "hash", mustChangePassword: false);
        var reader = new User($"lecteur-{suffix}", $"lecteur-{suffix}@example.com", "Lecteur", "hash", mustChangePassword: false);
        var now = new DateTimeOffset(2030, 4, 1, 8, 0, 0, TimeSpan.Zero);
        var conversation = new Conversation("Contraintes", null, null, null, now);

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.Users.AddRange(author, reader);
            dbContext.Add(conversation);
            dbContext.Add(new ConversationParticipant(conversation.Id, author.Id, now));
            dbContext.Add(new ConversationParticipant(conversation.Id, reader.Id, now));
            dbContext.Add(new ConversationMessage(conversation.Id, conversation.RegisterMessage(now), author.Id, "Premier message", now));
            await dbContext.SaveChangesAsync();
        }

        // Le domaine refuse ces lignes ; la base les refuse aussi quand on écrit sans lui.
        var illegal = new (int Sequence, string? Body, DateTimeOffset? WithdrawnAt, string SqlState, string Constraint)[]
        {
            (2, null, null, PostgresErrorCodes.CheckViolation, "ck_messages_body_or_withdrawn"),
            (2, "Texte gardé", now, PostgresErrorCodes.CheckViolation, "ck_messages_body_or_withdrawn"),
            (0, "Rang nul", null, PostgresErrorCodes.CheckViolation, "ck_messages_sequence"),
            (1, "Rang déjà pris", null, PostgresErrorCodes.UniqueViolation, "ux_messages_conversation_sequence")
        };

        foreach (var (sequence, body, withdrawnAt, sqlState, constraint) in illegal)
        {
            await using var dbContext = fixture.CreateDbContext();

            var exception = await Assert.ThrowsAsync<PostgresException>(() => dbContext.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO messaging.messages
                    (id, conversation_id, sequence, author_user_id, body, sent_at, withdrawn_at)
                VALUES
                    ({Guid.NewGuid()}, {conversation.Id}, {sequence}, {author.Id}, {body}, {now}, {withdrawnAt})
                """));

            Assert.Equal(sqlState, exception.SqlState);
            Assert.Equal(constraint, exception.ConstraintName);
        }

        // Un dossier se lie en entier ou pas du tout.
        await using (var dbContext = fixture.CreateDbContext())
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() => dbContext.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO messaging.conversations
                    (id, linked_subject_type, message_count, last_message_at, created_at, created_by)
                VALUES
                    ({Guid.NewGuid()}, {"SupplierInvoice"}, {0}, {now}, {now}, {"tests"})
                """));

            Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
            Assert.Equal("ck_conversations_linked_subject", exception.ConstraintName);
        }

        // Un compte qui a écrit ou participé ne se supprime pas sous la conversation.
        await using (var removal = fixture.CreateDbContext())
        {
            var exception = await Assert.ThrowsAnyAsync<Exception>(() =>
                removal.Users.Where(candidate => candidate.Id == author.Id).ExecuteDeleteAsync());

            var postgres = Assert.IsType<PostgresException>(exception.GetBaseException());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, postgres.SqlState);
            Assert.Contains(postgres.ConstraintName, new[] { "fk_participants_user", "fk_messages_author" });
        }

        // La purge de rétention, elle, supprime la conversation et tout ce qui en dépend.
        await using (var purge = fixture.CreateDbContext())
        {
            await purge.Set<Conversation>().Where(candidate => candidate.Id == conversation.Id).ExecuteDeleteAsync();
        }

        await using var verification = fixture.CreateDbContext();
        Assert.Equal(0, await verification.Set<ConversationMessage>().CountAsync(message => message.ConversationId == conversation.Id));
        Assert.Equal(0, await verification.Set<ConversationParticipant>().CountAsync(participant => participant.ConversationId == conversation.Id));
    }

    [PostgresFact]
    public async Task Un_evenement_d_agenda_ecrit_hors_du_domaine_respecte_ses_regles_et_retient_son_auteur()
    {
        var suffix = Suffix();
        var owner = new User($"agenda-{suffix}", $"agenda-{suffix}@example.com", "Agenda", "hash", mustChangePassword: false);
        var start = new DateTimeOffset(2030, 4, 1, 8, 0, 0, TimeSpan.Zero);

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.Users.Add(owner);
            dbContext.Add(new CalendarEvent(owner.Id, "Rendez-vous", start, start.AddHours(1), false, null, null, 15));
            await dbContext.SaveChangesAsync();
        }

        // Le domaine refuse ces lignes ; la base les refuse aussi quand on écrit sans lui.
        var illegal = new (DateTimeOffset EndsAt, bool IsAllDay, int? Reminder, string Constraint)[]
        {
            (start.AddMinutes(-1), false, null, "ck_calendar_events_period"),
            (start, true, null, "ck_calendar_events_all_day"),
            (start.AddHours(1), false, -1, "ck_calendar_events_reminder"),
            (start.AddHours(1), false, CalendarEvent.MaxReminderMinutes + 1, "ck_calendar_events_reminder")
        };

        foreach (var (endsAt, isAllDay, reminder, constraint) in illegal)
        {
            await using var dbContext = fixture.CreateDbContext();

            var exception = await Assert.ThrowsAsync<PostgresException>(() => dbContext.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO workspace.calendar_events
                    (id, owner_user_id, title, starts_at, ends_at, is_all_day, reminder_minutes_before, created_at, created_by)
                VALUES
                    ({Guid.NewGuid()}, {owner.Id}, {"Hors domaine"}, {start}, {endsAt}, {isAllDay}, {reminder}, {start}, {"tests"})
                """));

            Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
            Assert.Equal(constraint, exception.ConstraintName);
        }

        // Un compte qui tient un agenda ne se supprime pas sous ses événements.
        await using var removal = fixture.CreateDbContext();
        var failure = await Assert.ThrowsAnyAsync<Exception>(() =>
            removal.Users.Where(candidate => candidate.Id == owner.Id).ExecuteDeleteAsync());

        var postgres = Assert.IsType<PostgresException>(failure.GetBaseException());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, postgres.SqlState);
        Assert.Equal("fk_calendar_events_owner", postgres.ConstraintName);
    }

    [PostgresFact]
    public async Task Un_bareme_de_taxe_de_sejour_ecrit_hors_du_domaine_respecte_ses_bornes()
    {
        var now = DateTime.UtcNow;

        // Le domaine refuse ces baremes ; la base les refuse aussi quand on ecrit sans lui.
        // Les tables de conformite gardent leurs colonnes en PascalCase, d'ou les guillemets.
        var illegal = new (decimal Amount, int ChildReduction, int? Classification, string Constraint)[]
        {
            (0m, 0, null, "ck_tourist_tax_tariffs_amount"),
            (300m, -1, 3, "ck_tourist_tax_tariffs_child_reduction"),
            (300m, 101, 3, "ck_tourist_tax_tariffs_child_reduction"),
            (300m, 10, 6, "ck_tourist_tax_tariffs_classification")
        };

        foreach (var (amount, childReduction, classification, constraint) in illegal)
        {
            await using var dbContext = fixture.CreateDbContext();

            var exception = await Assert.ThrowsAsync<PostgresException>(() => dbContext.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO compliance.tourist_tax_tariffs
                    ("Id", "HotelUnitCode", "Label", "AmountPerPersonPerNight", "TaxesChildren", "EffectiveFrom",
                     "IsActive", "Classification", "ChildReductionPercent", "CreatedAt", "CreatedBy")
                VALUES
                    ({Guid.NewGuid()}, {"PG" + Suffix()}, {"Hors domaine"}, {amount}, {true}, {new DateOnly(2030, 1, 1)},
                     {true}, {classification}, {childReduction}, {now}, {"tests"})
                """));

            Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
            Assert.Equal(constraint, exception.ConstraintName);
        }
    }

    [PostgresFact]
    public async Task Deux_factures_emises_ne_peuvent_pas_porter_le_meme_numero()
    {
        var suffix = Suffix();
        var unitCode = $"PGU{suffix}";
        var customerCode = $"PGC{suffix}";

        // Annee et sequence tirees au hasard dans la plage legale : la base est neuve a chaque
        // execution, seul ce test emet des factures, et deux executions ne se rencontrent jamais.
        var year = Random.Shared.Next(2000, 3000);
        var sequence = Random.Shared.Next(1, 1_000_000);

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.HotelUnits.Add(new HotelUnit(unitCode, "Unite PostgreSQL", HotelUnitType.Hotel));
            dbContext.Customers.Add(new Customer(customerCode, "Client PostgreSQL", CustomerType.Company));
            dbContext.Invoices.Add(BuildIssuedInvoice(customerCode, unitCode, year, sequence));
            await dbContext.SaveChangesAsync();
        }

        await using var second = fixture.CreateDbContext();
        second.Invoices.Add(BuildIssuedInvoice(customerCode, unitCode, year, sequence));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());

        // Facture de l'ancienne serie (sans prefixe) : le numero FAC-{annee}-{sequence} et le
        // couple (annee, sequence) qui le forme sont proteges par deux index uniques ; PostgreSQL
        // signale le premier qu'il verifie.
        var postgres = AssertPostgresViolation(exception, PostgresErrorCodes.UniqueViolation);

        Assert.Contains(postgres.ConstraintName, new[] { "ux_invoices_number", "ux_invoices_legacy_year_sequence" });
        Assert.True(exception.IsUniqueViolation());
    }

    [PostgresFact]
    public async Task La_serie_d_un_etablissement_refuse_le_doublon_et_laisse_chaque_etablissement_a_sa_serie()
    {
        var suffix = Suffix();
        var unitCode = $"PGN{suffix}";
        var otherUnitCode = $"PGM{suffix}";
        var customerCode = $"PGC{suffix}";
        var year = Random.Shared.Next(2000, 3000);
        var sequence = Random.Shared.Next(1, 1_000_000);

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.HotelUnits.Add(new HotelUnit(unitCode, "Unite serie", HotelUnitType.Hotel));
            dbContext.HotelUnits.Add(new HotelUnit(otherUnitCode, "Autre unite", HotelUnitType.Hotel));
            dbContext.Customers.Add(new Customer(customerCode, "Client PostgreSQL", CustomerType.Company));
            dbContext.Invoices.Add(BuildIssuedInvoice(customerCode, unitCode, year, sequence, "S" + suffix));

            // Meme annee, meme sequence, AUTRE etablissement : sa propre serie, permis.
            dbContext.Invoices.Add(BuildIssuedInvoice(customerCode, otherUnitCode, year, sequence, "M" + suffix));
            await dbContext.SaveChangesAsync();
        }

        // Meme etablissement, meme annee, meme sequence, sous un autre prefixe (donc un autre
        // numero) : seul l'index de la serie peut le refuser, et c'est lui qui le refuse.
        await using var second = fixture.CreateDbContext();
        second.Invoices.Add(BuildIssuedInvoice(customerCode, unitCode, year, sequence, "T" + suffix));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());

        AssertPostgresViolation(exception, PostgresErrorCodes.UniqueViolation, "ux_invoices_unit_year_sequence");
        Assert.True(exception.IsUniqueViolation());
    }

    [PostgresFact]
    public async Task Deux_etablissements_ne_portent_pas_le_meme_prefixe_choisi()
    {
        var suffix = Suffix();
        var prefix = "P" + suffix[..5];

        await using (var dbContext = fixture.CreateDbContext())
        {
            var first = new HotelUnit($"PGP{suffix}", "Premier", HotelUnitType.Hotel);
            first.ChangeDocumentPrefix(prefix);
            dbContext.HotelUnits.Add(first);
            await dbContext.SaveChangesAsync();
        }

        await using var second = fixture.CreateDbContext();
        var duplicate = new HotelUnit($"PGQ{suffix}", "Second", HotelUnitType.Hotel);
        duplicate.ChangeDocumentPrefix(prefix);
        second.HotelUnits.Add(duplicate);

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());

        AssertPostgresViolation(exception, PostgresErrorCodes.UniqueViolation, "ux_hotel_units_document_prefix");
    }

    [PostgresFact]
    public async Task Un_seul_chiffre_d_affaires_par_jour_et_par_unite()
    {
        var suffix = Suffix();
        var unitCode = $"PGR{suffix}";
        var businessDate = new DateOnly(2030, 6, 15);

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.HotelUnits.Add(new HotelUnit(unitCode, "Unite CA journalier", HotelUnitType.Hotel));
            dbContext.DailyRevenues.Add(new DailyRevenue(businessDate, unitCode, 120_000m, 30_000m, 12_000m, 0m));
            await dbContext.SaveChangesAsync();
        }

        await using var second = fixture.CreateDbContext();
        second.DailyRevenues.Add(new DailyRevenue(businessDate, unitCode, 1m, 0m, 0m, 0m, "Doublon"));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());

        AssertPostgresViolation(
            exception,
            PostgresErrorCodes.UniqueViolation,
            "IX_daily_revenues_business_date_hotel_unit_code");
        Assert.True(exception.IsUniqueViolation("IX_daily_revenues_business_date_hotel_unit_code"));
    }

    [PostgresFact]
    public async Task Une_ligne_d_ecriture_ne_peut_pas_viser_un_compte_absent_du_plan()
    {
        var journalCode = $"T{Suffix()}";

        await using var dbContext = fixture.CreateDbContext();

        dbContext.AccountingJournals.Add(new AccountingJournal(journalCode, "Journal de test"));

        // Les deux codes sont bien formes (classe 7) mais n'existent pas dans accounting.chart_accounts.
        var entry = new JournalEntry(new DateOnly(2030, 1, 15), journalCode, "Ecriture sur comptes fantomes");
        entry.ReplaceLines(
        [
            new JournalEntryLine("799990", "Produit inexistant", 100m, 0m),
            new JournalEntryLine("799991", "Contrepartie inexistante", 0m, 100m)
        ]);

        dbContext.JournalEntries.Add(entry);

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());

        AssertPostgresViolation(
            exception,
            PostgresErrorCodes.ForeignKeyViolation,
            "FK_journal_entry_lines_chart_accounts_account_code");

        // Rien de l'ecriture ne doit rester : l'entete et ses lignes partent dans la meme transaction.
        await using var verification = fixture.CreateDbContext();
        Assert.Equal(0, await verification.JournalEntries.CountAsync(current => current.JournalCode == journalCode));
    }

    [PostgresFact]
    public async Task Une_ligne_d_ecriture_ecrite_hors_du_domaine_ne_peut_porter_ni_deux_cotes_ni_aucun()
    {
        var suffix = Suffix();
        var journalCode = $"T{suffix}";

        // Un code de compte numerique unique par execution : classe 7, puis cinq chiffres.
        var accountCode = $"7{Random.Shared.Next(10_000, 100_000)}";

        Guid entryId;

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.AccountingJournals.Add(new AccountingJournal(journalCode, "Journal de test"));
            dbContext.ChartAccounts.Add(new ChartAccount(accountCode, "Produit de test", AccountKind.Revenue));

            var entry = new JournalEntry(new DateOnly(2030, 1, 15), journalCode, "Ecriture d'accueil");
            entry.ReplaceLines(
            [
                new JournalEntryLine(accountCode, "Debit", 100m, 0m),
                new JournalEntryLine(accountCode, "Credit", 0m, 100m)
            ]);

            dbContext.JournalEntries.Add(entry);
            await dbContext.SaveChangesAsync();

            entryId = entry.Id;
        }

        // Le constructeur de JournalEntryLine refuse ces deux lignes : c'est justement pour la
        // donnee ecrite SANS lui (import, script, correction manuelle) que la contrainte existe.
        // Le seul moyen de la solliciter est donc le SQL brut.
        var illegalAmounts = new (decimal Debit, decimal Credit, string Case)[]
        {
            (100m, 100m, "debit ET credit"),
            (0m, 0m, "ni debit ni credit")
        };

        foreach (var (debit, credit, illegalCase) in illegalAmounts)
        {
            await using var dbContext = fixture.CreateDbContext();

            var exception = await Assert.ThrowsAsync<PostgresException>(() => dbContext.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO accounting.journal_entry_lines
                    (id, journal_entry_id, line_number, account_code, label, debit, credit, party_id)
                VALUES
                    ({Guid.NewGuid()}, {entryId}, 3, {accountCode}, {"Ligne illegale : " + illegalCase}, {debit}, {credit}, NULL)
                """));

            Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
            Assert.Equal("ck_journal_entry_lines_debit_credit_exclusive", exception.ConstraintName);
        }
    }

    [PostgresFact]
    public async Task Une_piece_n_a_qu_une_ecriture_automatique_vivante_et_le_lien_reste_coherent()
    {
        var suffix = Suffix();
        var journalCode = $"T{suffix}";
        var accountCode = $"7{Random.Shared.Next(10_000, 100_000)}";
        var unitCode = $"U{suffix}";
        var sourceId = Guid.NewGuid();
        Guid entryId;
        Guid otherEntryId;

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.AccountingJournals.Add(new AccountingJournal(journalCode, "Journal de test"));
            dbContext.ChartAccounts.Add(new ChartAccount(accountCode, "Produit de test", AccountKind.Revenue));

            JournalEntry NewEntry()
            {
                var entry = new JournalEntry(new DateOnly(2030, 1, 15), journalCode, "Ecriture automatique");
                entry.ReplaceLines(
                [
                    new JournalEntryLine(accountCode, "Debit", 100m, 0m),
                    new JournalEntryLine(accountCode, "Credit", 0m, 100m)
                ]);
                dbContext.JournalEntries.Add(entry);
                return entry;
            }

            entryId = NewEntry().Id;
            otherEntryId = NewEntry().Id;

            dbContext.Set<AutomaticPosting>().Add(new AutomaticPosting(
                AutomaticPostingSource.SalesInvoice, sourceId, "F-1", unitCode, new DateOnly(2030, 1, 15), 100m,
                entryId, DateTimeOffset.UtcNow, "tests"));
            await dbContext.SaveChangesAsync();
        }

        // Deux passages concurrents : le second lien ouvert sur la meme piece est refuse par la base.
        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.Set<AutomaticPosting>().Add(new AutomaticPosting(
                AutomaticPostingSource.SalesInvoice, sourceId, "F-1", unitCode, new DateOnly(2030, 1, 15), 100m,
                otherEntryId, DateTimeOffset.UtcNow, "tests"));

            var exception = await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());

            AssertPostgresViolation(exception, PostgresErrorCodes.UniqueViolation, "ux_automatic_postings_open_source");
            Assert.True(exception.IsUniqueViolation("ux_automatic_postings_open_source"));
        }

        // Ce que le domaine refuse de construire, ecrit en SQL brut : la base le refuse aussi.
        var illegal = new (int SourceType, int? Closure, bool ClosedAt, bool Reversal, decimal Amount, string Constraint)[]
        {
            (9, null, false, false, 100m, "ck_automatic_postings_source_type"),
            (2, null, false, false, -1m, "ck_automatic_postings_amount"),
            (2, 2, true, false, 100m, "ck_automatic_postings_closure"),
            (2, null, true, false, 100m, "ck_automatic_postings_closure"),
            (2, 1, true, true, 100m, "ck_automatic_postings_closure")
        };

        foreach (var (sourceType, closure, closedAt, reversal, amount, constraint) in illegal)
        {
            await using var dbContext = fixture.CreateDbContext();
            DateTime? closedAtValue = closedAt ? DateTime.UtcNow : null;
            Guid? reversalValue = reversal ? otherEntryId : null;

            var exception = await Assert.ThrowsAsync<PostgresException>(() => dbContext.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO accounting.automatic_postings
                    ("Id", "SourceType", "SourceId", "SourceNumber", "HotelUnitCode", "SourceDate", "Amount",
                     "JournalEntryId", "GeneratedAt", "GeneratedBy", "Closure", "ReversalEntryId", "ClosedAt", "ClosedBy",
                     "CreatedAt", "CreatedBy")
                VALUES
                    ({Guid.NewGuid()}, {sourceType}, {Guid.NewGuid()}, {"F-ILLEGAL"}, {unitCode}, {new DateOnly(2030, 1, 15)}, {amount},
                     {otherEntryId}, {DateTime.UtcNow}, {"tests"}, {closure}, {reversalValue}, {closedAtValue}, {"tests"},
                     {DateTime.UtcNow}, {"tests"})
                """));

            Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
            Assert.Equal(constraint, exception.ConstraintName);
        }

        // Une ecriture liee ne disparait pas sous le lien.
        await using (var dbContext = fixture.CreateDbContext())
        {
            var failure = await Assert.ThrowsAnyAsync<Exception>(() =>
                dbContext.Database.ExecuteSqlAsync($"DELETE FROM accounting.journal_entries WHERE id = {entryId}"));

            var postgres = Assert.IsType<PostgresException>(failure.GetBaseException());
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, postgres.SqlState);
            Assert.Equal("fk_automatic_postings_journal_entry", postgres.ConstraintName);
        }
    }

    [PostgresFact]
    public async Task Une_caisse_et_un_caissier_n_ont_qu_une_session_ouverte_meme_en_concurrence()
    {
        var suffix = Suffix();
        var unitCode = $"CS{suffix}";
        var registerA = new CashRegister(unitCode, "A", "Caisse A", 5m);
        var registerB = new CashRegister(unitCode, "B", "Caisse B", 5m);
        var now = DateTimeOffset.UtcNow;
        var businessDate = DateOnly.FromDateTime(now.UtcDateTime);

        await using (var dbContext = fixture.CreateDbContext())
        {
            dbContext.HotelUnits.Add(new HotelUnit(unitCode, "Unite caisse", HotelUnitType.Hotel));
            registerA.MarkCreated("tests", now);
            registerB.MarkCreated("tests", now);
            dbContext.AddRange(registerA, registerB);
            await dbContext.SaveChangesAsync();
        }

        CashSession NewSession(Guid registerId, string cashier)
        {
            var session = new CashSession(registerId, unitCode, cashier, businessDate, 10m, now);
            session.MarkCreated(cashier, now);
            return session;
        }

        // Deux caissiers ouvrent la meme caisse au meme instant : la base n'en garde qu'un.
        var attempts = await Task.WhenAll(
            new[] { $"premier-{suffix}", $"second-{suffix}" }.Select(async cashier =>
            {
                await using var dbContext = fixture.CreateDbContext();
                dbContext.Add(NewSession(registerA.Id, cashier));

                try
                {
                    await dbContext.SaveChangesAsync();
                    return (DbUpdateException?)null;
                }
                catch (DbUpdateException exception)
                {
                    return exception;
                }
            }));

        var failure = Assert.Single(attempts, attempt => attempt is not null);
        AssertPostgresViolation(failure!, PostgresErrorCodes.UniqueViolation, "ux_cash_sessions_open_register");
        Assert.True(failure!.IsUniqueViolation("ux_cash_sessions_open_register"));

        await using (var dbContext = fixture.CreateDbContext())
        {
            var opened = await dbContext.Set<CashSession>().SingleAsync(session => session.CashRegisterId == registerA.Id);

            // Le meme caissier sur une autre caisse : refuse aussi.
            dbContext.Add(NewSession(registerB.Id, opened.CashierUserName));
            var exception = await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());
            AssertPostgresViolation(exception, PostgresErrorCodes.UniqueViolation, "ux_cash_sessions_open_cashier");
        }

        await using (var dbContext = fixture.CreateDbContext())
        {
            var opened = await dbContext.Set<CashSession>().SingleAsync(session => session.CashRegisterId == registerA.Id);
            var lines = opened.Close(
                new Dictionary<PaymentMethod, decimal>(),
                new Dictionary<PaymentMethod, decimal> { [PaymentMethod.Cash] = 10m },
                5m,
                null,
                opened.CashierUserName,
                now);

            dbContext.AddRange(lines);
            await dbContext.SaveChangesAsync();

            // L'index unique est partiel : une session close libere la caisse.
            dbContext.Add(NewSession(registerA.Id, $"troisieme-{suffix}"));
            await dbContext.SaveChangesAsync();

            // Ecrites sans le domaine, les regles tiennent : fond positif, cloture complete, pas
            // d'auto-validation.
            var illegal = new (FormattableString Sql, string Constraint)[]
            {
                ($"UPDATE finance.cash_sessions SET opening_float = -1 WHERE id = {opened.Id}", "ck_cash_sessions_float"),
                ($"UPDATE finance.cash_sessions SET closed_by = NULL WHERE id = {opened.Id}", "ck_cash_sessions_closed"),
                ($"UPDATE finance.cash_sessions SET status = 'Validated', validated_at = now(), validated_by = upper(cashier_user_name) WHERE id = {opened.Id}", "ck_cash_sessions_validator"),
                ($"UPDATE finance.cash_sessions SET status = 'Validated' WHERE id = {opened.Id}", "ck_cash_sessions_validated")
            };

            foreach (var (sql, constraint) in illegal)
            {
                var exception = await Assert.ThrowsAsync<PostgresException>(() => dbContext.Database.ExecuteSqlAsync(sql));

                Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
                Assert.Equal(constraint, exception.ConstraintName);
            }
        }
    }

    private static Invoice BuildIssuedInvoice(string customerCode, string unitCode, int year, int sequence, string? numberPrefix = null)
    {
        var invoice = new Invoice(customerCode, unitCode, new DateOnly(2030, 3, 1));

        invoice.ReplaceLines([new InvoiceLine("Nuitee", 1m, 10_000m, 19m)]);
        invoice.CaptureCustomerSnapshot("Client PostgreSQL", null, null, null, null, null);
        invoice.CaptureIssuerSnapshot("Hotel PostgreSQL", "098765432112345", null, null, null, null);
        invoice.Issue(year, sequence, "tests", DateTimeOffset.UtcNow, numberPrefix);

        return invoice;
    }

    /// <summary>
    /// L'exception de base d'un echec de SaveChanges sur Npgsql est la <see cref="PostgresException"/>
    /// du serveur : c'est elle qui porte SQLSTATE et le nom de la contrainte, et c'est elle que
    /// <see cref="DbUpdateExceptionExtensions"/> inspecte.
    /// </summary>
    private static PostgresException AssertPostgresViolation(
        DbUpdateException exception,
        string expectedSqlState,
        string? expectedConstraintName = null)
    {
        var postgres = Assert.IsType<PostgresException>(exception.GetBaseException());

        Assert.Equal(expectedSqlState, postgres.SqlState);

        if (expectedConstraintName is not null)
        {
            Assert.Equal(expectedConstraintName, postgres.ConstraintName);
        }

        return postgres;
    }

    /// <summary>Six caracteres hexadecimaux : lettres et chiffres seulement, valides dans tous les codes du domaine.</summary>
    private static string Suffix()
    {
        return Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
    }
}
