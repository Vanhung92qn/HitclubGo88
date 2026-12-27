using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Sắc Xuân Chợ Tết (622), the Ktek slot ktek_slot_9906 of this line (chat 38, 2026-12-28). The SQL lives in
    /// Persistence/Sql/V1015_sacxuanchotet.sql.
    /// </summary>
    public partial class SacXuanChoTet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1015_sacxuanchotet.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
