using ReportChecker.Models;

namespace ReportChecker.DataAccess.Extensions;

/// <summary>Один столбец статистики: календарный интервал и попавшие в него записи.</summary>
public sealed record CalendarInterval<TItem>(DateTime StartTime, DateTime EndTime, IReadOnlyList<TItem> Items);

/// <summary>
/// Группировка записей по календарным интервалам в часовом поясе пользователя:
/// час, день (00:00–23:59) и неделя (понедельник–воскресенье).
/// </summary>
public static class CalendarIntervals
{
    /// <summary>Столько столбцов отдаём максимум; более крупная гранулярность подбирается автоматически.</summary>
    private const int MaxBuckets = 2000;

    /// <summary>Разрешает гранулярность: явно запрошенную или автоматическую по длине промежутка.</summary>
    public static LlmUsageIntervalGrain ResolveGrain(DateTime timeFrom, DateTime timeTo,
        LlmUsageIntervalGrain? requested = null)
    {
        var span = ToUtc(timeTo) - ToUtc(timeFrom);
        LlmUsageIntervalGrain grain;
        if (requested is { } requestedGrain)
            grain = requestedGrain;
        else if (span <= TimeSpan.FromHours(48))
            grain = LlmUsageIntervalGrain.Hour;
        else if (span <= TimeSpan.FromDays(92))
            grain = LlmUsageIntervalGrain.Day;
        else
            grain = LlmUsageIntervalGrain.Week;

        // Защита от слишком мелкой гранулярности на длинном промежутке
        // (например, почасовка за год — это 8760 столбцов).
        while (grain != LlmUsageIntervalGrain.Week && BucketCount(span, grain) > MaxBuckets)
            grain = grain == LlmUsageIntervalGrain.Hour ? LlmUsageIntervalGrain.Day : LlmUsageIntervalGrain.Week;

        return grain;
    }

    /// <summary>Разрешает IANA-идентификатор пояса; неизвестный или пустой — UTC.</summary>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return TimeZoneInfo.Utc;

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
        catch (InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    public static IReadOnlyList<CalendarInterval<TItem>> GroupByCalendarIntervals<TItem>(
        this IEnumerable<TItem> source,
        Func<TItem, DateTime> timeSelector,
        DateTime timeFrom,
        DateTime timeTo,
        LlmUsageIntervalGrain grain,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(timeSelector);
        ArgumentNullException.ThrowIfNull(timeZone);

        var fromUtc = ToUtc(timeFrom);
        var toUtc = ToUtc(timeTo);
        if (toUtc <= fromUtc)
            return [];

        var starts = BuildBucketStarts(fromUtc, toUtc, grain, timeZone);
        if (starts.Count == 0)
            return [];

        var indexByStart = new Dictionary<DateTime, int>(starts.Count);
        for (var i = 0; i < starts.Count; i++)
            indexByStart[starts[i]] = i;

        var items = starts.Select(_ => new List<TItem>()).ToArray();
        foreach (var item in source)
        {
            var utc = ToUtc(timeSelector(item));
            if (utc < fromUtc || utc >= toUtc)
                continue;

            var local = TimeZoneInfo.ConvertTimeFromUtc(utc, timeZone);
            var bucketUtc = ToUtcBucketStart(FloorToGrain(local, grain), timeZone);

            if (indexByStart.TryGetValue(bucketUtc, out var index))
                items[index].Add(item);
        }

        return starts
            .Select((start, index) => new CalendarInterval<TItem>(
                start,
                index + 1 < starts.Count ? starts[index + 1] : NextUtc(start, grain),
                items[index]))
            .ToList();
    }

    private static List<DateTime> BuildBucketStarts(DateTime fromUtc, DateTime toUtc,
        LlmUsageIntervalGrain grain, TimeZoneInfo timeZone)
    {
        var cursor = FloorToGrain(TimeZoneInfo.ConvertTimeFromUtc(fromUtc, timeZone), grain);
        var starts = new List<DateTime>();

        while (true)
        {
            var startUtc = ToUtcBucketStart(cursor, timeZone);
            if (startUtc >= toUtc || starts.Count == MaxBuckets)
                break;

            starts.Add(startUtc);
            cursor = AddGrain(cursor, grain);
        }

        return starts;
    }

    /// <summary>
    /// Переводит локальное начало интервала в UTC. Если такого локального времени нет
    /// (переход на летнее время), берётся первое существующее мгновение после него.
    /// </summary>
    private static DateTime ToUtcBucketStart(DateTime local, TimeZoneInfo timeZone)
    {
        for (var offsetMinutes = 0; offsetMinutes <= 180; offsetMinutes++)
        {
            try
            {
                return TimeZoneInfo.ConvertTimeToUtc(local.AddMinutes(offsetMinutes), timeZone);
            }
            catch (ArgumentException)
            {
                // Время не существует — пробуем следующую минуту.
            }
        }

        throw new ArgumentException($"Локальное время {local:O} не существует в поясе {timeZone.Id}.",
            nameof(local));
    }

    private static DateTime FloorToGrain(DateTime local, LlmUsageIntervalGrain grain) => grain switch
    {
        LlmUsageIntervalGrain.Hour => new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0,
            DateTimeKind.Unspecified),
        LlmUsageIntervalGrain.Day => local.Date,
        LlmUsageIntervalGrain.Week => local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7)),
        _ => throw new ArgumentOutOfRangeException(nameof(grain), grain, null),
    };

    private static DateTime AddGrain(DateTime local, LlmUsageIntervalGrain grain) => grain switch
    {
        LlmUsageIntervalGrain.Hour => local.AddHours(1),
        LlmUsageIntervalGrain.Day => local.AddDays(1),
        LlmUsageIntervalGrain.Week => local.AddDays(7),
        _ => throw new ArgumentOutOfRangeException(nameof(grain), grain, null),
    };

    private static DateTime NextUtc(DateTime startUtc, LlmUsageIntervalGrain grain) => grain switch
    {
        LlmUsageIntervalGrain.Hour => startUtc.AddHours(1),
        LlmUsageIntervalGrain.Day => startUtc.AddDays(1),
        LlmUsageIntervalGrain.Week => startUtc.AddDays(7),
        _ => throw new ArgumentOutOfRangeException(nameof(grain), grain, null),
    };

    /// <summary>Приводит время к UTC; время без пояса считается уже UTC (так его хранит PostgreSQL).</summary>
    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static int BucketCount(TimeSpan span, LlmUsageIntervalGrain grain) => grain switch
    {
        LlmUsageIntervalGrain.Hour => (int)Math.Ceiling(span.TotalHours),
        LlmUsageIntervalGrain.Day => (int)Math.Ceiling(span.TotalDays),
        LlmUsageIntervalGrain.Week => (int)Math.Ceiling(span.TotalDays / 7),
        _ => 0,
    };
}
