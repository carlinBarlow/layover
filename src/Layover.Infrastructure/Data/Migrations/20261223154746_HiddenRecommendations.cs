using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Layover.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class HiddenRecommendations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HiddenRecommendations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    TmdbId = table.Column<int>(type: "INTEGER", nullable: false),
                    HiddenUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HiddenRecommendations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HiddenRecommendations_Kind_TmdbId",
                table: "HiddenRecommendations",
                columns: new[] { "Kind", "TmdbId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HiddenRecommendations");
        }
    }
}
