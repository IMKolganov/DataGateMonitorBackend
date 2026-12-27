using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataGateMonitor.DataBase.Migrations
{
    /// <inheritdoc />
    public partial class AddVpnServerVisibilityAndStatisticsExclusion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsAdminOnly",
                schema: "xgb_dashopnvpn",
                table: "VpnServers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsExcludedFromStatistics",
                schema: "xgb_dashopnvpn",
                table: "VpnServers",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsAdminOnly",
                schema: "xgb_dashopnvpn",
                table: "VpnServers");

            migrationBuilder.DropColumn(
                name: "IsExcludedFromStatistics",
                schema: "xgb_dashopnvpn",
                table: "VpnServers");
        }
    }
}
