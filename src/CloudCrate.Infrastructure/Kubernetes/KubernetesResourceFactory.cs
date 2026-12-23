using CloudCrate.Application.Kubernetes;
using k8s.Models;

namespace CloudCrate.Infrastructure.Kubernetes;

public static class KubernetesResourceFactory
{
    public const string LabelName = "app.kubernetes.io/name";
    public const string LabelInstance = "app.kubernetes.io/instance";
    public const string LabelManagedBy = "app.kubernetes.io/managed-by";
    public const string LabelEnvironmentId = "cloudcrate.io/environment-id";
    public const string AnnotationEnvironmentName = "cloudcrate.io/environment-name";
    public const string AnnotationApplicationId = "cloudcrate.io/application-id";
    public const string AnnotationApplicationVersion = "cloudcrate.io/application-version";
    public const string RestartedAtAnnotation = "cloudcrate.io/restarted-at";

    public const string ApplicationName = "cloudcrate-environment";
    public const string DeploymentName = "cloudcrate-app";
    public const string ServiceName = "cloudcrate-app";
    public const string IngressName = "cloudcrate-app";
    public const string ConfigMapName = "environment-info";
    public const string ResourceQuotaName = "cloudcrate-quota";
    public const string LimitRangeName = "cloudcrate-limits";
    public const string NetworkPolicyName = "cloudcrate-network-policy";

