using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The slow half of the house-paid leg, in a transaction of its own: the check V761 added NOT VALID is validated without
    /// stopping the round tables' writers. The SQL lives in Persistence/Sql/V762_card_round_house_paid_validate.sql.
    /// </summary>
    public partial class CardRoundHousePaidValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V762_card_round_house_paid_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
