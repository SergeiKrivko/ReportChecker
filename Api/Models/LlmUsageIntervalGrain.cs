namespace ReportChecker.Models;

/// <summary>Гранулярность столбцов статистики по времени.</summary>
public enum LlmUsageIntervalGrain
{
    /// <summary>Час — от 00 минут до 59 минут внутри одного часа.</summary>
    Hour,

    /// <summary>Календарный день — от 00:00 до 23:59 в часовом поясе пользователя.</summary>
    Day,

    /// <summary>Календарная неделя — с понедельника 00:00 по воскресенье 23:59.</summary>
    Week,
}
