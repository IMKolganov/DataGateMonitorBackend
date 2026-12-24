using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataGateMonitor.DataBase.Migrations
{
    /// <inheritdoc />
    public partial class AddXrayNodeConfigToVpnServer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "XrayNodeConfigJson",
                schema: "xgb_dashopnvpn",
                table: "VpnServers",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "XrayNodeConfigUpdatedAt",
                schema: "xgb_dashopnvpn",
                table: "VpnServers",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "XrayNodeConfigJson",
                schema: "xgb_dashopnvpn",
                table: "VpnServers");

            migrationBuilder.DropColumn(
                name: "XrayNodeConfigUpdatedAt",
                schema: "xgb_dashopnvpn",
                table: "VpnServers");
        }
    }
}
