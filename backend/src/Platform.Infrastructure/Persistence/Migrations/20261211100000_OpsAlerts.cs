using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// B1 of the operations upgrade: the operations bot (report.ops_bot, its token and healthchecks.io's ping URL sealed), the alerts the
    /// worker tells on Telegram (report.ops_alert) and the messages it sent (report.ops_alert_message), ops_alert_admin's functions for the
    /// admin's page, and the runtime role's reads of what the pages judge. The SQL lives in Persistence/Sql/V556_ops_alerts.sql.
    /// </summary>
    public partial class OpsAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V556_ops_alerts.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
