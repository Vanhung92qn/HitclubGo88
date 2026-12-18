using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The generation-B quests with a reward (ticket C, C3b, 2026-12-18): the catalog of eight, the rounds counted, the reads' marks, the
    /// rewards paid and the promotion budget's moves — new tables in lobby, their triggers and grants. The SQL lives in
    /// Persistence/Sql/V775_quests.sql.
    /// </summary>
    public partial class Quests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V775_quests.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
