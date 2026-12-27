using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The colour kind of the image captcha: an answer may be two or three symbols, not four alone (chat 03, package 3a, 2026-12-27).
    /// The SQL lives in Persistence/Sql/V822_captcha_colour_answer.sql.
    /// </summary>
    public partial class CaptchaColourAnswer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V822_captcha_colour_answer.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
