using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReportChecker.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class LlmCostStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "CostLimitMicroRub",
                table: "SubscriptionPlans",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CostMicroRub",
                table: "LlmUsages",
                type: "bigint",
                nullable: true);

            // Перенос без потери данных: старая единица = 0,0001 ₽ = 100 микрорублей.
            // CAST в bigint обязателен: integer * 100 может переполниться ещё до записи.
            // Умножение целочисленное и переносимое между PostgreSQL и SQLite.
            migrationBuilder.Sql("""
                UPDATE "LlmUsages"
                   SET "CostMicroRub" = CAST("TotalTokens" AS bigint) * 100
                 WHERE "CostMicroRub" IS NULL;

                UPDATE "SubscriptionPlans"
                   SET "CostLimitMicroRub" = CAST("TokensLimit" AS bigint) * 100
                 WHERE "CostLimitMicroRub" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CostLimitMicroRub",
                table: "SubscriptionPlans");

            migrationBuilder.DropColumn(
                name: "CostMicroRub",
                table: "LlmUsages");
        }
    }
}
