using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tài Xỉu MD5 (2100) step M5: a round's commitment row is updated only while its round is open, by any role (V009's
    /// statement guard, GAM03), and its round, game, session, dice, key, md5 and caps never change (a row guard, GAM04). Assert-only
    /// triggers; no row read or written. The SQL lives in Persistence/Sql/V603_taixiu_md5_book_lock.sql.
    /// </summary>
    public partial class TaiXiuMd5BookLock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V603_taixiu_md5_book_lock.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
