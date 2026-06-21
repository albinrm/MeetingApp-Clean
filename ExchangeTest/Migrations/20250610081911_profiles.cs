using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExchangeTest.Migrations
{
    /// <inheritdoc />
    public partial class profiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Profiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                    FirstName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Profiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ManagerSubordinates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ManagerId = table.Column<int>(type: "INTEGER", nullable: false),
                    SubordinateId = table.Column<int>(type: "INTEGER", nullable: false),
                    MeetingIntervalDays = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 30)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManagerSubordinates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ManagerSubordinates_Profiles_ManagerId",
                        column: x => x.ManagerId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ManagerSubordinates_Profiles_SubordinateId",
                        column: x => x.SubordinateId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ManagerSubordinates_ManagerId_SubordinateId",
                table: "ManagerSubordinates",
                columns: new[] { "ManagerId", "SubordinateId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ManagerSubordinates_SubordinateId",
                table: "ManagerSubordinates",
                column: "SubordinateId");

            migrationBuilder.CreateIndex(
                name: "IX_Profiles_Email",
                table: "Profiles",
                column: "Email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ManagerSubordinates");

            migrationBuilder.DropTable(
                name: "Profiles");
        }
    }
}
