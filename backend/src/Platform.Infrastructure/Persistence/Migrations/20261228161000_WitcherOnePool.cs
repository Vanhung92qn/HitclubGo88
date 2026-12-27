using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The Witcher (620): one jackpot pool for every bet level, and the sessions say which pool they played for (chat 35,
    /// 2026-12-27). The SQL lives in Persistence/Sql/V961_witcher_one_pool.sql.
    /// </summary>
    public partial class WitcherOnePool : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V961_witcher_one_pool.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
