using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A bot never pops a mini slot's jackpot (docs/THIET-KE-MINI-SLOT.md section 12): the operator's order is for players only.
    /// The SQL lives in Persistence/Sql/V175_minislot_bots_never_pop.sql.
    /// </summary>
    public partial class MiniSlotBotsNeverPop : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V175_minislot_bots_never_pop.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
