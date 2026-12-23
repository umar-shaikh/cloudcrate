using System.Net;
using System.Net.Http.Json;
using CloudCrate.Application.Contracts;
using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using EnvironmentEntity = CloudCrate.Domain.Entities.Environment;

namespace CloudCrate.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class EnvironmentLifecycleEndpointTests(ApiFixture fixture)
{
    [Fact]
    public async Task Create_environment_returns_accepted_with_operation_and_validates_input()
    {
        await fixture.ResetOperationalDataAsync();
        using var client = await fixture.CreateAuthenticatedClientAsync();

        var invalidLifetimeResponse = await client.PostAsJsonAsync(
            "/api/environments",
            new
            {
                name = "checkout-lifecycle",
                applicationId = "sample-app",
                lifetimeMinutes = 5
            });
        Assert.Equal(HttpStatusCode.BadRequest, invalidLifetimeResponse.StatusCode);
        using (var document = await invalidLifetimeResponse.ReadAsDocumentAsync())
        {
            Assert.Equal("invalid_lifetime", document.RootElement.GetProperty("code").GetString());
        }

        var createResponse = await client.PostAsJsonAsync(
            "/api/environments",
            new
            {
                name = "checkout-lifecycle",
                applicationId = "sample-app",
                version = "1.1.0",
                description = "  Feature checkout  ",
                lifetimeMinutes = 120
            });
        Assert.Equal(HttpStatusCode.Accepted, createResponse.StatusCode);
        var payload = await createResponse.ReadAsJsonAsync<EnvironmentOperationDto>();
        Assert.Equal($"/api/environments/{payload.Environment.Id}", createResponse.Headers.Location?.OriginalString);
        Assert.Equal("checkout-lifecycle", payload.Environment.Name);
        Assert.Equal(EnvironmentStatus.Pending, payload.Environment.Status);
        Assert.Equal("Sample Application", payload.Environment.ApplicationName);
        Assert.Equal("1.1.0", payload.Environment.ApplicationVersion);
        Assert.Equal("Feature checkout", payload.Environment.Description);
        Assert.StartsWith("cc-checkout-lifecycle-", payload.Environment.Namespace, StringComparison.Ordinal);
        Assert.Equal(
            $"http://{payload.Environment.Namespace}.apps.test:30080",
            payload.Environment.ApplicationUrl);
        Assert.Equal(
            TimeSpan.FromMinutes(120),
            payload.Environment.ExpiresAt - payload.Environment.CreatedAt);
        Assert.Equal(OperationKind.Provision, payload.Operation.Kind);
        Assert.Equal(OperationStatus.Pending, payload.Operation.Status);
        Assert.Equal(0, payload.Operation.AttemptCount);
        Assert.Null(payload.Operation.LastError);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
            var environment = await db.Environments.SingleAsync(e => e.Id == payload.Environment.Id);
            Assert.Equal(EnvironmentStatus.Pending, environment.Status);
            Assert.Equal(payload.Environment.Namespace, environment.Namespace);
            Assert.InRange(
                (payload.Environment.ExpiresAt - environment.ExpiresAt).Duration(),
                TimeSpan.Zero,
                TimeSpan.FromMilliseconds(1));

            var operation = await db.ProvisioningOperations.SingleAsync(o => o.Id == payload.Operation.Id);
            Assert.Equal(environment.Id, operation.EnvironmentId);
            Assert.Equal(OperationKind.Provision, operation.Kind);
            Assert.Equal(OperationStatus.Pending, operation.Status);
            Assert.Equal(0, operation.AttemptCount);

            var activity = await db.ActivityLogs.SingleAsync(a => a.EnvironmentId == environment.Id);
            Assert.Equal(ActivityType.Created, activity.Type);
            Assert.Equal(ActivitySeverity.Info, activity.Severity);
            Assert.StartsWith("Environment 'checkout-lifecycle' created", activity.Message, StringComparison.Ordinal);
        }

