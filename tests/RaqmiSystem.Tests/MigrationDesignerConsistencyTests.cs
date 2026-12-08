using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// Les Designers des migrations disent la verite sur le schema.
///
/// POURQUOI CE TEST EXISTE. Le decoupage en lots (doc 13) a reconstruit a la main les Designers des
/// migrations 20261209000100 a 20261209001200, sans passer par <c>dotnet ef migrations add</c>. Or
/// EF ne relit jamais un Designer pour appliquer une migration : il s'en sert pour calculer la
/// MIGRATION SUIVANTE et pour le retrait (<c>migrations remove</c>). Un Designer faux ne casse donc
/// rien aujourd'hui ; il casse la prochaine migration generee, qui recreerait ou oublierait des
/// tables, et personne ne le verrait avant une base de production.
///
/// LA REGLE FIXEE. Pour chaque migration, les operations de son <c>Up</c> sont EXACTEMENT l'ecart
/// que le comparateur d'EF calcule entre le Designer precedent et le sien. Et le snapshot est le
/// Designer de la derniere migration. Ce test ne demande aucune base : il tourne partout, CI
/// comprise, contrairement aux tests PostgreSQL.
/// </summary>
public sealed class MigrationDesignerConsistencyTests
{
    [Fact]
    public void Chaque_migration_est_l_ecart_exact_entre_son_Designer_et_le_precedent()
    {
        using var dbContext = CreateDbContext();
        var assembly = dbContext.GetService<IMigrationsAssembly>();
        var differ = dbContext.GetService<IMigrationsModelDiffer>();
        var initializer = dbContext.GetService<IModelRuntimeInitializer>();
        var provider = dbContext.Database.ProviderName!;

        var mismatches = new List<string>();
        IModel? previous = null;

        foreach (var (id, type) in assembly.Migrations.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            var migration = assembly.CreateMigration(type, provider);
            var target = Finalize(migration.TargetModel!, initializer);

            var expected = differ.GetDifferences(previous?.GetRelationalModel(), target.GetRelationalModel())
                .Select(Describe)
                .ToHashSet(StringComparer.Ordinal);

            // Les SqlOperation sont des reprises de donnees ecrites a la main : le comparateur de
            // modeles n'en produit jamais, elles n'ont pas de pendant a verifier.
            var actual = migration.UpOperations
                .Where(operation => operation is not SqlOperation)
                .Select(Describe)
                .ToHashSet(StringComparer.Ordinal);

            mismatches.AddRange(expected.Except(actual).Order().Select(line => $"{id} : manque a la migration -> {line}"));
            mismatches.AddRange(actual.Except(expected).Order().Select(line => $"{id} : absent du Designer -> {line}"));

            previous = target;
        }

        Assert.True(
            mismatches.Count == 0,
            "Un Designer ne decrit pas le schema que sa migration produit. Regenerer la migration " +
            "concernee avec dotnet ef, ou corriger son Designer :" + Environment.NewLine +
            string.Join(Environment.NewLine, mismatches.Take(40)));
    }

    [Fact]
    public void Le_snapshot_est_le_Designer_de_la_derniere_migration()
    {
        using var dbContext = CreateDbContext();
        var assembly = dbContext.GetService<IMigrationsAssembly>();
        var differ = dbContext.GetService<IMigrationsModelDiffer>();
        var initializer = dbContext.GetService<IModelRuntimeInitializer>();

        var lastType = assembly.Migrations.OrderBy(entry => entry.Key, StringComparer.Ordinal).Last().Value;
        var last = Finalize(assembly.CreateMigration(lastType, dbContext.Database.ProviderName!).TargetModel!, initializer);
        var snapshot = Finalize(assembly.ModelSnapshot!.Model, initializer);

        var differences = differ.GetDifferences(last.GetRelationalModel(), snapshot.GetRelationalModel())
            .Select(Describe)
            .ToArray();

        Assert.True(
            differences.Length == 0,
            "Le snapshot s'ecarte du Designer de la derniere migration : la prochaine migration " +
            "generee serait calculee depuis un etat que la base n'a jamais eu." + Environment.NewLine +
            string.Join(Environment.NewLine, differences.Take(40)));
    }

