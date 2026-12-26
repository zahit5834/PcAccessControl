using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcAccessControl.Backend.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRefreshTokenGraceWindow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PreviousRefreshTokenGraceUntilUtc",
                table: "AdminUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviousRefreshTokenHash",
                table: "AdminUsers",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PreviousRefreshTokenGraceUntilUtc",
                table: "AdminUsers");

            migrationBuilder.DropColumn(
                name: "PreviousRefreshTokenHash",
                table: "AdminUsers");
        }
    }
}
