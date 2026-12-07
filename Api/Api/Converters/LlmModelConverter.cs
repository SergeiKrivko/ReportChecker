using ReportChecker.Api.Dtos;
using ReportChecker.Models;

namespace ReportChecker.Api.Converters;

public static class LlmModelConverter
{
    /// <param name="model">Модель из БД.</param>
    /// <param name="price">
    /// Актуальная цена провайдера (если известна): пользовательские экраны показывают её.
    /// Админка запрашивает модели с <c>source=true</c> и видит цену, сохранённую в БД.
    /// </param>
    public static LlmModelDto ToDto(this LlmModel model, LLmModelPrice? price = null)
    {
        var inputPrice = price?.InputRubPerMillion ?? model.InputPriceRubPerMillion;
        var outputPrice = price?.OutputRubPerMillion ?? model.OutputPriceRubPerMillion;
        return new LlmModelDto
        {
            Id = model.Id,
            DisplayName = model.DisplayName,
            ModelKey = model.ModelKey,
            InputPriceRubPerMillion = inputPrice,
            OutputPriceRubPerMillion = outputPrice,
            // Устаревшие поля считаются из цены, чтобы не хранить вторую шкалу в API.
            InputCoefficient = Money.LegacyCoefficientFromPriceRubPerMillion(inputPrice),
            OutputCoefficient = Money.LegacyCoefficientFromPriceRubPerMillion(outputPrice),
            DefaultReasoningLevel = model.DefaultReasoningLevel,
            IsDefault = model.IsDefault,
            IsRecommended = model.IsRecommended,
            CreatedAt = model.CreatedAt,
            DeletedAt = model.DeletedAt,
        };
    }
}
