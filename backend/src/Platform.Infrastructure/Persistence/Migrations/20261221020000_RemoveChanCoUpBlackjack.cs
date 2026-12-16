using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Chắn (408), Cờ Úp (402) and Blackjack (13) leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2B): their switches,
    /// the rows that point at them, and their lease rows; refused while one of them has a live round, a crowd pool or a house fund. The
    /// SQL lives in Persistence/Sql/V731_remove_chan_coup_blackjack.sql.
    /// </summary>
    public partial class RemoveChanCoUpBlackjack : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V731_remove_chan_coup_blackjack.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
