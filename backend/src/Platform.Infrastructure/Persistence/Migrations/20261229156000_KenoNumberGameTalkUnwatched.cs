using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The guests of Keno 2415 and Number Game 609 talk with nobody in the room too, as every other game's (docs/THIET-KE-QUAN-LY-BOT.md §7.2;
    /// the owner, 2026-12-29): a new bot settings version. The SQL lives in Persistence/Sql/V1128_keno_number_game_talk_unwatched.sql.
    /// </summary>
    public partial class KenoNumberGameTalkUnwatched : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1128_keno_number_game_talk_unwatched.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
