using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xì Tố's row among the card bots' settings, off. The SQL lives in Persistence/Sql/V121_xito_bots.sql
    /// (docs/THIET-KE-BOT-GAME-BAI.md §5.7).
    /// </summary>
    public partial class XiToBots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V121_xito_bots.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
