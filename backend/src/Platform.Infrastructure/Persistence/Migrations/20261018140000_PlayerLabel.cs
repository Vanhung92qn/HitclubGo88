using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The P8 admin panel's player labels (Phase 2): the identity.player_label closed list and a nullable
    /// identity.player.label column, plus the admin role's grants to read players and balances and set the label. The SQL
    /// lives in Persistence/Sql/V034_player_label.sql (V031-V033 are reserved by other branches).
    /// </summary>
    public partial class PlayerLabel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V034_player_label.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
