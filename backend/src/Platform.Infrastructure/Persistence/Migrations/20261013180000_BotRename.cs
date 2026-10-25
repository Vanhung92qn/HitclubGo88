using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bot names (P7, 2026-10-13): a NOLOGIN role of its own and the SECURITY DEFINER function <c>identity.rename_bot</c> it
    /// owns — the runtime role may execute it, and it renames a bot (kind 2) and never a person. The SQL lives in
    /// Persistence/Sql/V017_bot_rename.sql.
    /// </summary>
    public partial class BotRename : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V017_bot_rename.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Migrations are forward-only.");
        }
    }
}
