using CloudCrate.Application.Naming;
using CloudCrate.Application.Options;
using CloudCrate.Domain.Entities;
using ApplicationEntity = CloudCrate.Domain.Entities.Application;
using EnvironmentEntity = CloudCrate.Domain.Entities.Environment;

namespace CloudCrate.Application.Kubernetes;

public static class EnvironmentSpecPlanner
{
    public static EnvironmentDesiredSpec Create(
        EnvironmentEntity environment,
        ApplicationEntity application,
        ApplicationVersion version,
        EnvironmentUrlOptions urlOptions,
        KubernetesOptions kubernetesOptions)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(urlOptions);
        ArgumentNullException.ThrowIfNull(kubernetesOptions);

        var image = $"{version.ImageRepository}:{version.ImageTag}";
        return new EnvironmentDesiredSpec(
            environment.Id,
            environment.Name,
            environment.Namespace,
            EnvironmentUrlBuilder.BuildHost(environment.Namespace, urlOptions.BaseDomain),
            application.Id,
            application.Name,
            version.Version,
            image,
            version.Port,
            version.Replicas,
            version.CpuRequest,
            version.MemoryRequest,
            version.CpuLimit,
            version.MemoryLimit,
            version.HealthPath,
            version.ReadinessPath,
            kubernetesOptions.ManagedBy,
            kubernetesOptions.IngressClassName,
            kubernetesOptions.ImagePullPolicy);
    }
}
