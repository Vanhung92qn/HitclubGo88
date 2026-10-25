using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Removes the 'marketing' player label (code 4): the owner retired the name, not a feature — a privileged account
    /// (best card deals, exempt from the set-result block) is a TEST account (label 6). A guarded DELETE from the
    /// identity.player_label lookup plus a CREATE OR REPLACE of the admin board read (game.taixiu_admin_table) dropping
    /// its marketing branch. The SQL lives in Persistence/Sql/V042_drop_marketing_label.sql.
    /// </summary>
    public partial class DropMarketingLabel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V042_drop_marketing_label.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
