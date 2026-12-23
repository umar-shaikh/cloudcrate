using System.Net;
using System.Net.Http.Json;
using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;
using CloudCrate.Infrastructure.Kubernetes;
using CloudCrate.Infrastructure.Persistence;
using CloudCrate.Infrastructure.Processing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using EnvironmentEntity = CloudCrate.Domain.Entities.Environment;

namespace CloudCrate.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class WorkerProcessingTests(ApiFixture fixture)
{
    [Fact]
    public async Task Worker_provisions_environment_and_records_success_activity()
    {
        await fixture.ResetOperationalDataAsync();
        using var client = await fixture.CreateAuthenticatedClientAsync();
        var created = await CreateEnvironmentAsync(client, "worker-provision");
        var gateway = new FakeWorkerKubernetesGateway();
        string? appliedImage = null;
        gateway.ApplyHandler = spec =>
        {
            appliedImage = spec.Image;
            return Task.CompletedTask;
        };
        gateway.ResourcesHandler = _ => ReadyResources(appliedImage ?? "missing");

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions());

        Assert.True(await processor.ProcessNextAsync(CancellationToken.None));
        Assert.False(await processor.ProcessNextAsync(CancellationToken.None));
        db.ChangeTracker.Clear();

        var environment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == created.Environment.Id);
        var operation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == created.Operation.Id);
        Assert.Equal(EnvironmentStatus.Ready, environment.Status);
        Assert.NotNull(environment.ReadyAt);
        Assert.Null(environment.LastError);
        Assert.Equal(OperationStatus.Succeeded, operation.Status);
        Assert.Equal(1, operation.AttemptCount);
        Assert.Null(operation.LastError);

        var applied = Assert.Single(gateway.Applied);
        Assert.Equal("1.0.0", applied.ApplicationVersion);
        Assert.Equal("registry.test/cloudcrate-sample-app:1.0.0", applied.Image);
        Assert.True(gateway.ResourceCalls >= 1);

        var activityTypes = await db.ActivityLogs.AsNoTracking()
            .Where(a => a.EnvironmentId == environment.Id)
            .Select(a => a.Type)
            .ToListAsync();
        Assert.Contains(ActivityType.ProvisioningStarted, activityTypes);
        Assert.Contains(ActivityType.ProvisioningSucceeded, activityTypes);
    }

    [Fact]
    public async Task Worker_retries_transient_provisioning_failure_then_succeeds()
    {
        await fixture.ResetOperationalDataAsync();
        using var client = await fixture.CreateAuthenticatedClientAsync();
        var created = await CreateEnvironmentAsync(client, "worker-retry");
        var gateway = new FakeWorkerKubernetesGateway();
        var applyCalls = 0;
        gateway.ApplyHandler = _ =>
        {
            applyCalls++;
            return applyCalls == 1
                ? Task.FromException(new KubernetesGatewayException(
                    "Kubernetes API is temporarily unavailable.",
                    ErrorCategory.KubernetesApiUnavailable))
                : Task.CompletedTask;
        };
        gateway.ResourcesHandler = _ => ReadyResources("registry.test/cloudcrate-sample-app:1.0.0");

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions(maxAttempts: 3));

        await ProcessUntilIdleAsync(processor);
        db.ChangeTracker.Clear();

        var environment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == created.Environment.Id);
        var operation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == created.Operation.Id);
        Assert.Equal(EnvironmentStatus.Ready, environment.Status);
        Assert.Equal(OperationStatus.Succeeded, operation.Status);
        Assert.Equal(2, operation.AttemptCount);
        Assert.Equal(2, applyCalls);
        Assert.Equal(2, gateway.Applied.Count);
        Assert.False(await db.ActivityLogs.AnyAsync(
            a => a.EnvironmentId == environment.Id && a.Type == ActivityType.ProvisioningFailed));
    }

    [Fact]
    public async Task Worker_marks_environment_failed_after_terminal_provisioning_failure()
    {
        await fixture.ResetOperationalDataAsync();
        using var client = await fixture.CreateAuthenticatedClientAsync();
        var created = await CreateEnvironmentAsync(client, "worker-failed");
        var gateway = new FakeWorkerKubernetesGateway
        {
            ApplyHandler = _ => Task.FromException(new KubernetesGatewayException(
                "manifest rejected by admission controller",
                ErrorCategory.ProvisioningFailed))
        };

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions(maxAttempts: 3));

        await ProcessUntilIdleAsync(processor);
        db.ChangeTracker.Clear();

        var environment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == created.Environment.Id);
        var operation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == created.Operation.Id);
        Assert.Equal(EnvironmentStatus.Failed, environment.Status);
        Assert.Equal(ErrorCategory.ProvisioningFailed, environment.LastErrorCategory);
        Assert.Equal("manifest rejected by admission controller", environment.LastError);
        Assert.Equal(OperationStatus.Failed, operation.Status);
        Assert.Equal(1, operation.AttemptCount);
        Assert.Equal(ErrorCategory.ProvisioningFailed, operation.ErrorCategory);
        var activity = await db.ActivityLogs.AsNoTracking()
            .SingleAsync(a =>
                a.EnvironmentId == environment.Id &&
                a.Type == ActivityType.ProvisioningFailed);
        Assert.Equal(ActivitySeverity.Error, activity.Severity);
    }

    [Fact]
    public async Task Worker_redeploy_waits_for_new_image_before_marking_ready()
    {
        await fixture.ResetOperationalDataAsync();
        using var client = await fixture.CreateAuthenticatedClientAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var environmentId = await SeedReadyEnvironmentAsync(db, "redeploy");
        var version110Id = await db.ApplicationVersions
            .Where(v => v.ApplicationId == "sample-app" && v.Version == "1.1.0")
            .Select(v => v.Id)
            .SingleAsync();

        using var response = await client.PostAsJsonAsync(
            $"/api/environments/{environmentId}/redeploy",
            new { version = "1.1.0" });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var requested = await response.ReadAsJsonAsync<EnvironmentOperationDto>();

        var gateway = new FakeWorkerKubernetesGateway();
        var resourceCalls = 0;
        gateway.ResourcesHandler = _ =>
        {
            resourceCalls++;
            return ReadyResources(
                resourceCalls == 1
                    ? "registry.test/cloudcrate-sample-app:1.0.0"
                    : "registry.test/cloudcrate-sample-app:1.1.0");
        };
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions());

        await ProcessUntilIdleAsync(processor);
        db.ChangeTracker.Clear();

        var environment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == environmentId);
        var operation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == requested.Operation.Id);
        Assert.Equal(EnvironmentStatus.Ready, environment.Status);
        Assert.Equal(version110Id, environment.ApplicationVersionId);
        Assert.Equal(OperationStatus.Succeeded, operation.Status);
        Assert.Equal(2, resourceCalls);
        var applied = Assert.Single(gateway.Applied);
        Assert.Equal("1.1.0", applied.ApplicationVersion);
        Assert.Equal("registry.test/cloudcrate-sample-app:1.1.0", applied.Image);
    }

    [Fact]
    public async Task Worker_restart_uses_restart_action_and_returns_environment_to_ready()
    {
        await fixture.ResetOperationalDataAsync();
        using var client = await fixture.CreateAuthenticatedClientAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var environmentId = await SeedReadyEnvironmentAsync(db, "restart");
        var namespaceName = await db.Environments.AsNoTracking()
            .Where(e => e.Id == environmentId)
            .Select(e => e.Namespace)
            .SingleAsync();

        using var response = await client.PostAsync(
            $"/api/environments/{environmentId}/restart",
            content: null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var requested = await response.ReadAsJsonAsync<EnvironmentOperationDto>();

        var gateway = new FakeWorkerKubernetesGateway
        {
            ResourcesHandler = _ => ReadyResources("registry.test/cloudcrate-sample-app:1.0.0")
        };
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions());

        await ProcessUntilIdleAsync(processor);
        db.ChangeTracker.Clear();

        var environment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == environmentId);
        var operation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == requested.Operation.Id);
        Assert.Equal(EnvironmentStatus.Ready, environment.Status);
        Assert.Equal(OperationStatus.Succeeded, operation.Status);
        Assert.Empty(gateway.Applied);
        var restart = Assert.Single(gateway.Restarts);
        Assert.Equal(environmentId, restart.EnvironmentId);
        Assert.Equal(namespaceName, restart.NamespaceName);
        var success = await db.ActivityLogs.AsNoTracking()
            .SingleAsync(a =>
                a.EnvironmentId == environmentId &&
                a.Type == ActivityType.ProvisioningSucceeded);
        Assert.Contains("restarted successfully", success.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Worker_delete_waits_for_namespace_to_disappear_and_marks_deleted()
    {
        await fixture.ResetOperationalDataAsync();
        using var client = await fixture.CreateAuthenticatedClientAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var deleting = await CreateDeletingEnvironmentAsync(db, client, "delete");

        var gateway = new FakeWorkerKubernetesGateway();
        var resourceCalls = 0;
        gateway.ResourcesHandler = _ =>
        {
            resourceCalls++;
            return NamespacePhaseResources(resourceCalls == 1 ? "Terminating" : "Missing");
        };
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions());

        await ProcessUntilIdleAsync(processor);
        db.ChangeTracker.Clear();

        var environment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == deleting.EnvironmentId);
        var operation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == deleting.OperationId);
        Assert.Equal(EnvironmentStatus.Deleted, environment.Status);
        Assert.NotNull(environment.DeletedAt);
        Assert.Null(environment.LastError);
        Assert.Equal(OperationStatus.Succeeded, operation.Status);
        Assert.Equal(2, resourceCalls);
        var deletion = Assert.Single(gateway.Deletions);
        Assert.Equal(deleting.EnvironmentId, deletion.EnvironmentId);
        Assert.Equal(deleting.NamespaceName, deletion.NamespaceName);
        var activityTypes = await db.ActivityLogs.AsNoTracking()
            .Where(a => a.EnvironmentId == environment.Id)
            .Select(a => a.Type)
            .ToListAsync();
        Assert.Contains(ActivityType.CleanupSucceeded, activityTypes);
    }

    [Fact]
    public async Task Worker_retries_cleanup_failure_and_keeps_error_visible_while_deleting()
    {
        await fixture.ResetOperationalDataAsync();
        using var client = await fixture.CreateAuthenticatedClientAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var deleting = await CreateDeletingEnvironmentAsync(db, client, "cleanup");
        var gateway = new FakeWorkerKubernetesGateway
        {
            DeleteHandler = (_, _) => Task.FromException(new KubernetesGatewayException(
                "namespace finalizer is stuck",
                ErrorCategory.CleanupFailed))
        };
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions(maxAttempts: 2));

        await ProcessUntilIdleAsync(processor);
        db.ChangeTracker.Clear();

        var environment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == deleting.EnvironmentId);
        var operation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == deleting.OperationId);
        Assert.Equal(EnvironmentStatus.Deleting, environment.Status);
        Assert.Equal(ErrorCategory.CleanupFailed, environment.LastErrorCategory);
        Assert.Equal("namespace finalizer is stuck", environment.LastError);
        Assert.Equal(OperationStatus.Failed, operation.Status);
        Assert.Equal(2, operation.AttemptCount);
        Assert.Equal(2, gateway.Deletions.Count);
        var failureActivities = await db.ActivityLogs.AsNoTracking()
            .Where(a =>
                a.EnvironmentId == environment.Id &&
                a.Type == ActivityType.CleanupFailed)
            .ToListAsync();
        var activity = Assert.Single(failureActivities);
        Assert.Equal(ActivitySeverity.Error, activity.Severity);
    }

    [Fact]
    public async Task Worker_does_not_retry_ownership_failure()
    {
        await fixture.ResetOperationalDataAsync();
        using var client = await fixture.CreateAuthenticatedClientAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var deleting = await CreateDeletingEnvironmentAsync(db, client, "ownership");
        var gateway = new FakeWorkerKubernetesGateway
        {
            DeleteHandler = (_, namespaceName) => Task.FromException(
                new KubernetesOwnershipException(
                    $"Namespace '{namespaceName}' is not owned by this environment."))
        };
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions(maxAttempts: 3));

        await ProcessUntilIdleAsync(processor);
        db.ChangeTracker.Clear();

        var environment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == deleting.EnvironmentId);
        var operation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == deleting.OperationId);
        Assert.Equal(EnvironmentStatus.Deleting, environment.Status);
        Assert.Equal(ErrorCategory.CleanupFailed, environment.LastErrorCategory);
        Assert.Equal(OperationStatus.Failed, operation.Status);
        Assert.Equal(1, operation.AttemptCount);
        Assert.Single(gateway.Deletions);
        Assert.True(await db.ActivityLogs.AnyAsync(
            a => a.EnvironmentId == environment.Id && a.Type == ActivityType.CleanupFailed));
    }

    [Fact]
    public async Task Expiration_queues_delete_and_skips_environments_with_active_operations()
    {
        await fixture.ResetOperationalDataAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var now = DateTimeOffset.UtcNow;
        var expiredId = await SeedReadyEnvironmentAsync(
            db,
            "expired",
            createdAt: now.AddHours(-2),
            expiresAt: now.AddMinutes(-10));
        var activeId = await SeedReadyEnvironmentAsync(
            db,
            "active",
            createdAt: now.AddHours(-2),
            expiresAt: now.AddMinutes(-10));
        var activeOperation = new ProvisioningOperation(
            Guid.NewGuid(),
            activeId,
            OperationKind.Restart,
            now.AddMinutes(-5));
        activeOperation.Start(now.AddMinutes(-5), TimeSpan.FromHours(1));
        db.ProvisioningOperations.Add(activeOperation);
        await db.SaveChangesAsync();

        var expiration = CreateExpirationProcessor(db, CreateWorkerOptions());
        Assert.Equal(1, await expiration.ExpireDueAsync(CancellationToken.None));
        db.ChangeTracker.Clear();

        var expiredEnvironment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == expiredId);
        Assert.Equal(EnvironmentStatus.Expired, expiredEnvironment.Status);
        var deleteOperation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.EnvironmentId == expiredId);
        Assert.Equal(OperationKind.Delete, deleteOperation.Kind);
        Assert.Equal(OperationStatus.Pending, deleteOperation.Status);
        Assert.True(await db.ActivityLogs.AnyAsync(
            a => a.EnvironmentId == expiredId && a.Type == ActivityType.Expired));

        var activeEnvironment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == activeId);
        Assert.Equal(EnvironmentStatus.Ready, activeEnvironment.Status);
        Assert.Equal(
            OperationStatus.Running,
            (await db.ProvisioningOperations.AsNoTracking()
                .SingleAsync(o => o.Id == activeOperation.Id)).Status);

        var gateway = new FakeWorkerKubernetesGateway
        {
            ResourcesHandler = _ => NamespacePhaseResources("Missing")
        };
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions());
        await ProcessUntilIdleAsync(processor);
        db.ChangeTracker.Clear();

        var deletedEnvironment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == expiredId);
        Assert.Equal(EnvironmentStatus.Deleted, deletedEnvironment.Status);
        var deletion = Assert.Single(gateway.Deletions);
        Assert.Equal(expiredId, deletion.EnvironmentId);
        var completedDelete = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == deleteOperation.Id);
        Assert.Equal(OperationStatus.Succeeded, completedDelete.Status);
        Assert.True(await db.ActivityLogs.AnyAsync(
            a => a.EnvironmentId == expiredId && a.Type == ActivityType.CleanupSucceeded));
        Assert.Equal(
            EnvironmentStatus.Ready,
            (await db.Environments.AsNoTracking().SingleAsync(e => e.Id == activeId)).Status);
    }

    [Fact]
    public async Task Reconciliation_marks_unhealthy_environment_failed_and_skips_healthy_or_unreachable()
    {
        await fixture.ResetOperationalDataAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var unhealthyId = await SeedReadyEnvironmentAsync(db, "unhealthy");
        var healthyId = await SeedReadyEnvironmentAsync(db, "healthy");
        var unreachableId = await SeedReadyEnvironmentAsync(db, "offline");
        var gateway = new FakeWorkerKubernetesGateway
        {
            ResourcesHandler = target => target.EnvironmentId switch
            {
                var id when id == unhealthyId => UnhealthyResources(),
                var id when id == healthyId => ReadyResources("registry.test/cloudcrate-sample-app:1.0.0"),
                var id when id == unreachableId => UnreachableResources(),
                _ => throw new InvalidOperationException("Unexpected environment target.")
            }
        };
        var reconciler = CreateReconciliationProcessor(db, gateway, CreateWorkerOptions());

        Assert.Equal(1, await reconciler.ReconcileAsync(CancellationToken.None));
        db.ChangeTracker.Clear();

        var unhealthy = await db.Environments.AsNoTracking().SingleAsync(e => e.Id == unhealthyId);
        Assert.Equal(EnvironmentStatus.Failed, unhealthy.Status);
        Assert.Equal(ErrorCategory.ProvisioningFailed, unhealthy.LastErrorCategory);
        Assert.Contains("deployment 'cloudcrate-app' is not ready", unhealthy.LastError, StringComparison.Ordinal);
        Assert.Contains("ready pods 0/1", unhealthy.LastError, StringComparison.Ordinal);
        var activity = await db.ActivityLogs.AsNoTracking()
            .SingleAsync(a => a.EnvironmentId == unhealthyId && a.Type == ActivityType.BecameUnhealthy);
        Assert.Equal(ActivitySeverity.Warning, activity.Severity);

        Assert.Equal(
            EnvironmentStatus.Ready,
            (await db.Environments.AsNoTracking().SingleAsync(e => e.Id == healthyId)).Status);
        Assert.Equal(
            EnvironmentStatus.Ready,
            (await db.Environments.AsNoTracking().SingleAsync(e => e.Id == unreachableId)).Status);
        Assert.False(await db.ActivityLogs.AnyAsync(
            a => a.Type == ActivityType.BecameUnhealthy &&
                 (a.EnvironmentId == healthyId || a.EnvironmentId == unreachableId)));
    }

    [Fact]
    public async Task Worker_reclaims_expired_lease_and_continues_next_attempt()
    {
        await fixture.ResetOperationalDataAsync();
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var now = DateTimeOffset.UtcNow;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var versionId = await db.ApplicationVersions
            .Where(v => v.ApplicationId == "sample-app" && v.Version == "1.0.0")
            .Select(v => v.Id)
            .SingleAsync();
        var environment = new EnvironmentEntity(
            Guid.NewGuid(),
            $"stale-{suffix}",
            $"cc-stale-{suffix}",
            "sample-app",
            versionId,
            null,
            now.AddMinutes(-10),
            now.AddHours(1));
        var operation = new ProvisioningOperation(
            Guid.NewGuid(),
            environment.Id,
            OperationKind.Provision,
            now.AddMinutes(-10));
        operation.Start(now.AddMinutes(-9), TimeSpan.FromMinutes(1));
        db.Environments.Add(environment);
        db.ProvisioningOperations.Add(operation);
        await db.SaveChangesAsync();

        var gateway = new FakeWorkerKubernetesGateway
        {
            ResourcesHandler = _ => ReadyResources("registry.test/cloudcrate-sample-app:1.0.0")
        };
        var processor = CreateOperationProcessor(db, gateway, CreateWorkerOptions(maxAttempts: 3));

        await ProcessUntilIdleAsync(processor);
        db.ChangeTracker.Clear();

        var completedOperation = await db.ProvisioningOperations.AsNoTracking()
            .SingleAsync(o => o.Id == operation.Id);
        var readyEnvironment = await db.Environments.AsNoTracking()
            .SingleAsync(e => e.Id == environment.Id);
        Assert.Equal(OperationStatus.Succeeded, completedOperation.Status);
        Assert.Equal(2, completedOperation.AttemptCount);
        Assert.Equal(EnvironmentStatus.Ready, readyEnvironment.Status);
        Assert.Single(gateway.Applied);
    }

    private static async Task<EnvironmentOperationDto> CreateEnvironmentAsync(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/environments",
            new
            {
                name,
                applicationId = "sample-app",
                version = "1.0.0",
                lifetimeMinutes = 60
            });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return await response.ReadAsJsonAsync<EnvironmentOperationDto>();
    }

    private static async Task<(Guid EnvironmentId, Guid OperationId, string NamespaceName)> CreateDeletingEnvironmentAsync(
        CloudCrateDbContext db,
        HttpClient client,
        string prefix)
    {
        var environmentId = await SeedReadyEnvironmentAsync(db, prefix);
        var namespaceName = await db.Environments.AsNoTracking()
            .Where(e => e.Id == environmentId)
            .Select(e => e.Namespace)
            .SingleAsync();
        using var response = await client.DeleteAsync($"/api/environments/{environmentId}");
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var deletion = await response.ReadAsJsonAsync<EnvironmentOperationDto>();
        return (environmentId, deletion.Operation.Id, namespaceName);
    }

    private static async Task<Guid> SeedReadyEnvironmentAsync(
        CloudCrateDbContext db,
        string prefix,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? expiresAt = null)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var versionId = await db.ApplicationVersions
            .Where(v => v.ApplicationId == "sample-app" && v.Version == "1.0.0")
            .Select(v => v.Id)
            .SingleAsync();
        var created = createdAt ?? DateTimeOffset.UtcNow.AddMinutes(-5);
        var environment = new EnvironmentEntity(
            Guid.NewGuid(),
            $"{prefix}-{suffix}",
            $"cc-{prefix}-{suffix}",
            "sample-app",
            versionId,
            null,
            created,
            expiresAt ?? created.AddHours(2));
        environment.MarkProvisioning(created);
        environment.MarkReady(created.AddSeconds(1));
        db.Environments.Add(environment);
        await db.SaveChangesAsync();
        return environment.Id;
    }

    private static async Task ProcessUntilIdleAsync(OperationProcessor processor, int maxIterations = 10)
    {
        for (var iteration = 0; iteration < maxIterations; iteration++)
        {
            if (!await processor.ProcessNextAsync(CancellationToken.None))
            {
                return;
            }
        }

        throw new InvalidOperationException("Worker did not become idle within the expected number of iterations.");
    }

    private static WorkerOptions CreateWorkerOptions(int maxAttempts = 3)
    {
        return new WorkerOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(30),
            MaxOperationAttempts = maxAttempts,
            RetryBaseDelay = TimeSpan.Zero,
            RetryMaxDelay = TimeSpan.Zero,
            ReadinessTimeout = TimeSpan.FromSeconds(2),
            ReadinessPollInterval = TimeSpan.FromMilliseconds(5),
            CleanupTimeout = TimeSpan.FromSeconds(2),
            CleanupPollInterval = TimeSpan.FromMilliseconds(5),
            ExpirationBatchSize = 50,
            ReconciliationBatchSize = 50
        };
    }

    private static OperationProcessor CreateOperationProcessor(
        CloudCrateDbContext db,
        IKubernetesGateway gateway,
        WorkerOptions options)
    {
        return new OperationProcessor(
            db,
            gateway,
            Options.Create(options),
            Options.Create(new EnvironmentUrlOptions
            {
                Scheme = "http",
                BaseDomain = "apps.test",
                Port = 30080
            }),
            Options.Create(new KubernetesOptions
            {
                ManagedBy = "cloudcrate",
                IngressClassName = "nginx",
                ImagePullPolicy = "IfNotPresent"
            }),
            TimeProvider.System,
            NullLogger<OperationProcessor>.Instance);
    }

    private static ExpirationProcessor CreateExpirationProcessor(
        CloudCrateDbContext db,
        WorkerOptions options)
    {
        return new ExpirationProcessor(
            db,
            Options.Create(options),
            TimeProvider.System,
            NullLogger<ExpirationProcessor>.Instance);
    }

    private static ReconciliationProcessor CreateReconciliationProcessor(
        CloudCrateDbContext db,
        IKubernetesGateway gateway,
        WorkerOptions options)
    {
        return new ReconciliationProcessor(
            db,
            gateway,
            Options.Create(options),
            TimeProvider.System,
            NullLogger<ReconciliationProcessor>.Instance);
    }

    private static EnvironmentResourcesDto ReadyResources(string image, int replicas = 1)
    {
        var now = DateTimeOffset.UtcNow;
        var pods = Enumerable.Range(0, replicas)
            .Select(index => new PodStatusDto(
                $"pod-{index + 1}",
                "Running",
                Ready: true,
                RestartCount: 0,
                StartedAt: now,
                NodeName: "node-1",
                Image: image))
            .ToList();
        return new EnvironmentResourcesDto(
            ClusterReachable: true,
            Error: null,
            ObservedAt: now,
            NamespacePhase: "Active",
            Deployments:
            [
                new DeploymentStatusDto(
                    KubernetesResourceFactory.DeploymentName,
                    replicas,
                    replicas,
                    replicas,
                    replicas,
                    1,
                    1)
            ],
            Pods: pods,
            Services:
            [
                new ServiceStatusDto(KubernetesResourceFactory.ServiceName, "10.0.0.1", [80])
            ],
            Ingresses:
            [
                new IngressStatusDto(KubernetesResourceFactory.IngressName, "app.test", ["127.0.0.1"])
            ]);
    }

    private static EnvironmentResourcesDto UnhealthyResources()
    {
        return new EnvironmentResourcesDto(
            ClusterReachable: true,
            Error: null,
            ObservedAt: DateTimeOffset.UtcNow,
            NamespacePhase: "Active",
            Deployments:
            [
                new DeploymentStatusDto(
                    KubernetesResourceFactory.DeploymentName,
                    DesiredReplicas: 1,
                    ReadyReplicas: 0,
                    AvailableReplicas: 0,
                    UpdatedReplicas: 0,
                    ObservedGeneration: 1,
                    Generation: 1)
            ],
            Pods: [],
            Services:
            [
                new ServiceStatusDto(KubernetesResourceFactory.ServiceName, "10.0.0.1", [80])
            ],
            Ingresses:
            [
                new IngressStatusDto(KubernetesResourceFactory.IngressName, "app.test", ["127.0.0.1"])
            ]);
    }

    private static EnvironmentResourcesDto UnreachableResources()
    {
        return new EnvironmentResourcesDto(
            ClusterReachable: false,
            Error: "Kubernetes API is unavailable.",
            ObservedAt: DateTimeOffset.UtcNow,
            NamespacePhase: null,
            Deployments: [],
            Pods: [],
            Services: [],
            Ingresses: []);
    }

    private static EnvironmentResourcesDto NamespacePhaseResources(string namespacePhase)
    {
        return new EnvironmentResourcesDto(
            ClusterReachable: true,
            Error: null,
            ObservedAt: DateTimeOffset.UtcNow,
            NamespacePhase: namespacePhase,
            Deployments: [],
            Pods: [],
            Services: [],
            Ingresses: []);
    }
}
