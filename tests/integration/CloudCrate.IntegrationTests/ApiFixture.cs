using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CloudCrate.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CloudCrate.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}

public sealed class ApiFixture : IAsyncLifetime
{
    public ApiFixture()
    {
        var connectionString = Environment.GetEnvironmentVariable("CLOUDRATE_TEST_DB_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "CLOUDRATE_TEST_DB_CONNECTION must be set. Run ./scripts/test-backend.sh to provision the test database automatically.");
        }

        Factory = new CloudCrateApiFactory(connectionString);

        // WebApplicationFactory configuration callbacks run after minimal-API Program reads
        // builder.Configuration, so set the test overrides as environment variables before startup.
        Environment.SetEnvironmentVariable("ConnectionStrings__Postgres", connectionString);
        Environment.SetEnvironmentVariable("CloudCrate__Auth__OperatorKeyHash", CloudCrateApiFactory.OperatorKeyHashValue);
        Environment.SetEnvironmentVariable("CloudCrate__Auth__LoginPermitLimit", "10000");
        Environment.SetEnvironmentVariable("CloudCrate__Catalog__ImageRegistry", "registry.test");
        Environment.SetEnvironmentVariable("CloudCrate__EnvironmentUrl__BaseDomain", "apps.test");
        Environment.SetEnvironmentVariable("CloudCrate__EnvironmentUrl__Port", "30080");
    }

    public CloudCrateApiFactory Factory { get; }

    public FakeKubernetesGateway Kubernetes =>
        Factory.Services.GetRequiredService<FakeKubernetesGateway>();

    public Task InitializeAsync()
    {
        using var client = Factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
    }

    public HttpClient CreateAnonymousClient()
    {
        return Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
    }

    public async Task<HttpClient> CreateAuthenticatedClientAsync()
    {
        var client = CreateAnonymousClient();
        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new { key = CloudCrateApiFactory.OperatorKey });

        response.EnsureSuccessStatusCode();
        return client;
    }

    public async Task ResetOperationalDataAsync()
    {
        Kubernetes.Reset();
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudCrateDbContext>();

        await db.ActivityLogs.ExecuteDeleteAsync();
        await db.ProvisioningOperations.ExecuteDeleteAsync();
        await db.Environments.ExecuteDeleteAsync();
    }
}

internal static class TestJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task<T> ReadAsJsonAsync<T>(this HttpResponseMessage response)
    {
        await using var stream = await response.Content.ReadAsStreamAsync();
        var result = await JsonSerializer.DeserializeAsync<T>(stream, Options);
        return result ?? throw new InvalidOperationException("Response body was empty or invalid JSON.");
    }

    public static async Task<JsonDocument> ReadAsDocumentAsync(this HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(content);
    }
}
