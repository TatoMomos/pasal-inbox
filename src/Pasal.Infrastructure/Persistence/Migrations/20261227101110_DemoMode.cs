using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pasal.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DemoMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsSaved",
                table: "Suggestions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "VisitorId",
                table: "Conversations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AiUsage",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Calls = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiUsage", x => x.Day);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_VisitorId_LastMessageAt",
                table: "Conversations",
                columns: new[] { "VisitorId", "LastMessageAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiUsage");

            migrationBuilder.DropIndex(
                name: "IX_Conversations_VisitorId_LastMessageAt",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "IsSaved",
                table: "Suggestions");

            migrationBuilder.DropColumn(
                name: "VisitorId",
                table: "Conversations");
        }
    }
}
