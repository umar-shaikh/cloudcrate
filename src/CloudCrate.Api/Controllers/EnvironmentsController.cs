using CloudCrate.Api.Contracts;
using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CloudCrate.Api.Controllers;

[ApiController]
[Route("api/environments")]
[Authorize]
public sealed class EnvironmentsController(
    IEnvironmentQueryService environments,
    IEnvironmentCommandService commands,
    IKubernetesGateway kubernetes) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<EnvironmentOperationDto>> Create(
        [FromBody] CreateEnvironmentRequest request,
        CancellationToken cancellationToken)
    {
        var result = await commands.CreateAsync(
            new CreateEnvironmentCommand(
                request.Name,
                request.ApplicationId,
                request.Version,
                request.Description,
                request.LifetimeMinutes),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        var payload = result.Value!;
        return Accepted($"/api/environments/{payload.Environment.Id}", payload);
    }

    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<EnvironmentOperationDto>> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await commands.RequestDeletionAsync(id, cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        return Accepted($"/api/environments/{id}", result.Value);
    }

    [HttpPost("{id:guid}/restart")]
    public async Task<ActionResult<EnvironmentOperationDto>> Restart(Guid id, CancellationToken cancellationToken)
    {
        var result = await commands.RestartAsync(id, cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        return Accepted($"/api/environments/{id}", result.Value);
    }

    [HttpPost("{id:guid}/redeploy")]
    public async Task<ActionResult<EnvironmentOperationDto>> Redeploy(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RedeployEnvironmentRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await commands.RedeployAsync(id, request?.Version, cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        return Accepted($"/api/environments/{id}", result.Value);
    }

    [HttpPost("{id:guid}/extend")]
    public async Task<ActionResult<EnvironmentDetailDto>> Extend(
        Guid id,
        [FromBody] ExtendEnvironmentRequest request,
        CancellationToken cancellationToken)
    {
        var result = await commands.ExtendAsync(id, request.AdditionalMinutes ?? 0, cancellationToken);
        if (!result.IsSuccess)
        {
            return ToProblem(result.Error!);
        }

        return Ok(result.Value);
    }

    [HttpGet("{id:guid}/resources")]
    public async Task<ActionResult<EnvironmentResourcesDto>> Resources(Guid id, CancellationToken cancellationToken)
    {
        var target = await FindTargetAsync(id, cancellationToken);
        if (target is null)
        {
            return ApiProblems.NotFound($"Environment '{id}' was not found.", "environment_not_found");
        }

        return Ok(await kubernetes.GetResourcesAsync(target, cancellationToken));
    }

    [HttpGet("{id:guid}/events")]
    public async Task<ActionResult<EnvironmentEventsDto>> Events(Guid id, CancellationToken cancellationToken)
    {
        var target = await FindTargetAsync(id, cancellationToken);
        if (target is null)
        {
            return ApiProblems.NotFound($"Environment '{id}' was not found.", "environment_not_found");
        }

        return Ok(await kubernetes.GetEventsAsync(target, cancellationToken));
    }

    [HttpGet("{id:guid}/logs")]
    public async Task<ActionResult<EnvironmentLogsDto>> Logs(
        Guid id,
        [FromQuery] string? pod,
        [FromQuery] string? container,
        [FromQuery] int? tailLines,
        CancellationToken cancellationToken)
    {
        if (tailLines is <= 0)
        {
            return ApiProblems.BadRequest("Tail lines must be at least 1.", "invalid_tail_lines");
        }

        var target = await FindTargetAsync(id, cancellationToken);
        if (target is null)
        {
            return ApiProblems.NotFound($"Environment '{id}' was not found.", "environment_not_found");
        }

        return Ok(await kubernetes.GetLogsAsync(target, pod, container, tailLines, cancellationToken));
    }
    [HttpGet]
    public async Task<ActionResult<PagedResult<EnvironmentSummaryDto>>> List(
        [FromQuery] string? search,
        [FromQuery] EnvironmentStatus? status,
        [FromQuery] string? applicationId,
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

        var result = await environments.ListAsync(
            new EnvironmentListQuery(search, status, applicationId, page, pageSize),
            cancellationToken);

        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<EnvironmentDetailDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var environment = await environments.GetAsync(id, cancellationToken);
        if (environment is null)
        {
            return ApiProblems.NotFound($"Environment '{id}' was not found.", "environment_not_found");
        }

        return Ok(environment);
    }

    private async Task<EnvironmentKubernetesTarget?> FindTargetAsync(
        Guid environmentId,
        CancellationToken cancellationToken)
    {
        var environment = await environments.GetAsync(environmentId, cancellationToken);
        return environment is null
            ? null
            : new EnvironmentKubernetesTarget(environment.Id, environment.Name, environment.Namespace);
    }

    private static ObjectResult ToProblem(CommandError error)
    {
        return error.Type switch
        {
            CommandErrorType.NotFound => ApiProblems.NotFound(error.Message, error.Code),
            CommandErrorType.Validation => ApiProblems.BadRequest(error.Message, error.Code),
            CommandErrorType.Conflict or CommandErrorType.InvalidState => ApiProblems.Conflict(error.Message, error.Code),
            _ => ApiProblems.BadRequest(error.Message, error.Code)
        };
    }
}
