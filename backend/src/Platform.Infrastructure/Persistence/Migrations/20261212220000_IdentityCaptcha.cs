using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The image captcha of the gen-B portals (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7): identity.captcha, one row per token, on every
    /// database. The SQL lives in Persistence/Sql/V575_identity_captcha.sql.
    /// </summary>
    public partial class IdentityCaptcha : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V575_identity_captcha.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Identity migrations are forward-only.");
        }
    }
}
