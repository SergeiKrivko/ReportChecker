using ReportChecker.Models;

namespace ReportChecker.Abstractions;

public interface ILlmModelRepository
{
    public Task<IReadOnlyList<LlmModel>> GetAllModelsAsync(CancellationToken ct = default);
    public Task<LlmModel?> GetModelByIdAsync(Guid id, CancellationToken ct = default);
    public Task<LlmModel> GetDefaultModelAsync(CancellationToken ct = default);

    public Task<Guid> CreateModelAsync(string displayName, string modelKey,
        decimal inputPriceRubPerMillion, decimal outputPriceRubPerMillion,
        LlmReasoningEffort defaultReasoningLevel = LlmReasoningEffort.Default, bool isRecommended = false,
        CancellationToken ct = default);
    public Task<bool> UpdateModelAsync(Guid modelId, string displayName, string modelKey,
        decimal inputPriceRubPerMillion, decimal outputPriceRubPerMillion,
        LlmReasoningEffort defaultReasoningLevel = LlmReasoningEffort.Default, bool isRecommended = false,
        CancellationToken ct = default);

    public Task<bool> DeleteModelAsync(Guid id, CancellationToken ct = default);
}
