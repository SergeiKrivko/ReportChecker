namespace ReportChecker.Api.Dtos;

public class LlmUsageIntervalDto
{
    public required DateTime StartTime { get; init; }
    public required DateTime EndTime { get; init; }

    /// <summary>Стоимость в рублях.</summary>
    public decimal TotalCost { get; init; }

    /// <summary>Устаревшее поле: те же деньги в единицах 0,0001 ₽. Оставлено для старых клиентов.</summary>
    public int TotalTokens { get; init; }

    /// <summary>Сумма входных токенов.</summary>
    public int InputTokens { get; init; }

    /// <summary>Сумма выходных токенов.</summary>
    public int OutputTokens { get; init; }

    public required int TotalRequests { get; init; }
}
