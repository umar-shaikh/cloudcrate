using CloudCrate.Application.Contracts;
using CloudCrate.Application.Kubernetes;
using CloudCrate.Domain.Enums;

namespace CloudCrate.Application.Abstractions;

public interface IKubernetesGateway
{
    Task<KubernetesHealth> CheckHealthAsync(CancellationToken cancellationToken);

    Task ApplyEnvironmentAsync(EnvironmentDesiredSpec spec, CancellationToken cancellationToken);

    Task DeleteEnvironmentAsync(Guid environmentId, string namespaceName, CancellationToken cancellationToken);

    Task RestartDeploymentAsync(
        Guid environmentId,
        string namespaceName,
        DateTimeOffset restartedAt,
        CancellationToken cancellationToken);

    Task<EnvironmentResourcesDto> GetResourcesAsync(
        EnvironmentKubernetesTarget target,
        CancellationToken cancellationToken);

    Task<EnvironmentEventsDto> GetEventsAsync(
        EnvironmentKubernetesTarget target,
        CancellationToken cancellationToken);

    Task<EnvironmentLogsDto> GetLogsAsync(
        EnvironmentKubernetesTarget target,
        string? podName,
        string? container,
        int? tailLines,
        CancellationToken cancellationToken);
}

public class KubernetesGatewayException : Exception
{
    public KubernetesGatewayException(string message, ErrorCategory category)
        : this(message, category, null)
    {
    }

    public KubernetesGatewayException(string message, ErrorCategory category, Exception? innerException)
        : base(message, innerException)
    {
        Category = category;
    }

    public ErrorCategory Category { get; }
}

public sealed class KubernetesOwnershipException : KubernetesGatewayException
{
    public KubernetesOwnershipException(string message)
        : base(message, ErrorCategory.CleanupFailed)
    {
    }
}

public sealed class KubernetesNotConfiguredException : KubernetesGatewayException
{
    public KubernetesNotConfiguredException()
        : base("Kubernetes integration is not configured.", ErrorCategory.KubernetesApiUnavailable)
    {
    }
}
