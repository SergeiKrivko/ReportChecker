using ReportChecker.DataAccess.Entities;
using ReportChecker.Models;

namespace ReportChecker.DataAccess.Converters;

public static class LlmModelConverter
{
    public static LlmModel ToDomain(this LlmModelEntity entity, Guid defaultModelId = default)
    {
        return new LlmModel
        {
            Id = entity.Id,
            DisplayName = entity.DisplayName,
            ModelKey = entity.ModelKey,
            // Строки, записанные образом API до фазы 3, цену не содержат — восстанавливаем
            // её из устаревшего коэффициента, как это делала фаза 1 для денег.
            InputPriceRubPerMillion = entity.InputPriceRubPerMillion ??
                                      Money.PriceRubPerMillionFromLegacyCoefficient(entity.InputCoefficient),
            OutputPriceRubPerMillion = entity.OutputPriceRubPerMillion ??
                                       Money.PriceRubPerMillionFromLegacyCoefficient(entity.OutputCoefficient),
            DefaultReasoningLevel = entity.DefaultReasoningLevel,
            IsRecommended = entity.IsRecommended,
            CreatedAt = entity.CreatedAt,
            DeletedAt = entity.DeletedAt,
            IsDefault = entity.Id == defaultModelId,
        };
    }
}
