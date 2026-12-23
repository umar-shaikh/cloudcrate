using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CloudCrate.Api.Controllers;

[ApiController]
[Route("api/applications")]
[Authorize]
public sealed class ApplicationsController(IApplicationCatalogQueryService catalog) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ApplicationDto>>> List(CancellationToken cancellationToken)
    {
        var applications = await catalog.ListAsync(cancellationToken);
        return Ok(applications);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ApplicationDto>> Get(string id, CancellationToken cancellationToken)
    {
        var application = await catalog.GetAsync(id, cancellationToken);
        if (application is null)
        {
            return ApiProblems.NotFound($"Application '{id}' was not found.", "application_not_found");
        }

        return Ok(application);
    }
}
