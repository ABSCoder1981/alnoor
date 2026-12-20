using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ALNoor.Api.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTeacherCalls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CallerStudentId",
                table: "Classes",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TeacherCalls",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherCalls", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeacherCalls_Classes_ClassId",
                        column: x => x.ClassId,
                        principalTable: "Classes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TeacherCalls_Users_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Classes_CallerStudentId",
                table: "Classes",
                column: "CallerStudentId");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherCalls_ClassId_CreatedAt",
                table: "TeacherCalls",
                columns: new[] { "ClassId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherCalls_StudentId",
                table: "TeacherCalls",
                column: "StudentId");

            migrationBuilder.AddForeignKey(
                name: "FK_Classes_Users_CallerStudentId",
                table: "Classes",
                column: "CallerStudentId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Classes_Users_CallerStudentId",
                table: "Classes");

            migrationBuilder.DropTable(
                name: "TeacherCalls");

            migrationBuilder.DropIndex(
                name: "IX_Classes_CallerStudentId",
                table: "Classes");

            migrationBuilder.DropColumn(
                name: "CallerStudentId",
                table: "Classes");
        }
    }
}
