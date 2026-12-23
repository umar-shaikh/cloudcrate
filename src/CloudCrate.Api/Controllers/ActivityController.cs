using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CloudCrate.Api.Controllers;

[ApiController]
[Route("api/activity")]
[Authorize]
public sealed class ActivityController(IActivityQueryService activity) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<ActivityDto>>> List(
        [FromQuery] ActivityType? type,
        [FromQuery] Guid? environmentId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 0,
        CancellationToken cancellationToken = default)
    {
        if (page < 1)
        {
            return ApiProblems.BadRequest("Page must be at least 1.", "invalid_page");
        }

        if (pageSize < 0)
        {
            return ApiProblems.BadRequest("Page size cannot be negative.", "invalid_page_size");
        }

        var result = await activity.ListAsync(
            new ActivityListQuery(type, environmentId, page, pageSize),
            cancellationToken);

        return Ok(result);
    }
}
