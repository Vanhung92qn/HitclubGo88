using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The per-game admin "auto thua" toggle: a new table game.result_control the game host reads inside a round's close
    /// transaction to force the least-money result while sign-up is closed, and the admin host upserts. Grant-only beyond
    /// the new table; no existing table or lock the running game needs is touched. The SQL lives in
    /// Persistence/Sql/V044_result_control.sql (docs/THIET-KE-ADMIN-CAN-THIEP.md).
    /// </summary>
    public partial class ResultControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V044_result_control.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
