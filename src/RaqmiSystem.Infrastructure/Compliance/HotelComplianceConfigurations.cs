using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaqmiSystem.Domain.Compliance;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Compliance;

public sealed class PoliceRecordConfiguration : IEntityTypeConfiguration<PoliceRecord>
{
    public void Configure(EntityTypeBuilder<PoliceRecord> builder)
    {
        // Le domaine refuse un depart avant l'arrivee ; la base le refuse aussi pour la donnee
        // ecrite sans lui (reprise, correction a la main).
        builder.ToTable("police_records", "compliance", table => table.HasCheckConstraint(
            "ck_police_records_departure", "\"DepartedOn\" IS NULL OR \"DepartedOn\" >= \"ArrivedOn\""));

        builder.HasKey(record => record.Id);
        builder.Property(record => record.Id).ValueGeneratedNever();

        builder.Property(record => record.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(record => record.ReservationNumber).HasMaxLength(24).IsRequired();
        builder.Property(record => record.LastName).HasMaxLength(PoliceRecord.NameMaxLength).IsRequired();
        builder.Property(record => record.FirstName).HasMaxLength(PoliceRecord.NameMaxLength).IsRequired();
        builder.Property(record => record.Nationality).HasMaxLength(80).IsRequired();
        builder.Property(record => record.DocumentNumber).HasMaxLength(PoliceRecord.DocumentNumberMaxLength).IsRequired();
        builder.Property(record => record.BirthPlace).HasMaxLength(PoliceRecord.TextMaxLength);
        builder.Property(record => record.Residence).HasMaxLength(PoliceRecord.TextMaxLength);
        builder.Property(record => record.ComingFrom).HasMaxLength(PoliceRecord.TextMaxLength);
        builder.Property(record => record.GoingTo).HasMaxLength(PoliceRecord.TextMaxLength);
        builder.Property(record => record.Profession).HasMaxLength(PoliceRecord.ProfessionMaxLength);
        builder.Property(record => record.DocumentIssuedPlace).HasMaxLength(PoliceRecord.TextMaxLength);
        builder.Property(record => record.TaxExemptionReason).HasMaxLength(PoliceRecord.TextMaxLength);
        builder.Property(record => record.CancellationReason).HasMaxLength(PoliceRecord.NoteMaxLength);
        builder.Property(record => record.AmendedBy).HasMaxLength(160);
        builder.Property(record => record.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(record => record.UpdatedBy).HasMaxLength(160);

        builder.Property(record => record.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(record => record.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(record => record.AmendedAt).HasConversion(UtcInstant.Converter);

        builder.Property(record => record.DocumentKind).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(record => record.ReservationId);
        builder.HasIndex(record => new { record.HotelUnitCode, record.ArrivedOn });

        // La MEME piece d'identite ne s'inscrit pas deux fois sur le meme sejour : ce serait
        // declarer deux fois la meme personne, et gonfler la frequentation remise au tourisme.
        // Filtre sur les fiches vivantes : une fiche annulee puis ressaisie est legitime.
        //
        // LA COLONNE EST CITEE ENTRE GUILLEMETS, en PascalCase. Ce fichier ne declare aucun
        // HasColumnName : ses colonnes portent donc le nom de la propriete, et un filtre ecrit en
        // snake_case viserait une colonne inexistante. Le depot melange les deux conventions
        // (Crm et HumanResources nomment leurs colonnes, DataProtection et Compliance non), et
        // c'est la convention du FICHIER qui decide, pas celle du voisin.
        builder.HasIndex(record => new { record.ReservationId, record.DocumentNumber })
            .IsUnique()
            .HasFilter("\"IsCancelled\" = false");

        builder.HasOne<Reservation>()
            .WithMany()
            .HasForeignKey(record => record.ReservationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TouristTaxTariffConfiguration : IEntityTypeConfiguration<TouristTaxTariff>
{
    public void Configure(EntityTypeBuilder<TouristTaxTariff> builder)
    {
        builder.ToTable("tourist_tax_tariffs", "compliance", table =>
        {
            table.HasCheckConstraint("ck_tourist_tax_tariffs_amount", "\"AmountPerPersonPerNight\" > 0");
            table.HasCheckConstraint(
                "ck_tourist_tax_tariffs_child_reduction",
                "\"ChildReductionPercent\" >= 0 AND \"ChildReductionPercent\" <= 100");
            table.HasCheckConstraint(
                "ck_tourist_tax_tariffs_classification",
                "\"Classification\" IS NULL OR (\"Classification\" >= 0 AND \"Classification\" <= 5)");
        });

        builder.HasKey(tariff => tariff.Id);
        builder.Property(tariff => tariff.Id).ValueGeneratedNever();

        builder.Property(tariff => tariff.HotelUnitCode).HasMaxLength(32);
        builder.Property(tariff => tariff.Label).HasMaxLength(TouristTaxTariff.LabelMaxLength).IsRequired();
        builder.Property(tariff => tariff.AmountPerPersonPerNight).HasPrecision(18, 2);
        builder.Property(tariff => tariff.LegalReference).HasMaxLength(TouristTaxTariff.LegalReferenceMaxLength);
        builder.Property(tariff => tariff.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(tariff => tariff.UpdatedBy).HasMaxLength(160);
        builder.Property(tariff => tariff.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(tariff => tariff.UpdatedAt).HasConversion(UtcInstant.Converter);

        builder.HasIndex(tariff => new { tariff.HotelUnitCode, tariff.EffectiveFrom });

        // PAS d'index unique sur le chevauchement : une periode qui se recouvre ne s'exprime pas
        // en index. La garde vit dans le service, en transaction Serializable - meme choix que le
        // chevauchement des contrats d'amarrage, et pour la meme raison.
    }
}

public sealed class TouristTaxAssessmentConfiguration : IEntityTypeConfiguration<TouristTaxAssessment>
{
    public void Configure(EntityTypeBuilder<TouristTaxAssessment> builder)
    {
        builder.ToTable("tourist_tax_assessments", "compliance", table =>
        {
            table.HasCheckConstraint("ck_tourist_tax_assessments_exempt_persons", "\"ExemptPersons\" >= 0");
            table.HasCheckConstraint(
                "ck_tourist_tax_assessments_persons_nights", "\"TaxablePersons\" > 0 AND \"Nights\" > 0");
            table.HasCheckConstraint(
                "ck_tourist_tax_assessments_reduction",
                "\"ReductionPercent\" >= 0 AND \"ReductionPercent\" <= 100");
        });

        builder.HasKey(assessment => assessment.Id);
        builder.Property(assessment => assessment.Id).ValueGeneratedNever();

        builder.Property(assessment => assessment.HotelUnitCode).HasMaxLength(32).IsRequired();
        builder.Property(assessment => assessment.ReservationNumber).HasMaxLength(24).IsRequired();
        builder.Property(assessment => assessment.SourceReference).HasMaxLength(120).IsRequired();
        builder.Property(assessment => assessment.AssessedBy).HasMaxLength(160).IsRequired();
        builder.Property(assessment => assessment.CreatedBy).HasMaxLength(160).IsRequired();
        builder.Property(assessment => assessment.UpdatedBy).HasMaxLength(160);

        builder.Property(assessment => assessment.CreatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(assessment => assessment.UpdatedAt).HasConversion(UtcInstant.Converter);
        builder.Property(assessment => assessment.AssessedAt).HasConversion(UtcInstant.Converter);

        builder.Property(assessment => assessment.AmountPerPersonPerNight).HasPrecision(18, 2);

        // UN SEJOUR, UNE LIQUIDATION. C'est la garde qui empeche de faire payer la taxe deux fois
        // au meme client - la faute la moins pardonnable du module.
        builder.HasIndex(assessment => assessment.ReservationId).IsUnique();
        builder.HasIndex(assessment => new { assessment.HotelUnitCode, assessment.DepartureDate });

        builder.HasOne<Reservation>()
            .WithMany()
            .HasForeignKey(assessment => assessment.ReservationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