    public static Dictionary<string, string> BuildLabels(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [LabelName] = ApplicationName,
            [LabelInstance] = spec.Namespace,
            [LabelManagedBy] = spec.ManagedBy,
            [LabelEnvironmentId] = spec.EnvironmentId.ToString("D")
        };
    }

    public static Dictionary<string, string> BuildSelector(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [LabelName] = ApplicationName,
            [LabelEnvironmentId] = spec.EnvironmentId.ToString("D")
        };
    }

    public static V1Namespace CreateNamespace(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var labels = new Dictionary<string, string>(BuildLabels(spec), StringComparer.Ordinal)
        {
            ["pod-security.kubernetes.io/enforce"] = "restricted",
            ["pod-security.kubernetes.io/enforce-version"] = "latest",
            ["pod-security.kubernetes.io/audit"] = "restricted",
            ["pod-security.kubernetes.io/warn"] = "restricted"
        };

        return new V1Namespace
        {
            ApiVersion = "v1",
            Kind = "Namespace",
            Metadata = new V1ObjectMeta
            {
                Name = spec.Namespace,
                Labels = labels,
                Annotations = BuildAnnotations(spec)
            }
        };
    }

    public static V1ConfigMap CreateConfigMap(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new V1ConfigMap
        {
            ApiVersion = "v1",
            Kind = "ConfigMap",
            Metadata = BuildMetadata(spec, ConfigMapName),
            Data = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["CLOUDCRATE_MANAGED"] = "true",
                ["ENVIRONMENT_ID"] = spec.EnvironmentId.ToString("D"),
                ["ENVIRONMENT_NAME"] = spec.EnvironmentName,
                ["APPLICATION_ID"] = spec.ApplicationId,
                ["APPLICATION_NAME"] = spec.ApplicationName,
                ["APPLICATION_VERSION"] = spec.ApplicationVersion
            }
        };
    }

    public static V1ResourceQuota CreateResourceQuota(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new V1ResourceQuota
        {
            ApiVersion = "v1",
            Kind = "ResourceQuota",
            Metadata = BuildMetadata(spec, ResourceQuotaName),
            Spec = new V1ResourceQuotaSpec
            {
                Hard = new Dictionary<string, ResourceQuantity>(StringComparer.Ordinal)
                {
                    ["requests.cpu"] = new ResourceQuantity("500m"),
                    ["requests.memory"] = new ResourceQuantity("256Mi"),
                    ["limits.cpu"] = new ResourceQuantity("1"),
                    ["limits.memory"] = new ResourceQuantity("512Mi"),
                    ["pods"] = new ResourceQuantity("10"),
                    ["services"] = new ResourceQuantity("5"),
                    ["configmaps"] = new ResourceQuantity("10"),
                    ["secrets"] = new ResourceQuantity("5"),
                    ["persistentvolumeclaims"] = new ResourceQuantity("0")
                }
            }
        };
    }

    public static V1LimitRange CreateLimitRange(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new V1LimitRange
        {
            ApiVersion = "v1",
            Kind = "LimitRange",
            Metadata = BuildMetadata(spec, LimitRangeName),
            Spec = new V1LimitRangeSpec
            {
                Limits =
                [
                    new V1LimitRangeItem
                    {
                        Type = "Container",
                        DefaultProperty = new Dictionary<string, ResourceQuantity>(StringComparer.Ordinal)
                        {
                            ["cpu"] = new ResourceQuantity("250m"),
                            ["memory"] = new ResourceQuantity("128Mi")
                        },
                        DefaultRequest = new Dictionary<string, ResourceQuantity>(StringComparer.Ordinal)
                        {
                            ["cpu"] = new ResourceQuantity("50m"),
                            ["memory"] = new ResourceQuantity("64Mi")
                        },
                        Max = new Dictionary<string, ResourceQuantity>(StringComparer.Ordinal)
                        {
                            ["cpu"] = new ResourceQuantity("500m"),
                            ["memory"] = new ResourceQuantity("256Mi")
                        }
                    }
                ]
            }
        };
    }

    public static V1NetworkPolicy CreateNetworkPolicy(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new V1NetworkPolicy
        {
            ApiVersion = "networking.k8s.io/v1",
            Kind = "NetworkPolicy",
            Metadata = BuildMetadata(spec, NetworkPolicyName),
            Spec = new V1NetworkPolicySpec
            {
                PodSelector = new V1LabelSelector { MatchLabels = BuildSelector(spec) },
                PolicyTypes = ["Ingress", "Egress"],
                Ingress =
                [
                    new V1NetworkPolicyIngressRule
                    {
                        FromProperty =
                        [
                            new V1NetworkPolicyPeer
                            {
                                NamespaceSelector = new V1LabelSelector()
                            }
                        ],
                        Ports =
                        [
                            new V1NetworkPolicyPort
                            {
                                Protocol = "TCP",
                                Port = spec.ContainerPort
                            }
                        ]
                    }
                ],
                Egress =
                [
                    new V1NetworkPolicyEgressRule
                    {
                        To =
                        [
                            new V1NetworkPolicyPeer
                            {
                                NamespaceSelector = new V1LabelSelector
                                {
                                    MatchLabels = new Dictionary<string, string>(StringComparer.Ordinal)
                                    {
                                        ["kubernetes.io/metadata.name"] = "kube-system"
                                    }
                                }
                            }
                        ],
                        Ports =
                        [
                            new V1NetworkPolicyPort
                            {
                                Protocol = "UDP",
                                Port = 53
                            },
                            new V1NetworkPolicyPort
                            {
                                Protocol = "TCP",
                                Port = 53
                            }
                        ]
                    }
                ]
            }
        };
    }

    public static V1Deployment CreateDeployment(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var labels = BuildLabels(spec);
        var selector = BuildSelector(spec);

        return new V1Deployment
        {
            ApiVersion = "apps/v1",
            Kind = "Deployment",
            Metadata = BuildMetadata(spec, DeploymentName),
            Spec = new V1DeploymentSpec
            {
                Replicas = spec.Replicas,
                ProgressDeadlineSeconds = 300,
                RevisionHistoryLimit = 3,
                Strategy = new V1DeploymentStrategy
                {
                    Type = "RollingUpdate",
                    RollingUpdate = new V1RollingUpdateDeployment
                    {
                        MaxUnavailable = "0",
                        MaxSurge = "1"
                    }
                },
                Selector = new V1LabelSelector { MatchLabels = selector },
                Template = new V1PodTemplateSpec
                {
                    Metadata = new V1ObjectMeta
                    {
                        Labels = labels,
                        Annotations = BuildAnnotations(spec)
                    },
                    Spec = new V1PodSpec
                    {
                        Containers = [CreateApplicationContainer(spec)],
                        TerminationGracePeriodSeconds = 20,
                        AutomountServiceAccountToken = false,
                        SecurityContext = new V1PodSecurityContext
                        {
                            RunAsNonRoot = true,
                            SeccompProfile = new V1SeccompProfile { Type = "RuntimeDefault" }
                        }
                    }
                }
            }
        };
    }

    public static V1Service CreateService(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new V1Service
        {
            ApiVersion = "v1",
            Kind = "Service",
            Metadata = BuildMetadata(spec, ServiceName),
            Spec = new V1ServiceSpec
            {
                Type = "ClusterIP",
                Selector = BuildSelector(spec),
                Ports =
                [
                    new V1ServicePort
                    {
                        Name = "http",
                        Port = 80,
                        TargetPort = "http",
                        Protocol = "TCP"
                    }
                ]
            }
        };
    }

    public static V1Ingress CreateIngress(EnvironmentDesiredSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new V1Ingress
        {
            ApiVersion = "networking.k8s.io/v1",
            Kind = "Ingress",
            Metadata = new V1ObjectMeta
            {
                Name = IngressName,
                NamespaceProperty = spec.Namespace,
                Labels = BuildLabels(spec),
                Annotations = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["nginx.ingress.kubernetes.io/ssl-redirect"] = "false",
                    ["nginx.ingress.kubernetes.io/proxy-body-size"] = "1m"
                }
            },
            Spec = new V1IngressSpec
            {
                IngressClassName = spec.IngressClassName,
                Rules =
                [
                    new V1IngressRule
                    {
                        Host = spec.Host,
                        Http = new V1HTTPIngressRuleValue
                        {
                            Paths =
                            [
                                new V1HTTPIngressPath
                                {
                                    Path = "/",
                                    PathType = "Prefix",
                                    Backend = new V1IngressBackend
                                    {
                                        Service = new V1IngressServiceBackend
                                        {
                                            Name = ServiceName,
                                            Port = new V1ServiceBackendPort { Number = 80 }
                                        }
                                    }
                                }
                            ]
                        }
                    }
                ]
            }
        };
    }

    private static V1Container CreateApplicationContainer(EnvironmentDesiredSpec spec)
    {
        return new V1Container
        {
            Name = "app",
            Image = spec.Image,
            ImagePullPolicy = spec.ImagePullPolicy,
            Ports =
            [
                new V1ContainerPort
                {
                    Name = "http",
                    ContainerPort = spec.ContainerPort,
                    Protocol = "TCP"
                }
            ],
            EnvFrom =
            [
                new V1EnvFromSource
                {
                    ConfigMapRef = new V1ConfigMapEnvSource { Name = ConfigMapName }
                }
            ],
            Resources = new V1ResourceRequirements
            {
                Requests = new Dictionary<string, ResourceQuantity>(StringComparer.Ordinal)
                {
                    ["cpu"] = new ResourceQuantity(spec.CpuRequest),
                    ["memory"] = new ResourceQuantity(spec.MemoryRequest)
                },
                Limits = new Dictionary<string, ResourceQuantity>(StringComparer.Ordinal)
                {
                    ["cpu"] = new ResourceQuantity(spec.CpuLimit),
                    ["memory"] = new ResourceQuantity(spec.MemoryLimit)
                }
            },
            StartupProbe = CreateProbe(spec.HealthPath, periodSeconds: 5, failureThreshold: 30, timeoutSeconds: 2),
            LivenessProbe = CreateProbe(spec.HealthPath, periodSeconds: 10, failureThreshold: 3, timeoutSeconds: 3),
            ReadinessProbe = CreateProbe(spec.ReadinessPath, periodSeconds: 5, failureThreshold: 3, timeoutSeconds: 2),
            SecurityContext = new V1SecurityContext
            {
                RunAsNonRoot = true,
                AllowPrivilegeEscalation = false,
                ReadOnlyRootFilesystem = true,
                Capabilities = new V1Capabilities { Drop = ["ALL"] }
            }
        };
    }

    private static V1Probe CreateProbe(
        string path,
        int periodSeconds,
        int failureThreshold,
        int timeoutSeconds)
    {
        return new V1Probe
        {
            HttpGet = new V1HTTPGetAction
            {
                Path = path,
                Port = "http",
                Scheme = "HTTP"
            },
            PeriodSeconds = periodSeconds,
            FailureThreshold = failureThreshold,
            TimeoutSeconds = timeoutSeconds,
            SuccessThreshold = 1
        };
    }

    private static V1ObjectMeta BuildMetadata(EnvironmentDesiredSpec spec, string name)
    {
        return new V1ObjectMeta
        {
            Name = name,
            NamespaceProperty = spec.Namespace,
            Labels = BuildLabels(spec),
            Annotations = BuildAnnotations(spec)
        };
    }

    private static Dictionary<string, string> BuildAnnotations(EnvironmentDesiredSpec spec)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [AnnotationEnvironmentName] = spec.EnvironmentName,
            [AnnotationApplicationId] = spec.ApplicationId,
            [AnnotationApplicationVersion] = spec.ApplicationVersion
        };
    }
}
