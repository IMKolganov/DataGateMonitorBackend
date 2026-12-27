using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DataGateMonitor.DataBase.Migrations
{
    /// <inheritdoc />
    public partial class IssuedFilesOwnerAndRecommendedBypassApps : Migration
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

            migrationBuilder.CreateTable(
                name: "RecommendedBypassApps",
                schema: "xgb_dashopnvpn",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PackageName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    CreateDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    LastUpdate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecommendedBypassApps", x => x.Id);
                });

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

            migrationBuilder.CreateIndex(
                name: "IX_RecommendedBypassApps_PackageName",
                schema: "xgb_dashopnvpn",
                table: "RecommendedBypassApps",
                column: "PackageName",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecommendedBypassApps",
                schema: "xgb_dashopnvpn");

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
