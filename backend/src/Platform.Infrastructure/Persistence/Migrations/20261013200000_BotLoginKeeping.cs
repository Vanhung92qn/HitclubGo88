using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bot logins (P7, 2026-10-13): a NOLOGIN role of its own and the SECURITY DEFINER function
    /// <c>identity.keep_bot_logins</c> it owns — the runtime role may execute it, and it keeps the logins of bots (kind 2),
    /// never a person's, in use and alive. The SQL lives in Persistence/Sql/V018_bot_logins.sql.
    /// </summary>
    public partial class BotLoginKeeping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V018_bot_logins.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Migrations are forward-only.");
        }
    }
}
