using CloudCrate.Application.Abstractions;
using CloudCrate.Application.Contracts;
using CloudCrate.Application.Kubernetes;
using CloudCrate.Application.Options;
using CloudCrate.Infrastructure.Kubernetes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CloudCrate.UnitTests;

public sealed class KubernetesGatewayTests
{
    [Fact]
    public async Task Unconfigured_gateway_reports_fallback_reads_and_rejects_writes()
    {
        using var gateway = CreateGateway(new KubernetesOptions());
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var target = new EnvironmentKubernetesTarget(
            Guid.NewGuid(),
            "checkout",
            "cc-checkout-abc123");

        var health = await gateway.CheckHealthAsync(token);
        Assert.False(health.Configured);
        Assert.False(health.Available);
        Assert.NotNull(health.Error);

        var resources = await gateway.GetResourcesAsync(target, token);
        Assert.False(resources.ClusterReachable);
        Assert.NotNull(resources.Error);
        Assert.Empty(resources.Deployments);
        Assert.Empty(resources.Pods);
        Assert.Empty(resources.Services);
        Assert.Empty(resources.Ingresses);

        var events = await gateway.GetEventsAsync(target, token);
        Assert.False(events.ClusterReachable);
        Assert.NotNull(events.Error);
        Assert.Empty(events.Events);

        var logs = await gateway.GetLogsAsync(target, podName: null, container: null, tailLines: null, token);
        Assert.False(logs.ClusterReachable);
        Assert.NotNull(logs.Error);
        Assert.Null(logs.Logs);

        var spec = CreateSpec();
        await Assert.ThrowsAsync<KubernetesNotConfiguredException>(() =>
            gateway.ApplyEnvironmentAsync(spec, token));
        await Assert.ThrowsAsync<KubernetesNotConfiguredException>(() =>
            gateway.DeleteEnvironmentAsync(spec.EnvironmentId, spec.Namespace, token));
        await Assert.ThrowsAsync<KubernetesNotConfiguredException>(() =>
            gateway.RestartDeploymentAsync(spec.EnvironmentId, spec.Namespace, DateTimeOffset.UtcNow, token));
    }

    [Fact]
    public async Task Invalid_kubeconfig_reports_unavailable_configuration_without_throwing()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing-kubeconfig-{Guid.NewGuid():N}.yaml");
        using var gateway = CreateGateway(new KubernetesOptions { KubeConfigPath = missingPath });
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;

        var health = await gateway.CheckHealthAsync(token);
        Assert.True(health.Configured);
        Assert.False(health.Available);
        Assert.Equal("Kubernetes client configuration could not be loaded.", health.Error);

        var resources = await gateway.GetResourcesAsync(
            new EnvironmentKubernetesTarget(Guid.NewGuid(), "checkout", "cc-checkout-abc123"),
            token);
        Assert.False(resources.ClusterReachable);
        Assert.Equal("Kubernetes client configuration could not be loaded.", resources.Error);
    }

    private static KubernetesGateway CreateGateway(KubernetesOptions options)
    {
        return new KubernetesGateway(
            Options.Create(options),
            NullLogger<KubernetesGateway>.Instance);
    }

    private static EnvironmentDesiredSpec CreateSpec()
    {
        return new EnvironmentDesiredSpec(
            Guid.Parse("5b5e7c62-7348-4e64-9b1f-5d4b1f7c0a11"),
            "checkout",
            "cc-checkout-abc123",
            "cc-checkout-abc123.apps.test",
            "sample-app",
            "Sample Application",
            "1.1.0",
            "registry.test/cloudcrate-sample-app:1.1.0",
            8080,
            1,
            "50m",
            "64Mi",
            "250m",
            "160Mi",
            "/healthz",
            "/readyz",
            "cloudcrate",
            "nginx",
            "IfNotPresent");
    }
}
