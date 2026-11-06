using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Chắn's lobby, tables, seats, rounds and moves, escrow kind 70, its lease and its switch (closed): new tables and reference rows,
    /// no lock a running round holds. The SQL lives in Persistence/Sql/V320_chan.sql (docs/THIET-KE-CHAN.md section 6).
    /// </summary>
    public partial class Chan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V320_chan.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
