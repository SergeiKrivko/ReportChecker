using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReportChecker.DataAccess.Migrations
{
    /// <summary>
    /// Фаза 2 (сжатие): микрорубли становятся обязательными, исторические колонки
    /// <c>TotalTokens</c>/<c>TokensLimit</c> удаляются.
    /// <para>
    /// Внимание: после этой миграции откат образа API на версию до фазы 1 невозможен —
    /// старый код читает и пишет удалённые колонки. Перед выкатом нужен бэкап БД.
    /// </para>
    /// </summary>
    public partial class LlmCostContract : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Страховка: если между миграцией фазы 1 и этой строку успел записать ещё
            // работавший старый образ API, деньги лежат только в исторических единицах.
            // Добираем их, пока колонки-источники существуют, чтобы SET NOT NULL не упал.
            migrationBuilder.Sql("""
                UPDATE "LlmUsages"
                   SET "CostMicroRub" = CAST("TotalTokens" AS bigint) * 100
                 WHERE "CostMicroRub" IS NULL;

                UPDATE "SubscriptionPlans"
                   SET "CostLimitMicroRub" = CAST("TokensLimit" AS bigint) * 100
                 WHERE "CostLimitMicroRub" IS NULL;
                """);

            migrationBuilder.AlterColumn<long>(
                name: "CostLimitMicroRub",
                table: "SubscriptionPlans",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.AlterColumn<long>(
                name: "CostMicroRub",
                table: "LlmUsages",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);

            migrationBuilder.DropColumn(
                name: "TokensLimit",
                table: "SubscriptionPlans");

            migrationBuilder.DropColumn(
                name: "TotalTokens",
                table: "LlmUsages");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Обратного переноса «микрорубли → исторические единицы» без потерь не бывает:
            // удалённые суммы восстанавливаются только как CostMicroRub / 100. Значение
            // насыщается по int.MaxValue — ровно там, где старая колонка переполнилась бы.
            migrationBuilder.AlterColumn<long>(
                name: "CostLimitMicroRub",
                table: "SubscriptionPlans",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<int>(
                name: "TokensLimit",
                table: "SubscriptionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AlterColumn<long>(
                name: "CostMicroRub",
                table: "LlmUsages",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<int>(
                name: "TotalTokens",
                table: "LlmUsages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("""
                UPDATE "LlmUsages"
                   SET "TotalTokens" = CASE
                         WHEN "CostMicroRub" / 100 > 2147483647 THEN 2147483647
                         ELSE CAST("CostMicroRub" / 100 AS integer)
                       END;

                UPDATE "SubscriptionPlans"
                   SET "TokensLimit" = CASE
                         WHEN "CostLimitMicroRub" / 100 > 2147483647 THEN 2147483647
                         ELSE CAST("CostLimitMicroRub" / 100 AS integer)
                       END;
                """);
        }
    }
}
