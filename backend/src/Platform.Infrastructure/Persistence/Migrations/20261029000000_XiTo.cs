using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Xì Tố (gid 7), a card game of the table stack: its switch, closed, and its row among the card games under money model
    /// 2. The SQL lives in Persistence/Sql/V110_xito.sql (docs/THIET-KE-XI-TO.md).
    /// </summary>
    public partial class XiTo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V110_xito.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