    /// <summary>
    /// Le script de remappage (deploy/postgres/remap-decoupage-migrations.sql) renomme dans
    /// l'historique EF les douze migrations de la branche de septembre. Une faute de frappe dans
    /// un identifiant ne se verrait qu'au jour de la mise a jour d'une telle base : la migration
    /// serait rejouee et s'arreterait sur une table existante. Ce test relit la correspondance.
    /// </summary>
    [Fact]
    public void Le_remappage_de_septembre_renomme_vers_les_migrations_du_decoupage()
    {
        using var dbContext = CreateDbContext();
        var known = dbContext.GetService<IMigrationsAssembly>().Migrations.Keys.ToHashSet(StringComparer.Ordinal);

        var script = File.ReadAllText(LocateRepositoryFile("deploy/postgres/remap-decoupage-migrations.sql"));
        var pairs = System.Text.RegularExpressions.Regex
            .Matches(script, @"\('(?<old>\d{14}_\w+)',\s*'(?<new>\d{14}_\w+)'\)")
            .Select(match => (Old: match.Groups["old"].Value, New: match.Groups["new"].Value))
            .ToArray();

        Assert.Equal(12, pairs.Length);
        Assert.All(pairs, pair =>
        {
            // Meme classe de migration : seul l'horodatage a change au decoupage.
            Assert.Equal(pair.Old[15..], pair.New[15..]);
            Assert.Contains(pair.New, known);
            Assert.DoesNotContain(pair.Old, known);
        });
        Assert.Equal(
            known.Where(id => id.StartsWith("202612090", StringComparison.Ordinal) || id.StartsWith("202612091", StringComparison.Ordinal)).Order(),
            pairs.Select(pair => pair.New).Order());
    }

    private static string LocateRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "RaqmiSystem.sln")))
            {
                return Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
            }
        }

        throw new InvalidOperationException("Racine du depot (RaqmiSystem.sln) introuvable depuis " + AppContext.BaseDirectory);
    }

    /// <summary>
    /// Contexte Npgsql jamais connecte : les annotations des Designers sont celles de Npgsql, le
    /// comparateur doit donc etre le sien. Aucune requete n'est emise.
    /// </summary>
    private static RaqmiDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<RaqmiDbContext>()
            .UseNpgsql("Host=localhost;Database=raqmi_designer_check")
            .Options);

    /// <summary>Meme preparation que le Migrator d'EF avant de comparer deux modeles.</summary>
    private static IModel Finalize(IModel model, IModelRuntimeInitializer initializer)
    {
        if (model is IMutableModel mutable)
        {
            model = mutable.FinalizeModel();
        }

        return initializer.Initialize(model, designTime: true, validationLogger: null);
    }

    /// <summary>
    /// Empreinte d'une operation : sa nature, sa cible et ce qui change le schema (colonnes et
    /// types, cles, index et filtres). Deux migrations aux empreintes egales produisent le meme schema.
    /// </summary>
    private static string Describe(MigrationOperation operation)
    {
        string? Read(string property) =>
            operation.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance)?.GetValue(operation) as string;

        var head = $"{operation.GetType().Name} {Read("Schema")}.{Read("Table")}.{Read("Name")}";

        return operation switch
        {
            CreateTableOperation create => head
                + " [" + string.Join(", ", create.Columns
                    .OrderBy(column => column.Name, StringComparer.Ordinal)
                    .Select(column => $"{column.Name}:{column.ColumnType ?? column.ClrType.Name}:{Nullability(column.IsNullable)}"))
                + "] pk=" + string.Join(",", create.PrimaryKey?.Columns ?? [])
                + " fk=" + string.Join(";", create.ForeignKeys
                    .Select(key => $"{key.Name}({string.Join(",", key.Columns)})->{key.PrincipalSchema}.{key.PrincipalTable} {key.OnDelete}")
                    .Order(StringComparer.Ordinal))
                + " uq=" + string.Join(";", create.UniqueConstraints.Select(key => key.Name).Order(StringComparer.Ordinal))
                + " ck=" + string.Join(";", create.CheckConstraints.Select(check => $"{check.Name}:{check.Sql}").Order(StringComparer.Ordinal)),
            AddColumnOperation add => head + $" {add.ColumnType ?? add.ClrType.Name}:{Nullability(add.IsNullable)}",
            AlterColumnOperation alter => head + $" {alter.ColumnType ?? alter.ClrType.Name}:{Nullability(alter.IsNullable)}",
            CreateIndexOperation index => head
                + " (" + string.Join(",", index.Columns) + ")"
                + (index.IsUnique ? " unique" : string.Empty)
                + (index.Filter is null ? string.Empty : " where " + index.Filter),
            AddForeignKeyOperation key => head
                + $" ({string.Join(",", key.Columns)})->{key.PrincipalSchema}.{key.PrincipalTable} {key.OnDelete}",
            AddCheckConstraintOperation check => head + " " + check.Sql,
            _ => head
        };
    }

    private static string Nullability(bool isNullable) => isNullable ? "null" : "notnull";
}
