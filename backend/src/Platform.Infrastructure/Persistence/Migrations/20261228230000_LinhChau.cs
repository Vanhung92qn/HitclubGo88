using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Linh Châu Ất Tỵ (623), a variant-B Ktek slot of this line (chat 39, 2026-12-28). The SQL lives in
    /// Persistence/Sql/V1020_linhchau.sql.
    /// </summary>
    public partial class LinhChau : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1020_linhchau.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
