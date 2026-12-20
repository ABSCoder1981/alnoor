using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ALNoor.Api.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddClassHelperAndReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "HelperStudentId",
                table: "Classes",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SessionReminders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    RungByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SessionReminders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SessionReminders_ClassSessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "ClassSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SessionReminders_Users_RungByUserId",
                        column: x => x.RungByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SessionReminders_Users_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Classes_HelperStudentId",
                table: "Classes",
                column: "HelperStudentId");

            migrationBuilder.CreateIndex(
                name: "IX_SessionReminders_RungByUserId",
                table: "SessionReminders",
                column: "RungByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SessionReminders_SessionId_StudentId",
                table: "SessionReminders",
                columns: new[] { "SessionId", "StudentId" });

            migrationBuilder.CreateIndex(
                name: "IX_SessionReminders_StudentId",
                table: "SessionReminders",
                column: "StudentId");

            migrationBuilder.AddForeignKey(
                name: "FK_Classes_Users_HelperStudentId",
                table: "Classes",
                column: "HelperStudentId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Classes_Users_HelperStudentId",
                table: "Classes");

            migrationBuilder.DropTable(
                name: "SessionReminders");

            migrationBuilder.DropIndex(
                name: "IX_Classes_HelperStudentId",
                table: "Classes");

            migrationBuilder.DropColumn(
                name: "HelperStudentId",
                table: "Classes");
        }
    }
}
