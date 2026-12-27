using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Đào Vàng 607's virtual people: a new bot settings version on the standing one, giving game 607 its standing guests (the
    /// names of its "who is playing" list), its audience (the count beside them) and its ranking's racers
    /// (docs/cong/go88/HOP-DONG-DAO-VANG.md §9). Display only: no wallet, no session row, no ledger entry. The SQL lives in
    /// Persistence/Sql/V881_daovang_bot_settings.sql.
    /// </summary>
    public partial class DaoVangBotSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V881_daovang_bot_settings.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Bot settings migrations are forward-only: a version is never changed nor removed.");
        }
    }
}
