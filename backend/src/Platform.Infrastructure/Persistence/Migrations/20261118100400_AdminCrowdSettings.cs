using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The admin page sets Tai Xiu's crowd's peak bettors, hourly shape and big entries (result_setter's function, docs/THIET-KE-QUAN-LY-BOT.md section 8). The SQL lives in Persistence/Sql/V444_admin_crowd_settings.sql.
    /// </summary>
    public partial class AdminCrowdSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V444_admin_crowd_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
