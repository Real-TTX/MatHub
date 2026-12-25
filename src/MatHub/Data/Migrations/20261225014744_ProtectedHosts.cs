using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatHub.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProtectedHosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SecondFactor",
                table: "Job",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HoldsProtected",
                table: "Client",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "VirtualHost",
                table: "Client",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SecondFactor",
                table: "Job");

            migrationBuilder.DropColumn(
                name: "HoldsProtected",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "VirtualHost",
                table: "Client");
        }
    }
}
