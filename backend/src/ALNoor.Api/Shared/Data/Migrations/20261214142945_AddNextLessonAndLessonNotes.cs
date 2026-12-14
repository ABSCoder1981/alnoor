using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ALNoor.Api.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddNextLessonAndLessonNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NextLesson",
                table: "Classes",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LessonNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                    Surah = table.Column<short>(type: "smallint", nullable: false),
                    AyahFrom = table.Column<short>(type: "smallint", nullable: true),
                    AyahTo = table.Column<short>(type: "smallint", nullable: true),
                    Remarks = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonNotes", x => x.Id);
                    table.CheckConstraint("CK_LessonNotes_Ayah", "(\"AyahFrom\" IS NULL AND \"AyahTo\" IS NULL) OR (\"AyahFrom\" BETWEEN 1 AND 286 AND (\"AyahTo\" IS NULL OR \"AyahTo\" BETWEEN \"AyahFrom\" AND 286))");
                    table.CheckConstraint("CK_LessonNotes_Surah", "\"Surah\" BETWEEN 1 AND 114");
                    table.ForeignKey(
                        name: "FK_LessonNotes_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LessonNotes_Users_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LessonNotes_Users_TeacherId",
                        column: x => x.TeacherId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LessonNotes_StudentId_CreatedAt",
                table: "LessonNotes",
                columns: new[] { "StudentId", "CreatedAt" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_LessonNotes_TeacherId",
                table: "LessonNotes",
                column: "TeacherId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonNotes_TenantId",
                table: "LessonNotes",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LessonNotes");

            migrationBuilder.DropColumn(
                name: "NextLesson",
                table: "Classes");
        }
    }
}
