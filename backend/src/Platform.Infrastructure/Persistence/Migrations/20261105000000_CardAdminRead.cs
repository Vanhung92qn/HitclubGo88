using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin's own section for the card games: read-only columns of the card tables, their rounds with their records,
    /// their seats, the table servers, the reports and the buy-ins, to backoffice_app. The SQL lives in
    /// Persistence/Sql/V210_card_admin_read.sql (docs/THIET-KE-ADMIN-GAME-BAI.md).
    /// </summary>
    public partial class CardAdminRead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V210_card_admin_read.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
