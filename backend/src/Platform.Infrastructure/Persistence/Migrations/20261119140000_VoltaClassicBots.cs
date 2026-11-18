using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Volta 313's bots (docs/THIET-KE-VOLTA.md §B.5.9; docs/THIET-KE-QUAN-LY-BOT.md §16.1): a new bot settings version on the newest, every game
    /// of it copied and game 313's row added — its standing guests, racers, chat and top. The SQL lives in Persistence/Sql/V458_volta_classic_bots.sql.
    /// </summary>
    public partial class VoltaClassicBots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V458_volta_classic_bots.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Live migrations are forward-only.");
        }
    }
}
