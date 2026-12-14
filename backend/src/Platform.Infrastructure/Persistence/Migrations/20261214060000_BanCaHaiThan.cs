using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bắn Cá's rooms, jackpots and levers keyed by version (step B2a): game_id on the family's room, jackpot, order, pop, kept pop and
    /// switch tables, each row bound to its version by keys; Hải Thần's (2400) rows as copies of Thiềm Thừ's (400), its switch closed; the
    /// admin's functions pinned to 400; ledger.compact_rounds keeping a pop's version. The SQL lives in Persistence/Sql/V590_banca_versions.sql.
    /// </summary>
    public partial class BanCaHaiThan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V590_banca_versions.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
