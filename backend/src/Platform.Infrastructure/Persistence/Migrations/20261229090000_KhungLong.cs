using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Khủng Long (633), a Ktek slot v3 of this line and the family's first version with no jackpot (chat 49, 2026-12-28).
    /// The SQL lives in Persistence/Sql/V1070_khunglong.sql.
    /// </summary>
    public partial class KhungLong : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1070_khunglong.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
