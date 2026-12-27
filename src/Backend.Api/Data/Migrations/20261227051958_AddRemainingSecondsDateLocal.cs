using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PcAccessControl.Backend.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRemainingSecondsDateLocal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RemainingSecondsDateLocal",
                table: "ManagedPcs",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RemainingSecondsDateLocal",
                table: "ManagedPcs");
        }
    }
}
