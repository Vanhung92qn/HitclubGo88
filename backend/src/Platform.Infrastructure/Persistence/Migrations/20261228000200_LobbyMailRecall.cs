using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Taking back a mail the admin sent (ticket 01 of batch 4, work 4): the post order kind 4, the delivery marker's recalled_at, the
    /// admin's write of such an order, and the page's list with what a send came to. The SQL lives in
    /// Persistence/Sql/V832_lobby_mail_recall.sql.
    /// </summary>
    public partial class LobbyMailRecall : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V832_lobby_mail_recall.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
