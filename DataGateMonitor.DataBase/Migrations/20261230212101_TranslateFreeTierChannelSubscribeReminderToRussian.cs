using DataGateMonitor.Models.EmailTemplates;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataGateMonitor.DataBase.Migrations
{
    /// <inheritdoc />
    public partial class TranslateFreeTierChannelSubscribeReminderToRussian : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var subject = ToDollarQuoted(TransactionalEmailHtml.DefaultFreeTierChannelSubscribeReminderSubject);
            var body = ToDollarQuoted(TransactionalEmailHtml.BuildFreeTierChannelSubscribeReminderWithPlaceholders());

            migrationBuilder.Sql(
                $"""
                UPDATE xgb_dashopnvpn."EmailBroadcastTemplates"
                SET "Subject" = {subject},
                    "BodyHtml" = {body},
                    "LastUpdate" = NOW()
                WHERE "Name" = 'system.free_tier_channel_subscribe_reminder';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data-only change: the previous English text is not restored.
        }

        private static string ToDollarQuoted(string value)
        {
            const string tag = "mightml";
            var safe = value.Replace("$" + tag + "$", "$ " + tag + " $", StringComparison.Ordinal);
            return "$" + tag + "$" + safe + "$" + tag + "$";
        }
    }
}
