using System.Net;
using System.Net.Http.Json;
using CloudCrate.Api.Contracts;
using CloudCrate.Application.Contracts;
using CloudCrate.Domain.Entities;
using CloudCrate.Domain.Enums;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ActivityLogEntity = CloudCrate.Domain.Entities.ActivityLog;
using EnvironmentEntity = CloudCrate.Domain.Entities.Environment;
using ProvisioningOperationEntity = CloudCrate.Domain.Entities.ProvisioningOperation;

namespace CloudCrate.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class ApiEndpointTests(ApiFixture fixture)
{
    [Fact]
    public async Task Health_and_readiness_are_anonymous_and_report_database_state()
    {
        using var client = fixture.CreateAnonymousClient();

        var healthResponse = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
        var health = await healthResponse.ReadAsJsonAsync<HealthResponse>();
        Assert.Equal("Healthy", health.Status);
        Assert.Equal("CloudCrate.Api", health.Service);

        var readyResponse = await client.GetAsync("/ready");
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);
        var ready = await readyResponse.ReadAsJsonAsync<ReadinessResponse>();
        Assert.Equal("Ready", ready.Status);
        Assert.Equal("Available", ready.Database);
    }

    [Theory]
    [InlineData("/api/environments")]
    [InlineData("/api/applications")]
    [InlineData("/api/dashboard")]
    [InlineData("/api/activity")]
    [InlineData("/api/info")]
    public async Task Protected_endpoints_require_authentication_with_problem_details(string path)
    {
        using var client = fixture.CreateAnonymousClient();

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var document = await response.ReadAsDocumentAsync();
        Assert.Equal("unauthorized", document.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Login_rejects_invalid_key_and_accepts_valid_key()
    {
        using var client = fixture.CreateAnonymousClient();

        var wrongResponse = await client.PostAsJsonAsync("/api/auth/login", new { key = "wrong-key" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongResponse.StatusCode);
        using (var document = await wrongResponse.ReadAsDocumentAsync())
        {
            Assert.Equal("invalid_credentials", document.RootElement.GetProperty("code").GetString());
        }

        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { key = CloudCrateApiFactory.OperatorKey });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var login = await loginResponse.ReadAsJsonAsync<AuthStatusResponse>();
        Assert.True(login.Authenticated);
        Assert.Equal("operator", login.User);

        var meResponse = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);

        var logoutResponse = await client.PostAsync("/api/auth/logout", content: null);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);

        var meAfterLogout = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meAfterLogout.StatusCode);
    }

    [Fact]
    public async Task Login_rate_limit_is_partitioned_by_forwarded_client_ip_and_cookie_can_require_https()
    {
        var connectionString = System.Environment.GetEnvironmentVariable("CLOUDRATE_TEST_DB_CONNECTION");
        Assert.False(string.IsNullOrWhiteSpace(connectionString));
        var previousLimit = System.Environment.GetEnvironmentVariable("CloudCrate__Auth__LoginPermitLimit");
        var previousPolicy = System.Environment.GetEnvironmentVariable("CloudCrate__Auth__CookieSecurePolicy");
        System.Environment.SetEnvironmentVariable("CloudCrate__Auth__LoginPermitLimit", "2");
        System.Environment.SetEnvironmentVariable("CloudCrate__Auth__CookieSecurePolicy", "Always");

        try
        {
            await using var factory = new CloudCrateApiFactory(connectionString!);
            using var firstClient = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true
            });
            using var secondClient = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false,
                HandleCookies = true
            });
            firstClient.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.10");
            secondClient.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.11");

            for (var attempt = 0; attempt < 2; attempt++)
            {
                var rejected = await firstClient.PostAsJsonAsync("/api/auth/login", new { key = "wrong-key" });
                Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
            }

            var limited = await firstClient.PostAsJsonAsync("/api/auth/login", new { key = "wrong-key" });
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            using (var document = await limited.ReadAsDocumentAsync())
            {
                Assert.Equal("rate_limited", document.RootElement.GetProperty("code").GetString());
            }

            var otherClient = await secondClient.PostAsJsonAsync("/api/auth/login", new { key = "wrong-key" });
            Assert.Equal(HttpStatusCode.Unauthorized, otherClient.StatusCode);

            var login = await secondClient.PostAsJsonAsync(
                "/api/auth/login",
                new { key = CloudCrateApiFactory.OperatorKey });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            Assert.True(login.Headers.TryGetValues("Set-Cookie", out var cookies));
            var cookie = Assert.Single(cookies);
            Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("CloudCrate__Auth__LoginPermitLimit", previousLimit);
            System.Environment.SetEnvironmentVariable("CloudCrate__Auth__CookieSecurePolicy", previousPolicy);
        }
    }

    [Fact]
    public async Task Applications_endpoint_returns_seeded_catalog()
    {
        using var client = await fixture.CreateAuthenticatedClientAsync();

        var listResponse = await client.GetAsync("/api/applications");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var applications = await listResponse.ReadAsJsonAsync<List<ApplicationDto>>();

        var sampleApp = Assert.Single(applications, application => application.Id == "sample-app");
        Assert.Equal("Sample Application", sampleApp.Name);
        Assert.Equal(2, sampleApp.Versions.Count);
        Assert.Contains(sampleApp.Versions, version => version.Version == "1.0.0" && version.IsDefault);
        Assert.Contains(sampleApp.Versions, version => version.Version == "1.1.0" && !version.IsDefault);
        Assert.All(sampleApp.Versions, version =>
        {
            Assert.Equal("registry.test/cloudcrate-sample-app", version.ImageRepository);
            Assert.Equal(8080, version.Port);
            Assert.Equal("/healthz", version.HealthPath);
            Assert.Equal("/readyz", version.ReadinessPath);
        });

        var detailResponse = await client.GetAsync("/api/applications/sample-app");
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);

        var missingResponse = await client.GetAsync("/api/applications/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);
        using var document = await missingResponse.ReadAsDocumentAsync();
        Assert.Equal("application_not_found", document.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Environments_list_supports_search_filter_and_pagination()
    {
        await fixture.ResetOperationalDataAsync();
        var baseTime = DateTimeOffset.UtcNow.AddMinutes(-30);
        var checkoutFeature = await SeedEnvironmentAsync(
            "checkout-feature",
            "cc-checkout-feature-aaaaaa",
            EnvironmentStatus.Ready,
            baseTime);
        await SeedEnvironmentAsync(
            "payments-bugfix",
            "cc-payments-bugfix-bbbbbb",
            EnvironmentStatus.Failed,
            baseTime.AddMinutes(5),
            lastError: "Provisioning failed");
        var checkoutDocs = await SeedEnvironmentAsync(
            "checkout-docs",
            "cc-checkout-docs-cccccc",
            EnvironmentStatus.Deleted,
            baseTime.AddMinutes(10));

        using var client = await fixture.CreateAuthenticatedClientAsync();

        var searchResponse = await client.GetAsync("/api/environments?search=checkout");
        Assert.Equal(HttpStatusCode.OK, searchResponse.StatusCode);
        var searchResult = await searchResponse.ReadAsJsonAsync<PagedResult<EnvironmentSummaryDto>>();
        Assert.Equal(2, searchResult.TotalCount);
        Assert.Equal(2, searchResult.Items.Count);
        Assert.Equal(checkoutDocs.Id, searchResult.Items[0].Id);
        Assert.Equal(checkoutFeature.Id, searchResult.Items[1].Id);

        var statusResponse = await client.GetAsync("/api/environments?status=Failed");
        var statusResult = await statusResponse.ReadAsJsonAsync<PagedResult<EnvironmentSummaryDto>>();
        var failedEnvironment = Assert.Single(statusResult.Items);
        Assert.Equal("payments-bugfix", failedEnvironment.Name);
        Assert.Equal(ErrorCategory.ProvisioningFailed, failedEnvironment.LastErrorCategory);

        var appFilterResponse = await client.GetAsync("/api/environments?applicationId=missing-app");
        var appFilterResult = await appFilterResponse.ReadAsJsonAsync<PagedResult<EnvironmentSummaryDto>>();
        Assert.Equal(0, appFilterResult.TotalCount);
        Assert.Empty(appFilterResult.Items);

        var pagedResponse = await client.GetAsync("/api/environments?page=2&pageSize=2");
        var pagedResult = await pagedResponse.ReadAsJsonAsync<PagedResult<EnvironmentSummaryDto>>();
        Assert.Equal(3, pagedResult.TotalCount);
        Assert.Equal(2, pagedResult.Page);
        Assert.Equal(2, pagedResult.PageSize);
        Assert.Equal(checkoutFeature.Id, Assert.Single(pagedResult.Items).Id);

        var invalidPageResponse = await client.GetAsync("/api/environments?page=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalidPageResponse.StatusCode);
        using var document = await invalidPageResponse.ReadAsDocumentAsync();
        Assert.Equal("invalid_page", document.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Environment_detail_returns_metadata_url_and_active_operation()
    {
        await fixture.ResetOperationalDataAsync();
        var environment = await SeedEnvironmentAsync(
            "checkout-feature",
            "cc-checkout-feature-dddddd",
            EnvironmentStatus.Failed,
            lastError: "Readiness timed out",
            errorCategory: ErrorCategory.ReadinessTimeout);

        var operationId = Guid.NewGuid();
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
            db.ProvisioningOperations.Add(new ProvisioningOperationEntity(
                operationId,
                environment.Id,
                OperationKind.Redeploy,
                DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        }

        using var client = await fixture.CreateAuthenticatedClientAsync();

        var response = await client.GetAsync($"/api/environments/{environment.Id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.ReadAsJsonAsync<EnvironmentDetailDto>();
        Assert.Equal("checkout-feature", detail.Name);
        Assert.Equal(EnvironmentStatus.Failed, detail.Status);
        Assert.Equal("Sample Application", detail.ApplicationName);
        Assert.Equal("1.0.0", detail.ApplicationVersion);
        Assert.Equal("cc-checkout-feature-dddddd", detail.Namespace);
        Assert.Equal("http://cc-checkout-feature-dddddd.apps.test:30080", detail.ApplicationUrl);
        Assert.Equal("Readiness timed out", detail.LastError);
        Assert.Equal(ErrorCategory.ReadinessTimeout, detail.LastErrorCategory);
        Assert.NotNull(detail.ActiveOperation);
        Assert.Equal(operationId, detail.ActiveOperation.Id);
        Assert.Equal(OperationKind.Redeploy, detail.ActiveOperation.Kind);
        Assert.Equal(OperationStatus.Pending, detail.ActiveOperation.Status);

        var missingResponse = await client.GetAsync($"/api/environments/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);
        using var document = await missingResponse.ReadAsDocumentAsync();
        Assert.Equal("environment_not_found", document.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Dashboard_summarizes_database_state_without_fabrication()
    {
        await fixture.ResetOperationalDataAsync();
        await SeedEnvironmentAsync("ready-one", "cc-ready-one-aaaaaa", EnvironmentStatus.Ready);
        await SeedEnvironmentAsync("ready-two", "cc-ready-two-bbbbbb", EnvironmentStatus.Ready);
        await SeedEnvironmentAsync("pending-one", "cc-pending-one-cccccc", EnvironmentStatus.Pending);
        await SeedEnvironmentAsync("provisioning-one", "cc-provisioning-one-dddddd", EnvironmentStatus.Provisioning);
        await SeedEnvironmentAsync("failed-one", "cc-failed-one-eeeeee", EnvironmentStatus.Failed);
        await SeedEnvironmentAsync("expired-one", "cc-expired-one-ffffff", EnvironmentStatus.Expired);
        await SeedEnvironmentAsync("deleted-one", "cc-deleted-one-gggggg", EnvironmentStatus.Deleted);
        await SeedEnvironmentAsync(
            "deleting-one",
            "cc-deleting-one-hhhhhh",
            EnvironmentStatus.Deleting,
            lastError: "Namespace finalizer is blocking deletion",
            errorCategory: ErrorCategory.CleanupFailed);

        var now = DateTimeOffset.UtcNow;
        await SeedActivityAsync("oldest", ActivityType.Created, ActivitySeverity.Info, now.AddMinutes(-3));
        await SeedActivityAsync("middle", ActivityType.Restarted, ActivitySeverity.Info, now.AddMinutes(-2));
        await SeedActivityAsync("newest", ActivityType.CleanupFailed, ActivitySeverity.Error, now.AddMinutes(-1));

        using var client = await fixture.CreateAuthenticatedClientAsync();
        var response = await client.GetAsync("/api/dashboard");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dashboard = await response.ReadAsJsonAsync<DashboardDto>();

        Assert.Equal(8, dashboard.TotalEnvironments);
        Assert.Equal(2, dashboard.ActiveEnvironments);
        Assert.Equal(2, dashboard.ProvisioningEnvironments);
        Assert.Equal(1, dashboard.FailedEnvironments);
        Assert.Equal(2, dashboard.RecentlyTerminatedEnvironments);
        Assert.Equal(1, dashboard.CleanupFailures);
        Assert.Equal(7, dashboard.StatusDistribution.Count);
        Assert.Equal(2, CountFor(dashboard, EnvironmentStatus.Ready));
        Assert.Equal(1, CountFor(dashboard, EnvironmentStatus.Pending));
        Assert.Equal(1, CountFor(dashboard, EnvironmentStatus.Provisioning));
        Assert.Equal(1, CountFor(dashboard, EnvironmentStatus.Failed));
        Assert.Equal(1, CountFor(dashboard, EnvironmentStatus.Deleting));
        Assert.Equal(1, CountFor(dashboard, EnvironmentStatus.Deleted));
        Assert.Equal(1, CountFor(dashboard, EnvironmentStatus.Expired));
        Assert.Equal(2, dashboard.RecentlyTerminated.Count);
        Assert.Equal(3, dashboard.RecentActivity.Count);
        Assert.Equal("newest", dashboard.RecentActivity[0].Message);
        Assert.Equal(ActivityType.CleanupFailed, dashboard.RecentActivity[0].Type);
    }

    [Fact]
    public async Task Activity_endpoint_filters_by_type_environment_and_paginates()
    {
        await fixture.ResetOperationalDataAsync();
        var environmentOne = await SeedEnvironmentAsync("activity-one", "cc-activity-one-aaaaaa", EnvironmentStatus.Ready);
        var environmentTwo = await SeedEnvironmentAsync("activity-two", "cc-activity-two-bbbbbb", EnvironmentStatus.Ready);
        var now = DateTimeOffset.UtcNow;

        await SeedActivityAsync("first", ActivityType.Created, ActivitySeverity.Info, now.AddMinutes(-3), environmentOne.Id, environmentOne.Name);
        await SeedActivityAsync("second", ActivityType.Restarted, ActivitySeverity.Info, now.AddMinutes(-2), environmentOne.Id, environmentOne.Name);
        await SeedActivityAsync("third", ActivityType.CleanupFailed, ActivitySeverity.Error, now.AddMinutes(-1), environmentTwo.Id, environmentTwo.Name);

        using var client = await fixture.CreateAuthenticatedClientAsync();

        var typeResponse = await client.GetAsync("/api/activity?type=Restarted");
        var typeResult = await typeResponse.ReadAsJsonAsync<PagedResult<ActivityDto>>();
        var restarted = Assert.Single(typeResult.Items);
        Assert.Equal("second", restarted.Message);

        var environmentResponse = await client.GetAsync($"/api/activity?environmentId={environmentTwo.Id}");
        var environmentResult = await environmentResponse.ReadAsJsonAsync<PagedResult<ActivityDto>>();
        var fromEnvironmentTwo = Assert.Single(environmentResult.Items);
        Assert.Equal("third", fromEnvironmentTwo.Message);
        Assert.Equal(ActivitySeverity.Error, fromEnvironmentTwo.Severity);

        var pagedResponse = await client.GetAsync("/api/activity?page=2&pageSize=1");
        var pagedResult = await pagedResponse.ReadAsJsonAsync<PagedResult<ActivityDto>>();
        Assert.Equal(3, pagedResult.TotalCount);
        Assert.Equal("second", Assert.Single(pagedResult.Items).Message);
    }

    [Fact]
    public async Task Info_endpoint_reports_version_limits_and_component_status()
    {
        fixture.Kubernetes.Reset();
        using var client = await fixture.CreateAuthenticatedClientAsync();

        var response = await client.GetAsync("/api/info");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var info = await response.ReadAsJsonAsync<PlatformInfoDto>();

        Assert.Equal("CloudCrate.Api", info.Service);
        Assert.False(string.IsNullOrWhiteSpace(info.Version));
        Assert.False(string.IsNullOrWhiteSpace(info.InformationalVersion));
        Assert.Equal(7, info.Limits.MaxLifetimeDays);
        Assert.Equal(15, info.Limits.MinLifetimeMinutes);
        Assert.Equal(40, info.Limits.MaxEnvironmentNameLength);
        Assert.Equal("Available", info.Components.Database.Status);
        Assert.Equal("NotConfigured", info.Components.Kubernetes.Status);
    }

    [Fact]
    public async Task Database_allows_name_reuse_only_after_environment_is_deleted()
    {
        await fixture.ResetOperationalDataAsync();
        var environment = await SeedEnvironmentAsync("reusable-name", "cc-reusable-name-aaaaaa", EnvironmentStatus.Ready);

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            SeedEnvironmentAsync("reusable-name", "cc-reusable-name-bbbbbb", EnvironmentStatus.Pending));

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
            var tracked = await db.Environments.SingleAsync(e => e.Id == environment.Id);
            tracked.RequestDeletion(DateTimeOffset.UtcNow);
            tracked.MarkDeleted(DateTimeOffset.UtcNow);
            await db.SaveChangesAsync();
        }

        var reused = await SeedEnvironmentAsync("reusable-name", "cc-reusable-name-cccccc", EnvironmentStatus.Pending);
        Assert.NotEqual(environment.Id, reused.Id);
    }

    private static int CountFor(DashboardDto dashboard, EnvironmentStatus status)
    {
        return Assert.Single(dashboard.StatusDistribution, entry => entry.Status == status).Count;
    }

    private async Task<EnvironmentEntity> SeedEnvironmentAsync(
        string name,
        string namespaceName,
        EnvironmentStatus targetStatus,
        DateTimeOffset? createdAt = null,
        string? lastError = null,
        ErrorCategory? errorCategory = null)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        var version = await db.ApplicationVersions
            .AsNoTracking()
            .FirstAsync(v => v.Version == "1.0.0");

        var created = createdAt ?? DateTimeOffset.UtcNow;
        var environment = new EnvironmentEntity(
            Guid.NewGuid(),
            name,
            namespaceName,
            version.ApplicationId,
            version.Id,
            "Seeded test environment",
            created,
            created.AddHours(24));

        TransitionTo(environment, targetStatus, errorCategory, lastError);
        db.Environments.Add(environment);
        await db.SaveChangesAsync();
        return environment;
    }

    private static void TransitionTo(
        EnvironmentEntity environment,
        EnvironmentStatus targetStatus,
        ErrorCategory? errorCategory,
        string? lastError)
    {
        var now = DateTimeOffset.UtcNow;

        switch (targetStatus)
        {
            case EnvironmentStatus.Pending:
                break;
            case EnvironmentStatus.Provisioning:
                environment.MarkProvisioning(now);
                break;
            case EnvironmentStatus.Ready:
                environment.MarkProvisioning(now);
                environment.MarkReady(now);
                break;
            case EnvironmentStatus.Failed:
                environment.MarkProvisioning(now);
                environment.MarkFailed(
                    errorCategory ?? ErrorCategory.ProvisioningFailed,
                    lastError ?? "Provisioning failed",
                    now);
                break;
            case EnvironmentStatus.Expired:
                environment.MarkProvisioning(now);
                environment.MarkReady(now);
                environment.MarkExpired(now);
                break;
            case EnvironmentStatus.Deleting:
                environment.MarkProvisioning(now);
                if (lastError is null)
                {
                    environment.MarkReady(now);
                }
                else
                {
                    environment.MarkFailed(errorCategory ?? ErrorCategory.CleanupFailed, lastError, now);
                }

                environment.RequestDeletion(now);
                break;
            case EnvironmentStatus.Deleted:
                environment.MarkProvisioning(now);
                environment.MarkReady(now);
                environment.RequestDeletion(now);
                environment.MarkDeleted(now);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(targetStatus), targetStatus, "Unsupported seed status.");
        }
    }

    private async Task SeedActivityAsync(
        string message,
        ActivityType type,
        ActivitySeverity severity,
        DateTimeOffset createdAt,
        Guid? environmentId = null,
        string? environmentName = null)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();
        db.ActivityLogs.Add(new ActivityLogEntity(
            environmentId,
            environmentName,
            type,
            severity,
            message,
            detailsJson: null,
            createdAt));
        await db.SaveChangesAsync();
    }
}
