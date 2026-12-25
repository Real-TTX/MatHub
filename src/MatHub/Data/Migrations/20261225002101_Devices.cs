using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatHub.Data.Migrations
{
    /// <inheritdoc />
    public partial class Devices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GateKeyProtected",
                table: "SystemSetting",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GateUrl",
                table: "SystemSetting",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Start",
                table: "Job",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Capabilities",
                table: "Client",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Containers",
                table: "Client",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "HasDocker",
                table: "Client",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HasHyperV",
                table: "Client",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsSessionHost",
                table: "Client",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "Client",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "LoadCpu",
                table: "Client",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LoadMemory",
                table: "Client",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Networks",
                table: "Client",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Protected",
                table: "Client",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SessionCount",
                table: "Client",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Sessions",
                table: "Client",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StoppedServices",
                table: "Client",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "VirtualMachines",
                table: "Client",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // what is known already: a Windows Server is a server (the agent says the rest with its next inventory)
            migrationBuilder.Sql("""UPDATE "Client" SET "Kind" = 2 WHERE "OperatingSystem" ILIKE '%Windows Server%';""");
            migrationBuilder.Sql("""UPDATE "Client" SET "InventoryRequested" = true WHERE "Status" = 2;""");

            // the new permissions for the roles that could do the same before: restart (manage clients) and everything as SYSTEM (live). Nobody gets the protected devices.
            migrationBuilder.Sql("""UPDATE "AccessRole" SET "Permissions" = "Permissions" || ',devices-power' WHERE ',' || "Permissions" || ',' LIKE '%,clients-manage,%' AND ',' || "Permissions" || ',' NOT LIKE '%,devices-power,%';""");
            migrationBuilder.Sql("""UPDATE "AccessRole" SET "Permissions" = "Permissions" || ',devices-connect,devices-sessions,devices-roles,devices-docker,devices-hyperv' WHERE ',' || "Permissions" || ',' LIKE '%,clients-remote,%' AND ',' || "Permissions" || ',' NOT LIKE '%,devices-connect,%';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GateKeyProtected",
                table: "SystemSetting");

            migrationBuilder.DropColumn(
                name: "GateUrl",
                table: "SystemSetting");

            migrationBuilder.DropColumn(
                name: "Start",
                table: "Job");

            migrationBuilder.DropColumn(
                name: "Capabilities",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "Containers",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "HasDocker",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "HasHyperV",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "IsSessionHost",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "LoadCpu",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "LoadMemory",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "Networks",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "Protected",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "SessionCount",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "Sessions",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "StoppedServices",
                table: "Client");

            migrationBuilder.DropColumn(
                name: "VirtualMachines",
                table: "Client");
        }
    }
}
