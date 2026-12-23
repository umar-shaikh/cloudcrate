using System.Reflection;
using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CloudCrate.Api.Controllers;

[ApiController]
[Route("api/info")]
[Authorize]
public sealed class PlatformController(
    IOptions<PlatformOptions> platformOptions,
    IDatabaseHealthProbe databaseHealthProbe,
    IKubernetesGateway kubernetesGateway,
    IHostEnvironment hostEnvironment,
    IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PlatformInfoDto>> Get(CancellationToken cancellationToken)
    {
        var databaseHealth = await databaseHealthProbe.CheckAsync(cancellationToken);
        var kubernetesHealth = await kubernetesGateway.CheckHealthAsync(cancellationToken);
        var options = platformOptions.Value;

        var assembly = typeof(PlatformController).Assembly;
        var version = assembly.GetName().Version?.ToString() ?? "unknown";
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? version;

        var commit = configuration["CloudCrate:Build:Commit"]
            ?? System.Environment.GetEnvironmentVariable("CLOUDRATE_BUILD_COMMIT")
            ?? "unknown";
        var buildTime = configuration["CloudCrate:Build:Time"]
            ?? System.Environment.GetEnvironmentVariable("CLOUDRATE_BUILD_TIME")
            ?? "unknown";

        var response = new PlatformInfoDto(
            "CloudCrate.Api",
            version,
            informationalVersion,
            commit,
            buildTime,
            hostEnvironment.EnvironmentName,
            DateTimeOffset.UtcNow,
            new PlatformLimitsDto(
                options.MinLifetimeMinutes,
                options.DefaultLifetimeMinutes,
                options.MaxLifetimeDays,
                options.MaxEnvironmentNameLength,
                options.MaxPageSize),
            new PlatformComponentsDto(
                new ComponentStatusDto(
                    databaseHealth.Available ? "Available" : "Unavailable",
                    databaseHealth.Available ? null : "Database readiness check failed.",
                    databaseHealth.LatencyMs),
                new ComponentStatusDto(
                    !kubernetesHealth.Configured
                        ? "NotConfigured"
                        : kubernetesHealth.Available ? "Available" : "Unavailable",
                    kubernetesHealth.Error,
                    kubernetesHealth.LatencyMs)));

        return Ok(response);
    }
}
