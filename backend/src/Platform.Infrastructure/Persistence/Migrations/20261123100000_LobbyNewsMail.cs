using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The lobby's news and mail from the admin panel (P8, phase 1): the NOLOGIN role news_mail_writer that owns the admin's
    /// writes, the orders and news schedules the admin creates, the delivery and fire markers that make a fan-out send and a
    /// scheduled publish exactly-once, the page's reads, and the worker's grants. The SQL lives in
    /// Persistence/Sql/V480_news_mail.sql.
    /// </summary>
    public partial class LobbyNewsMail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V480_news_mail.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
