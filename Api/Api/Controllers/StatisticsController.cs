using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReportChecker.Abstractions;
using ReportChecker.Api.Converters;
using ReportChecker.Api.Dtos;
using ReportChecker.Api.Extensions;
using ReportChecker.Models;

namespace ReportChecker.Api.Controllers;

[ApiController]
[Route("api/v1/statistics")]
public class StatisticsController(ILlmUsageRepository llmUsageRepository) : ControllerBase
{
    [HttpGet("usage")]
    [Authorize]
    public async Task<ActionResult<IEnumerable<LlmUsageGroupDto>>> GetReportsUsage(
        [FromQuery(Name = "start")] DateTime? timeStart = null,
        [FromQuery(Name = "end")] DateTime? timeEnd = null,
        CancellationToken ct = default)
    {
        var userId = User.UserId;
        timeEnd ??= DateTime.UtcNow;
        timeStart ??= timeEnd.Value.AddDays(-30);
        var usage = await llmUsageRepository.GetUsageStatisticsAsync(userId, timeStart.Value, timeEnd.Value, ct);
        return Ok(usage.Select(e => e.ToDto()));
    }

    [HttpGet("timeUsage")]
    [Authorize]
    public async Task<ActionResult<IEnumerable<LlmUsageIntervalDto>>> GetUsageByTime(
        [FromQuery(Name = "start")] DateTime? timeStart = null,
        [FromQuery(Name = "end")] DateTime? timeEnd = null,
        [FromQuery(Name = "report")] Guid? reportId = null,
        [FromQuery(Name = "model")] Guid? modelId = null,
        [FromQuery(Name = "grain")] LlmUsageIntervalGrain? grain = null,
        [FromQuery(Name = "tz")] string? timeZoneId = null,
        CancellationToken ct = default)
    {
        var userId = User.UserId;
        timeEnd ??= DateTime.UtcNow;
        timeStart ??= timeEnd.Value.AddDays(-30);
        var usage = await llmUsageRepository.GetTimeUsageAsync(userId, timeStart.Value, timeEnd.Value, modelId,
            reportId, grain, timeZoneId, ct);
        return Ok(usage.Select(e => e.ToDto()));
    }
}
