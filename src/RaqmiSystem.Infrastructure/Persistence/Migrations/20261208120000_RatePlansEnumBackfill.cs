using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaqmiSystem.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Reprise corrective des plans tarifaires anterieurs a la passe PMS.
    ///
    /// La migration <c>20260901130154_WavePmsFrontOffice</c> a ajoute a <c>tariffs.rate_plans</c>
    /// trois colonnes obligatoires - <c>board</c>, <c>required_guarantee</c> (enums stockes en
    /// texte) et <c>currency_code</c> - avec la valeur par defaut <c>''</c>, et sa reprise de donnees
    /// ne traitait que les reservations et les folios. Sur une base peuplee, chaque plan existant
    /// a donc recu des chaines vides : EF ne sait pas relire <c>''</c> en <c>BoardType</c> ni en
    /// <c>GuaranteeKind</c>, et toute lecture de ces plans echoue. La meme migration a pose
    /// <c>is_refundable = false</c> sur ces plans, les declarant non remboursables sans que
    /// personne l'ait decide.
    ///
    /// Cette migration remet ces lignes sur les valeurs par defaut de l'entite <c>RatePlan</c> :
    /// pension <c>RoomOnly</c>, garantie <c>None</c>, devise <c>DZD</c>, remboursable. Elle ne
    /// touche que les lignes encore vides : un plan renseigne depuis (par l'application, qui ecrit
    /// toujours une valeur valide) n'est pas modifie, et la migration est rejouable.
    ///
    /// Migration de DONNEES seulement : le modele EF ne change pas, le snapshot non plus (le
    /// Designer reproduit le modele de la migration precedente, comme le ferait
    /// <c>dotnet ef migrations add</c> sur un modele inchange).
    /// </summary>
    public partial class RatePlansEnumBackfill : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Remboursable, AVANT que board et required_guarantee ne soient renseignes : ces deux
            //    chaines vides sont la seule trace qu'un plan date d'avant la passe PMS, donc qu'il
            //    n'a jamais pu etre declare non remboursable. Un plan edite depuis porte une pension
            //    et une garantie reelles et garde la valeur choisie.
            migrationBuilder.Sql(
                "UPDATE tariffs.rate_plans SET is_refundable = TRUE "
                + "WHERE board = '' AND required_guarantee = '';");

            // 2. Pension : chambre seule, la valeur par defaut de l'entite. Aucune pension n'etait
            //    vendue par plan avant la passe PMS ; en declarer une ferait poster par le night
            //    audit des lignes de restauration que personne n'a vendues.
            migrationBuilder.Sql(
                "UPDATE tariffs.rate_plans SET board = 'RoomOnly' WHERE board = '';");

            // 3. Garantie exigee : aucune, comme les reservations reprises par WavePmsFrontOffice.
            migrationBuilder.Sql(
                "UPDATE tariffs.rate_plans SET required_guarantee = 'None' WHERE required_guarantee = '';");

            // 4. Devise : celle de l'etablissement, valeur par defaut de l'entite.
            migrationBuilder.Sql(
                "UPDATE tariffs.rate_plans SET currency_code = 'DZD' WHERE currency_code = '';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rien a defaire : remettre des chaines vides reintroduirait des lignes illisibles, et
            // les lignes reprises ne se distinguent plus de celles renseignees a la main.
        }
    }
}
