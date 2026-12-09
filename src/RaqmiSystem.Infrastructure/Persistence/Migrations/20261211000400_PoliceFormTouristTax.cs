using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P1-5 - fiche de police complete et taxe de sejour automatique (schema compliance, existant).
    ///
    /// - police_records : destination, profession, date et lieu de delivrance de la piece, motif
    ///   d'exoneration de la taxe ; contrainte depart >= arrivee. Les colonnes sont NULLABLES : les
    ///   fiches deja saisies ne les ont pas, et c'est le domaine qui les exige pour toute fiche
    ///   nouvelle ou rectifiee.
    /// - tourist_tax_tariffs : classement de l'etablissement, reduction familiale par enfant (en
    ///   pourcentage entier), texte de reference ; contraintes de bornes.
    /// - tourist_tax_assessments : personnes exonerees, reduction appliquee, classement fige,
    ///   marque de liquidation d'office ; contraintes de bornes. Les liquidations existantes
    ///   prennent 0 exonere, 0 % de reduction, liquidation manuelle : c'est ce qu'elles etaient.
    ///
    /// Aucun nouveau schema : les droits du role applicatif sur compliance couvrent deja ces tables.
    /// </summary>
    public partial class PoliceFormTouristTax : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "DocumentIssuedOn",
                schema: "compliance",
                table: "police_records",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DocumentIssuedPlace",
                schema: "compliance",
                table: "police_records",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GoingTo",
                schema: "compliance",
                table: "police_records",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Profession",
                schema: "compliance",
                table: "police_records",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TaxExemptionReason",
                schema: "compliance",
                table: "police_records",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ChildReductionPercent",
                schema: "compliance",
                table: "tourist_tax_tariffs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Classification",
                schema: "compliance",
                table: "tourist_tax_tariffs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LegalReference",
                schema: "compliance",
                table: "tourist_tax_tariffs",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Classification",
                schema: "compliance",
                table: "tourist_tax_assessments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExemptPersons",
                schema: "compliance",
                table: "tourist_tax_assessments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsAutomatic",
                schema: "compliance",
                table: "tourist_tax_assessments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ReductionPercent",
                schema: "compliance",
                table: "tourist_tax_assessments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "ck_police_records_departure",
                schema: "compliance",
                table: "police_records",
                sql: "\"DepartedOn\" IS NULL OR \"DepartedOn\" >= \"ArrivedOn\"");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tourist_tax_tariffs_amount",
                schema: "compliance",
                table: "tourist_tax_tariffs",
                sql: "\"AmountPerPersonPerNight\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tourist_tax_tariffs_child_reduction",
                schema: "compliance",
                table: "tourist_tax_tariffs",
                sql: "\"ChildReductionPercent\" >= 0 AND \"ChildReductionPercent\" <= 100");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tourist_tax_tariffs_classification",
                schema: "compliance",
                table: "tourist_tax_tariffs",
                sql: "\"Classification\" IS NULL OR (\"Classification\" >= 0 AND \"Classification\" <= 5)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tourist_tax_assessments_exempt_persons",
                schema: "compliance",
                table: "tourist_tax_assessments",
                sql: "\"ExemptPersons\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tourist_tax_assessments_persons_nights",
                schema: "compliance",
                table: "tourist_tax_assessments",
                sql: "\"TaxablePersons\" > 0 AND \"Nights\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_tourist_tax_assessments_reduction",
                schema: "compliance",
                table: "tourist_tax_assessments",
                sql: "\"ReductionPercent\" >= 0 AND \"ReductionPercent\" <= 100");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_police_records_departure",
                schema: "compliance",
                table: "police_records");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tourist_tax_tariffs_amount",
                schema: "compliance",
                table: "tourist_tax_tariffs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tourist_tax_tariffs_child_reduction",
                schema: "compliance",
                table: "tourist_tax_tariffs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tourist_tax_tariffs_classification",
                schema: "compliance",
                table: "tourist_tax_tariffs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tourist_tax_assessments_exempt_persons",
                schema: "compliance",
                table: "tourist_tax_assessments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tourist_tax_assessments_persons_nights",
                schema: "compliance",
                table: "tourist_tax_assessments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_tourist_tax_assessments_reduction",
                schema: "compliance",
                table: "tourist_tax_assessments");

            migrationBuilder.DropColumn(name: "DocumentIssuedOn", schema: "compliance", table: "police_records");
            migrationBuilder.DropColumn(name: "DocumentIssuedPlace", schema: "compliance", table: "police_records");
            migrationBuilder.DropColumn(name: "GoingTo", schema: "compliance", table: "police_records");
            migrationBuilder.DropColumn(name: "Profession", schema: "compliance", table: "police_records");
            migrationBuilder.DropColumn(name: "TaxExemptionReason", schema: "compliance", table: "police_records");
            migrationBuilder.DropColumn(name: "ChildReductionPercent", schema: "compliance", table: "tourist_tax_tariffs");
            migrationBuilder.DropColumn(name: "Classification", schema: "compliance", table: "tourist_tax_tariffs");
            migrationBuilder.DropColumn(name: "LegalReference", schema: "compliance", table: "tourist_tax_tariffs");
            migrationBuilder.DropColumn(name: "Classification", schema: "compliance", table: "tourist_tax_assessments");
            migrationBuilder.DropColumn(name: "ExemptPersons", schema: "compliance", table: "tourist_tax_assessments");
            migrationBuilder.DropColumn(name: "IsAutomatic", schema: "compliance", table: "tourist_tax_assessments");
            migrationBuilder.DropColumn(name: "ReductionPercent", schema: "compliance", table: "tourist_tax_assessments");
        }
    }
}