        var duplicateResponse = await client.PostAsJsonAsync(
            "/api/environments",
            new { name = "checkout-lifecycle", applicationId = "sample-app" });
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);
        using (var document = await duplicateResponse.ReadAsDocumentAsync())
        {
            Assert.Equal("environment_name_conflict", document.RootElement.GetProperty("code").GetString());
        }

        var missingApplicationResponse = await client.PostAsJsonAsync(
            "/api/environments",
            new { name = "missing-application", applicationId = "missing-app" });
        Assert.Equal(HttpStatusCode.NotFound, missingApplicationResponse.StatusCode);
        using (var document = await missingApplicationResponse.ReadAsDocumentAsync())
        {
            Assert.Equal("application_not_found", document.RootElement.GetProperty("code").GetString());
        }

        var missingVersionResponse = await client.PostAsJsonAsync(
            "/api/environments",
            new { name = "missing-version", applicationId = "sample-app", version = "9.9.9" });
        Assert.Equal(HttpStatusCode.NotFound, missingVersionResponse.StatusCode);
        using (var document = await missingVersionResponse.ReadAsDocumentAsync())
        {
            Assert.Equal("application_version_not_found", document.RootElement.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Restart_redeploy_and_delete_enqueue_operations_and_reject_conflicts()
    {
        await fixture.ResetOperationalDataAsync();
        var environment = await SeedEnvironmentAsync("ops-ready", "cc-ops-ready-aaaaaa", EnvironmentStatus.Ready);
        using var client = await fixture.CreateAuthenticatedClientAsync();

        var restartResponse = await client.PostAsync($"/api/environments/{environment.Id}/restart", content: null);
        Assert.Equal(HttpStatusCode.Accepted, restartResponse.StatusCode);
        var restart = await restartResponse.ReadAsJsonAsync<EnvironmentOperationDto>();
        Assert.Equal(OperationKind.Restart, restart.Operation.Kind);
        Assert.Equal(OperationStatus.Pending, restart.Operation.Status);
        Assert.Equal(EnvironmentStatus.Ready, restart.Environment.Status);

        var conflictingRestart = await client.PostAsync(
            $"/api/environments/{environment.Id}/restart",
            content: null);
        Assert.Equal(HttpStatusCode.Conflict, conflictingRestart.StatusCode);
        using (var document = await conflictingRestart.ReadAsDocumentAsync())
        {
            Assert.Equal("operation_in_progress", document.RootElement.GetProperty("code").GetString());
        }

        var conflictingDelete = await client.DeleteAsync($"/api/environments/{environment.Id}");
        Assert.Equal(HttpStatusCode.Conflict, conflictingDelete.StatusCode);
        using (var document = await conflictingDelete.ReadAsDocumentAsync())
        {
            Assert.Equal("operation_in_progress", document.RootElement.GetProperty("code").GetString());
        }

        await CompleteOperationAsync(restart.Operation.Id);

        var redeployResponse = await client.PostAsJsonAsync(
            $"/api/environments/{environment.Id}/redeploy",
            new { version = "1.1.0" });
        Assert.Equal(HttpStatusCode.Accepted, redeployResponse.StatusCode);
        var redeploy = await redeployResponse.ReadAsJsonAsync<EnvironmentOperationDto>();
        Assert.Equal(OperationKind.Redeploy, redeploy.Operation.Kind);
        Assert.Equal(OperationStatus.Pending, redeploy.Operation.Status);
        Assert.Equal("1.1.0", redeploy.Environment.ApplicationVersion);
        Assert.Equal(EnvironmentStatus.Ready, redeploy.Environment.Status);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
            var version = await db.ApplicationVersions
                .AsNoTracking()
                .SingleAsync(v => v.ApplicationId == "sample-app" && v.Version == "1.1.0");
            var updated = await db.Environments.AsNoTracking().SingleAsync(e => e.Id == environment.Id);
            Assert.Equal(version.Id, updated.ApplicationVersionId);
        }

        await CompleteOperationAsync(redeploy.Operation.Id);

        var deleteResponse = await client.DeleteAsync($"/api/environments/{environment.Id}");
        Assert.Equal(HttpStatusCode.Accepted, deleteResponse.StatusCode);
        var deletion = await deleteResponse.ReadAsJsonAsync<EnvironmentOperationDto>();
        Assert.Equal(OperationKind.Delete, deletion.Operation.Kind);
        Assert.Equal(OperationStatus.Pending, deletion.Operation.Status);
        Assert.Equal(EnvironmentStatus.Deleting, deletion.Environment.Status);
        Assert.NotNull(deletion.Environment.DeletionRequestedAt);

        var secondDelete = await client.DeleteAsync($"/api/environments/{environment.Id}");
        Assert.Equal(HttpStatusCode.Conflict, secondDelete.StatusCode);
        using (var document = await secondDelete.ReadAsDocumentAsync())
        {
            Assert.Equal("invalid_environment_state", document.RootElement.GetProperty("code").GetString());
        }

        var missingEnvironment = Guid.NewGuid();
        var missingRestart = await client.PostAsync($"/api/environments/{missingEnvironment}/restart", content: null);
        Assert.Equal(HttpStatusCode.NotFound, missingRestart.StatusCode);
        using var missingDocument = await missingRestart.ReadAsDocumentAsync();
        Assert.Equal("environment_not_found", missingDocument.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Extend_updates_expiration_and_enforces_limits_and_state()
    {
        await fixture.ResetOperationalDataAsync();
        var environment = await SeedEnvironmentAsync("extend-ready", "cc-extend-ready-aaaaaa", EnvironmentStatus.Ready);
        var pending = await SeedEnvironmentAsync("extend-pending", "cc-extend-pending-bbbbbb", EnvironmentStatus.Pending);
        using var client = await fixture.CreateAuthenticatedClientAsync();

        var invalidMinutes = await client.PostAsJsonAsync(
            $"/api/environments/{environment.Id}/extend",
            new { additionalMinutes = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, invalidMinutes.StatusCode);
        using (var document = await invalidMinutes.ReadAsDocumentAsync())
        {
            Assert.Equal("invalid_additional_minutes", document.RootElement.GetProperty("code").GetString());
        }

        var exceedingLifetime = await client.PostAsJsonAsync(
            $"/api/environments/{environment.Id}/extend",
            new { additionalMinutes = 10_080 });
        Assert.Equal(HttpStatusCode.BadRequest, exceedingLifetime.StatusCode);
        using (var document = await exceedingLifetime.ReadAsDocumentAsync())
        {
            Assert.Equal("lifetime_limit_exceeded", document.RootElement.GetProperty("code").GetString());
        }

        var expectedExpiry = environment.ExpiresAt.AddMinutes(60);
        var extendResponse = await client.PostAsJsonAsync(
            $"/api/environments/{environment.Id}/extend",
            new { additionalMinutes = 60 });
        Assert.Equal(HttpStatusCode.OK, extendResponse.StatusCode);
        var detail = await extendResponse.ReadAsJsonAsync<EnvironmentDetailDto>();
        Assert.InRange(
            (detail.ExpiresAt - expectedExpiry).Duration(),
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(1));
        Assert.Null(detail.ActiveOperation);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
            var stored = await db.Environments.AsNoTracking().SingleAsync(e => e.Id == environment.Id);
            Assert.InRange(
                (expectedExpiry - stored.ExpiresAt).Duration(),
                TimeSpan.Zero,
                TimeSpan.FromMilliseconds(1));
            var activity = await db.ActivityLogs
                .AsNoTracking()
                .SingleAsync(a => a.EnvironmentId == environment.Id && a.Type == ActivityType.Extended);
            Assert.Equal(ActivitySeverity.Info, activity.Severity);
            Assert.Contains("60 minutes", activity.Message, StringComparison.Ordinal);
        }

        var invalidState = await client.PostAsJsonAsync(
            $"/api/environments/{pending.Id}/extend",
            new { additionalMinutes = 60 });
        Assert.Equal(HttpStatusCode.Conflict, invalidState.StatusCode);
        using (var document = await invalidState.ReadAsDocumentAsync())
        {
            Assert.Equal("invalid_environment_state", document.RootElement.GetProperty("code").GetString());
        }

        var missing = await client.PostAsJsonAsync(
            $"/api/environments/{Guid.NewGuid()}/extend",
            new { additionalMinutes = 60 });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Kubernetes_read_endpoints_return_gateway_data_and_validate_requests()
    {
        await fixture.ResetOperationalDataAsync();
        var environment = await SeedEnvironmentAsync("cluster-view", "cc-cluster-view-aaaaaa", EnvironmentStatus.Ready);
        var observedAt = DateTimeOffset.UtcNow;
        var kubernetes = fixture.Kubernetes;
        kubernetes.Health = new KubernetesHealth(true, true, 12, null);
        kubernetes.Resources = new EnvironmentResourcesDto(
            ClusterReachable: true,
            Error: null,
            ObservedAt: observedAt,
            NamespacePhase: "Active",
            Deployments:
            [
                new DeploymentStatusDto("cloudcrate-app", 1, 1, 1, 1, 3, 3)
            ],
            Pods:
            [
                new PodStatusDto(
                    "cloudcrate-app-abc123",
                    "Running",
                    Ready: true,
                    RestartCount: 2,
                    StartedAt: observedAt.AddMinutes(-5),
                    NodeName: "worker-1")
            ],
            Services:
            [
                new ServiceStatusDto("cloudcrate-app", "10.0.0.10", [80])
            ],
            Ingresses:
            [
                new IngressStatusDto("cloudcrate-app", environment.Namespace + ".apps.test", ["203.0.113.10"])
            ]);
        kubernetes.Events = new EnvironmentEventsDto(
            true,
            null,
            [new EnvironmentEventDto(observedAt, "Normal", "Scheduled", "Assigned to worker-1", "Pod", "cloudcrate-app-abc123", 3)]);
        kubernetes.Logs = new EnvironmentLogsDto(
            true,
            null,
            "cloudcrate-app-abc123",
            "app",
            "line one\nline two",
            Truncated: false);

        using var client = await fixture.CreateAuthenticatedClientAsync();

        var infoResponse = await client.GetAsync("/api/info");
        Assert.Equal(HttpStatusCode.OK, infoResponse.StatusCode);
        var info = await infoResponse.ReadAsJsonAsync<PlatformInfoDto>();
        Assert.Equal("Available", info.Components.Kubernetes.Status);
        Assert.Equal(12, info.Components.Kubernetes.LatencyMs);
        Assert.Null(info.Components.Kubernetes.Detail);

        var resourcesResponse = await client.GetAsync($"/api/environments/{environment.Id}/resources");
        Assert.Equal(HttpStatusCode.OK, resourcesResponse.StatusCode);
        var resources = await resourcesResponse.ReadAsJsonAsync<EnvironmentResourcesDto>();
        Assert.True(resources.ClusterReachable);
        Assert.Equal(observedAt, resources.ObservedAt);
        Assert.Equal("Active", resources.NamespacePhase);
        Assert.Equal(1, Assert.Single(resources.Deployments).ReadyReplicas);
        Assert.Equal(2, Assert.Single(resources.Pods).RestartCount);
        Assert.Equal("10.0.0.10", Assert.Single(resources.Services).ClusterIP);
        Assert.Equal("203.0.113.10", Assert.Single(Assert.Single(resources.Ingresses).Addresses));
        Assert.NotNull(kubernetes.LastTarget);
        Assert.Equal(environment.Id, kubernetes.LastTarget.EnvironmentId);
        Assert.Equal(environment.Name, kubernetes.LastTarget.EnvironmentName);
        Assert.Equal(environment.Namespace, kubernetes.LastTarget.Namespace);

        var eventsResponse = await client.GetAsync($"/api/environments/{environment.Id}/events");
        Assert.Equal(HttpStatusCode.OK, eventsResponse.StatusCode);
        var events = await eventsResponse.ReadAsJsonAsync<EnvironmentEventsDto>();
        var eventItem = Assert.Single(events.Events);
        Assert.Equal("Scheduled", eventItem.Reason);
        Assert.Equal(3, eventItem.Count);

        var logsResponse = await client.GetAsync(
            $"/api/environments/{environment.Id}/logs?pod=pod-a&container=app&tailLines=25");
        Assert.Equal(HttpStatusCode.OK, logsResponse.StatusCode);
        var logs = await logsResponse.ReadAsJsonAsync<EnvironmentLogsDto>();
        Assert.Equal("line one\nline two", logs.Logs);
        Assert.Equal("pod-a", kubernetes.LastPodName);
        Assert.Equal("app", kubernetes.LastContainer);
        Assert.Equal(25, kubernetes.LastTailLines);

        var invalidTail = await client.GetAsync($"/api/environments/{environment.Id}/logs?tailLines=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalidTail.StatusCode);
        using (var document = await invalidTail.ReadAsDocumentAsync())
        {
            Assert.Equal("invalid_tail_lines", document.RootElement.GetProperty("code").GetString());
        }

        var missingEnvironment = await client.GetAsync($"/api/environments/{Guid.NewGuid()}/resources");
        Assert.Equal(HttpStatusCode.NotFound, missingEnvironment.StatusCode);
        using var missingDocument = await missingEnvironment.ReadAsDocumentAsync();
        Assert.Equal("environment_not_found", missingDocument.RootElement.GetProperty("code").GetString());
    }

    private async Task CompleteOperationAsync(Guid operationId)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var operation = await db.ProvisioningOperations.SingleAsync(o => o.Id == operationId);
        var now = DateTimeOffset.UtcNow;
        operation.Start(now, TimeSpan.FromMinutes(1));
        operation.Complete(now.AddSeconds(1));
        await db.SaveChangesAsync();
    }

    private async Task<EnvironmentEntity> SeedEnvironmentAsync(
        string name,
        string namespaceName,
        EnvironmentStatus targetStatus)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var version = await db.ApplicationVersions
            .AsNoTracking()
            .FirstAsync(v => v.ApplicationId == "sample-app" && v.Version == "1.0.0");
        var now = DateTimeOffset.UtcNow;
        var environment = new EnvironmentEntity(
            Guid.NewGuid(),
            name,
            namespaceName,
            version.ApplicationId,
            version.Id,
            "Seeded test environment",
            now,
            now.AddHours(24));

        if (targetStatus == EnvironmentStatus.Ready)
        {
            environment.MarkProvisioning(now);
            environment.MarkReady(now);
        }
        else if (targetStatus != EnvironmentStatus.Pending)
        {
            throw new ArgumentOutOfRangeException(nameof(targetStatus), targetStatus, "Unsupported test status.");
        }

        db.Environments.Add(environment);
        await db.SaveChangesAsync();
        return environment;
    }
}
