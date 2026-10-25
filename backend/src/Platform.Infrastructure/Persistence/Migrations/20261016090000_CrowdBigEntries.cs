using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu all virtual: the big entries' knobs in game.crowd_settings (off by default) and the big entry's mark on
    /// game.crowd_chunk (docs/THIET-KE-BOT-CHUNG.md §3.2). The SQL lives in Persistence/Sql/V026_crowd_big_entries.sql.
    /// </summary>
    public partial class CrowdBigEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V026_crowd_big_entries.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
