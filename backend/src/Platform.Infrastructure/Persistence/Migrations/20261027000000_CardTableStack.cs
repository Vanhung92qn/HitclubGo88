using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The card tables' second money model, the table stack (mua chip vào bàn: Liêng first) — the money model of a card game
    /// and of its rounds, a seat's chips after a settlement, the deal's intent, the buy-ins' answers, two transaction kinds,
    /// and the statistics and compaction kept to the hold-per-round model. The SQL lives in
    /// Persistence/Sql/V050_card_table_stack.sql (docs/THIET-KE-VI-BAN.md).
    /// </summary>
    public partial class CardTableStack : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V050_card_table_stack.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
