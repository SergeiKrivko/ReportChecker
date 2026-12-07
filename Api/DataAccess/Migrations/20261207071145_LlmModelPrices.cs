using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReportChecker.DataAccess.Migrations
{
    /// <summary>
    /// Фаза 3: цены моделей в рублях за 1M токенов вместо производных «коэффициентов».
    /// <para>
    /// Миграция расширяющая: колонки добавляются как nullable и заполняются из исторического
    /// коэффициента (<c>цена_за_1M = коэффициент * 100</c>, курс той же единицы 0,0001 ₽).
    /// Устаревшие колонки <c>InputCoefficient</c>/<c>OutputCoefficient</c> пока остаются:
    /// новый код пишет их для совместимости с образом API до фазы 3 (откат контейнера),
    /// удаление — отдельной миграцией после «отлёжки».
    /// </para>
    /// </summary>
    public partial class LlmModelPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "InputPriceRubPerMillion",
                table: "LlmModels",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OutputPriceRubPerMillion",
                table: "LlmModels",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);

            // Перенос без потери смысла: коэффициент был ценой за 1M, делённой на 100.
            // CAST в numeric(18,6) отбрасывает двоичный «шум» double после умножения.
            migrationBuilder.Sql("""
                UPDATE "LlmModels"
                   SET "InputPriceRubPerMillion" = CAST("InputCoefficient" * 100 AS numeric(18,6))
                 WHERE "InputPriceRubPerMillion" IS NULL;

                UPDATE "LlmModels"
                   SET "OutputPriceRubPerMillion" = CAST("OutputCoefficient" * 100 AS numeric(18,6))
                 WHERE "OutputPriceRubPerMillion" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Исторические коэффициенты не трогаем — старый образ API продолжит работать
            // без этой миграции (dual-write поддерживал их актуальными).
            migrationBuilder.DropColumn(
                name: "InputPriceRubPerMillion",
                table: "LlmModels");

            migrationBuilder.DropColumn(
                name: "OutputPriceRubPerMillion",
                table: "LlmModels");
        }
    }
}
