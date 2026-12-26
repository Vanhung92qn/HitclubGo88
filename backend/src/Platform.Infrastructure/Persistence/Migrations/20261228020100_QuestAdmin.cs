using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The quests at the admin panel (ticket 06 item 2): quest_writer's writes over V775's catalog, admin_board_reader's reads of it and of
    /// who has been paid, and one index for that page. The SQL lives in Persistence/Sql/V841_quest_admin.sql.
    /// </summary>
    public partial class QuestAdmin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V841_quest_admin.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
