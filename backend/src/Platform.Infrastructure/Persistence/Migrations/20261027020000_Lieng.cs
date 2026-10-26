using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Liêng (gid 5), a card game of the table stack: its switch, closed, and its row among the card games under money model
    /// 2. The SQL lives in Persistence/Sql/V060_lieng.sql (docs/THIET-KE-LIENG.md).
    /// </summary>
    public partial class Lieng : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V060_lieng.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
