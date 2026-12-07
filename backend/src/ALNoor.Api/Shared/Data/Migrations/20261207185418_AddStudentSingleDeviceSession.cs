using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ALNoor.Api.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStudentSingleDeviceSession : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ActiveSessionFamilyId",
                table: "Users",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActiveSessionFamilyId",
                table: "Users");
        }
    }
}
