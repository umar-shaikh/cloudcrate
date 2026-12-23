using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudCrate.IntegrationTests;

public sealed class CloudCrateApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    public const string OperatorKey = "integration-test-operator-key";

    private static readonly string OperatorKeyHash = OperatorKeyHasher.Hash(OperatorKey, iterations: 10_000);

    public static string OperatorKeyHashValue => OperatorKeyHash;

    private readonly string _connectionString = string.IsNullOrWhiteSpace(connectionString)
        ? throw new ArgumentException("A test database connection string is required.", nameof(connectionString))
        : connectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = _connectionString,
                ["CloudCrate:Auth:OperatorKeyHash"] = OperatorKeyHash,
                ["CloudCrate:Auth:LoginPermitLimit"] = "10000",
                ["CloudCrate:Catalog:ImageRegistry"] = "registry.test",
                ["CloudCrate:EnvironmentUrl:BaseDomain"] = "apps.test",
                ["CloudCrate:EnvironmentUrl:Port"] = "30080"
            });
        });
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IKubernetesGateway>();
            services.AddSingleton<FakeKubernetesGateway>();
            services.AddSingleton<IKubernetesGateway>(provider =>
                provider.GetRequiredService<FakeKubernetesGateway>());
        });
    }
}
