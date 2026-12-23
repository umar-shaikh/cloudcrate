using CloudCrate.Application.Kubernetes;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Entities;
using ApplicationEntity = CloudCrate.Domain.Entities.Application;
using EnvironmentEntity = CloudCrate.Domain.Entities.Environment;

namespace CloudCrate.UnitTests;

public sealed class EnvironmentSpecPlannerTests
{
    [Fact]
    public void Create_MapsCatalogVersionAndKubernetesOptions()
    {
        var now = DateTimeOffset.UtcNow;
        var application = new ApplicationEntity(
            "sample-app",
            "Sample Application",
            "Reference application",
            string.Empty,
            now);
        var version = application.AddVersion(
            Guid.NewGuid(),
            "1.1.0",
            "registry.test/cloudcrate-sample-app",
            "1.1.0",
            port: 8080,
            replicas: 2,
            cpuRequest: "50m",
            memoryRequest: "64Mi",
            cpuLimit: "250m",
            memoryLimit: "160Mi",
            healthPath: "/healthz",
            readinessPath: "/readyz",
            isDefault: false,
            now);
        var environment = new EnvironmentEntity(
            Guid.NewGuid(),
            "checkout",
            "cc-checkout-abc123",
            application.Id,
            version.Id,
            "test environment",
            now,
            now.AddHours(1));
        var urlOptions = new EnvironmentUrlOptions
        {
            Scheme = "https",
            BaseDomain = "apps.test",
            Port = 443
        };
        var kubernetesOptions = new KubernetesOptions
        {
            IngressClassName = "traefik",
            ManagedBy = "cloudcrate-test",
            ImagePullPolicy = "Always"
        };

        var spec = EnvironmentSpecPlanner.Create(environment, application, version, urlOptions, kubernetesOptions);

        Assert.Equal(environment.Id, spec.EnvironmentId);
        Assert.Equal("checkout", spec.EnvironmentName);
        Assert.Equal("cc-checkout-abc123", spec.Namespace);
        Assert.Equal("cc-checkout-abc123.apps.test", spec.Host);
        Assert.Equal("sample-app", spec.ApplicationId);
        Assert.Equal("Sample Application", spec.ApplicationName);
        Assert.Equal("1.1.0", spec.ApplicationVersion);
        Assert.Equal("registry.test/cloudcrate-sample-app:1.1.0", spec.Image);
        Assert.Equal(8080, spec.ContainerPort);
        Assert.Equal(2, spec.Replicas);
        Assert.Equal("50m", spec.CpuRequest);
        Assert.Equal("64Mi", spec.MemoryRequest);
        Assert.Equal("250m", spec.CpuLimit);
        Assert.Equal("160Mi", spec.MemoryLimit);
        Assert.Equal("/healthz", spec.HealthPath);
        Assert.Equal("/readyz", spec.ReadinessPath);
        Assert.Equal("cloudcrate-test", spec.ManagedBy);
        Assert.Equal("traefik", spec.IngressClassName);
        Assert.Equal("Always", spec.ImagePullPolicy);
    }
}
