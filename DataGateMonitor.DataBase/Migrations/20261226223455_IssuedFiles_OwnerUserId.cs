using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataGateMonitor.DataBase.Migrations
{
    /// <inheritdoc />
    public partial class IssuedFiles_OwnerUserId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OwnerUserId",
                schema: "xgb_dashopnvpn",
                table: "IssuedXrayClientLinks",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OwnerUserId",
                schema: "xgb_dashopnvpn",
                table: "IssuedOvpnFiles",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_IssuedXrayClientLinks_OwnerUserId",
                schema: "xgb_dashopnvpn",
                table: "IssuedXrayClientLinks",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_IssuedOvpnFiles_OwnerUserId",
                schema: "xgb_dashopnvpn",
                table: "IssuedOvpnFiles",
                column: "OwnerUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_IssuedXrayClientLinks_OwnerUserId",
                schema: "xgb_dashopnvpn",
                table: "IssuedXrayClientLinks");

            migrationBuilder.DropIndex(
                name: "IX_IssuedOvpnFiles_OwnerUserId",
                schema: "xgb_dashopnvpn",
                table: "IssuedOvpnFiles");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                schema: "xgb_dashopnvpn",
                table: "IssuedXrayClientLinks");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                schema: "xgb_dashopnvpn",
                table: "IssuedOvpnFiles");
        }
    }
}
