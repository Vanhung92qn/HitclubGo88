using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// live-core-11 (the owner, 2026-11-18): the round mirror keeps a C5 Dealer round's lightning — the multipliers named once betting is
    /// locked — written once; a lightning table's result carries it ('&lt;result&gt;|&lt;lightning&gt;'); no bet is written on a round
    /// whose Dealer named it. The SQL lives in Persistence/Sql/V451_live_lightning.sql.
    /// </summary>
    public partial class LiveLightning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V451_live_lightning.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
