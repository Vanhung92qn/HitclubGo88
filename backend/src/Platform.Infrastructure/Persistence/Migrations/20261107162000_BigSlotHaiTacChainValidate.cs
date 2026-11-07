using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// V226's two CHECKs validated in a transaction of their own (SHARE UPDATE EXCLUSIVE: the slots' writes go on), as V059 is to V050.
    /// The SQL lives in Persistence/Sql/V227_haitac_chain_validate.sql.
    /// </summary>
    public partial class BigSlotHaiTacChainValidate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V227_haitac_chain_validate.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
