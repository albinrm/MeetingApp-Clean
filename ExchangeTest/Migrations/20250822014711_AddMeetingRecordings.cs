using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExchangeTest.Migrations
{
    /// <inheritdoc />
    public partial class AddMeetingRecordings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Location",
                table: "CompletedMeetings",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.CreateTable(
                name: "MeetingRecordings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CompletedMeetingId = table.Column<int>(type: "INTEGER", nullable: false),
                    AudioBlobUrl = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MeetingRecordings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MeetingRecordings_CompletedMeetingId",
                table: "MeetingRecordings",
                column: "CompletedMeetingId");

            migrationBuilder.CreateIndex(
                name: "IX_MeetingRecordings_CreatedAt",
                table: "MeetingRecordings",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_MeetingRecordings_Status",
                table: "MeetingRecordings",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MeetingRecordings");

            migrationBuilder.AlterColumn<string>(
                name: "Location",
                table: "CompletedMeetings",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);
        }
    }
}
