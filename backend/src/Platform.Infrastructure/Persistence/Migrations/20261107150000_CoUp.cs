using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Cờ Úp (gid 402, cc30 "7993"; docs/THIET-KE-CO-UP.md section 6): its tables, seats, auto-ready settings, rounds with the secret
    /// arrangement of their face-down pieces, moves, the escrow kind 71, its lease and its switch (closed) — new tables and rows only.
    /// The SQL lives in Persistence/Sql/V330_coup.sql.
    /// </summary>
    public partial class CoUp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V330_coup.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
