using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cò Quay Nga 611's admin page (the lead's ticket 24 of 2026-12-27; contract §8): the two SECURITY DEFINER windows the chỉnh cầu
    /// page reads and asks through — game.russianroulette_admin_table, owned by admin_board_reader and blind to the round's draw and key,
    /// and game.admin_ask_russianroulette_jackpot, owned by jackpot_asker, which asks a pop on a chamber 1..6. The SQL lives in
    /// Persistence/Sql/V932_russianroulette_admin.sql.
    /// </summary>
    public partial class RussianRouletteAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V932_russianroulette_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
