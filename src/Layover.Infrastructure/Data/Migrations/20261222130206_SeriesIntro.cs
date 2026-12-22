using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Layover.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeriesIntro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "IntroEndMs",
                table: "Series",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "IntroStartMs",
                table: "Series",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IntroEndMs",
                table: "Series");

            migrationBuilder.DropColumn(
                name: "IntroStartMs",
                table: "Series");
        }
    }
}
