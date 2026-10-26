using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Mậu Binh (gid 4): its switch, inserted closed, and its row of game.card_game — two inserts, no lock a running round
    /// holds. The SQL lives in Persistence/Sql/V080_maubinh.sql (docs/THIET-KE-MAU-BINH.md §5).
    /// </summary>
    public partial class MauBinh : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V080_maubinh.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
