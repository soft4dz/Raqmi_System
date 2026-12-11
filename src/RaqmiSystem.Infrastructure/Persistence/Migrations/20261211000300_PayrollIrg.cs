using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// P1-4, IRG sur salaires : les règles de l'article 104 du CIDTA (LF 2022) deviennent des
    /// paramètres du jeu de paie versionné - abattement de 40 % sur l'IMPÔT borné, exonération,
    /// lissage du régime général et du régime particulier, arrondi de la base - et la fiche salarié
    /// porte le régime particulier (travailleur handicapé, retraité du régime général).
    ///
    /// Aucune reprise de données, volontairement : les jeux existants reçoivent 0 partout, ce qui
    /// reproduit au centime le calcul d'avant et garde recalculables les périodes déjà produites.
    /// Appliquer la règle légale demande de saisir un NOUVEAU jeu (voir docs/modules/paie-irg-controle.md).
    /// </summary>
    public partial class PayrollIrg : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "irg_special_regime",
                schema: "hr",
                table: "employees",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_base_rounding_step",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_exemption_threshold",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_smoothing_deduction",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_smoothing_multiplier",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,12)",
                precision: 18,
                scale: 12,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_smoothing_upper_bound",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_special_smoothing_deduction",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_special_smoothing_multiplier",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,12)",
                precision: 18,
                scale: 12,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_special_smoothing_upper_bound",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_tax_abatement_maximum",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_tax_abatement_minimum",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "irg_tax_abatement_rate",
                schema: "hr",
                table: "payroll_parameter_sets",
                type: "numeric(6,5)",
                precision: 6,
                scale: 5,
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "irg_special_regime",
                schema: "hr",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "irg_base_rounding_step",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_exemption_threshold",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_smoothing_deduction",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_smoothing_multiplier",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_smoothing_upper_bound",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_special_smoothing_deduction",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_special_smoothing_multiplier",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_special_smoothing_upper_bound",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_tax_abatement_maximum",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_tax_abatement_minimum",
                schema: "hr",
                table: "payroll_parameter_sets");

            migrationBuilder.DropColumn(
                name: "irg_tax_abatement_rate",
                schema: "hr",
                table: "payroll_parameter_sets");
        }
    }
}
