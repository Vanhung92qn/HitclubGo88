using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Data retention (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1, §12 step 9): the Tài Xỉu chat after 7 days, the Dealers' rounds and the
    /// result-page reads after 30, deleted by SECURITY DEFINER functions of a NOLOGIN role; report.retention_run. The SQL lives in
    /// Persistence/Sql/V504_data_retention.sql.
    /// </summary>
    public partial class DataRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V504_data_retention.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
