using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hải Thần's (2400) room 4, "Đón Lộc Thần Tiền" (step P4b), deployed before V606: a jackpot by its pot (game.banca_jackpot.pot_kind: 0
    /// a room's one, 79 and 39 the gods' of 2400's room 4, with their ceiling full_at), the pot on the boards, the orders and the pops, a
    /// pop's causes 4 and 5, game.banca_award kind 5 NOT VALID — V606 validates it —, 2400's room 4 and its two jackpots, the admin's
    /// functions by pot. The SQL lives in Persistence/Sql/V605_banca_gods.sql.
    /// </summary>
    public partial class BanCaGods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V605_banca_gods.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
