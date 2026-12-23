using CloudCrate.Api.Contracts;
using CloudCrate.Application.Abstractions;

namespace CloudCrate.Api.Endpoints;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", () =>
            Results.Ok(new HealthResponse("Healthy", "CloudCrate.Api", DateTimeOffset.UtcNow)));

        app.MapGet("/ready", async (IDatabaseHealthProbe probe, CancellationToken cancellationToken) =>
        {
            var health = await probe.CheckAsync(cancellationToken);
            var response = new ReadinessResponse(
                health.Available ? "Ready" : "NotReady",
                health.Available ? "Available" : "Unavailable",
                health.LatencyMs,
                DateTimeOffset.UtcNow);

            return health.Available
                ? Results.Ok(response)
                : Results.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
        });

        return app;
    }
}
