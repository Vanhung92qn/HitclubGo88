using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Keno's jackpots JP6 and JP8, model A version 2 (docs/THIET-KE-KENO.md section 4.15, the owner's choice I-1): two pools of the shared core, 4156
    /// and 4158; the admin's ask (owned by jackpot_asker); the guard of a pop; the balls and tickets the history shows; the admin board with the pools.
    /// The SQL lives in Persistence/Sql/V243_keno_jackpot.sql.
    /// </summary>
    public partial class KenoJackpot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V243_keno_jackpot.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: rounds hold money's history.");
        }
    }
}
