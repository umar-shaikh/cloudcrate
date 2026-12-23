export type EnvironmentStatus =
  'Pending' | 'Provisioning' | 'Ready' | 'Failed' | 'Deleting' | 'Deleted' | 'Expired';

export type OperationKind = 'Provision' | 'Redeploy' | 'Restart' | 'Delete';

export type OperationStatus = 'Pending' | 'Running' | 'Succeeded' | 'Failed' | 'Cancelled';

export type ErrorCategory =
  | 'Unknown'
  | 'KubernetesApiUnavailable'
  | 'ProvisioningFailed'
  | 'ImagePullFailed'
  | 'ApplicationStartupFailure'
  | 'ReadinessTimeout'
  | 'CleanupFailed';

export type ActivityType =
  | 'Created'
  | 'ProvisioningStarted'
  | 'ProvisioningSucceeded'
  | 'ProvisioningFailed'
  | 'BecameUnhealthy'
  | 'Recovered'
  | 'Restarted'
  | 'Redeployed'
  | 'Extended'
  | 'DeletionRequested'
  | 'Expired'
  | 'CleanupSucceeded'
  | 'CleanupFailed'
  | 'ManualDelete';

export type ActivitySeverity = 'Info' | 'Warning' | 'Error';

export interface AuthStatusResponse {
  authenticated: boolean;
  user: string | null;
}

export interface OperationReference {
  id: string;
  kind: OperationKind;
  status: OperationStatus;
  attemptCount: number;
  createdAt: string;
  lastError: string | null;
}

export interface EnvironmentSummary {
  id: string;
  name: string;
  status: EnvironmentStatus;
  namespace: string;
  applicationId: string;
  applicationName: string;
  applicationVersion: string;
  description: string | null;
  applicationUrl: string | null;
  createdAt: string;
  updatedAt: string;
  expiresAt: string;
  readyAt: string | null;
  deletionRequestedAt: string | null;
  deletedAt: string | null;
  lastError: string | null;
  lastErrorCategory: ErrorCategory | null;
}

export interface EnvironmentDetail extends EnvironmentSummary {
  activeOperation: OperationReference | null;
}

export interface EnvironmentOperation {
  environment: EnvironmentSummary;
  operation: OperationReference;
}

export interface ApplicationVersion {
  id: string;
  version: string;
  imageRepository: string;
  imageTag: string;
  port: number;
  replicas: number;
  cpuRequest: string;
  memoryRequest: string;
  cpuLimit: string;
  memoryLimit: string;
  healthPath: string;
  readinessPath: string;
  isDefault: boolean;
}

export interface Application {
  id: string;
  name: string;
  description: string;
  repositoryUrl: string;
  createdAt: string;
  versions: ApplicationVersion[];
}

export interface StatusCount {
  status: EnvironmentStatus;
  count: number;
}

export interface ActivityItem {
  id: number;
  environmentId: string | null;
  environmentName: string | null;
  type: ActivityType;
  severity: ActivitySeverity;
  message: string;
  detailsJson: string | null;
  createdAt: string;
}

export interface Dashboard {
  totalEnvironments: number;
  activeEnvironments: number;
  provisioningEnvironments: number;
  failedEnvironments: number;
  recentlyTerminatedEnvironments: number;
  cleanupFailures: number;
  statusDistribution: StatusCount[];
  recentActivity: ActivityItem[];
  recentlyTerminated: EnvironmentSummary[];
}

export interface PlatformLimits {
  minLifetimeMinutes: number;
  defaultLifetimeMinutes: number;
  maxLifetimeDays: number;
  maxEnvironmentNameLength: number;
  maxPageSize: number;
}

export interface ComponentStatus {
  status: string;
  detail: string | null;
  latencyMs: number | null;
}

export interface PlatformInfo {
  service: string;
  version: string;
  informationalVersion: string;
  commit: string;
  buildTime: string;
  environment: string;
  serverTimeUtc: string;
  limits: PlatformLimits;
  components: {
    database: ComponentStatus;
    kubernetes: ComponentStatus;
  };
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface DeploymentStatus {
  name: string;
  desiredReplicas: number;
  readyReplicas: number;
  availableReplicas: number;
  updatedReplicas: number;
  observedGeneration: number;
  generation: number;
}

export interface PodStatus {
  name: string;
  phase: string;
  ready: boolean;
  restartCount: number;
  startedAt: string | null;
  nodeName: string | null;
  image: string | null;
}

export interface ServiceStatus {
  name: string;
  clusterIP: string | null;
  ports: number[];
}

export interface IngressStatus {
  name: string;
  host: string | null;
  addresses: string[];
}

export interface EnvironmentResources {
  clusterReachable: boolean;
  error: string | null;
  observedAt: string;
  namespacePhase: string | null;
  deployments: DeploymentStatus[];
  pods: PodStatus[];
  services: ServiceStatus[];
  ingresses: IngressStatus[];
}

export interface EnvironmentEvent {
  lastTimestamp: string | null;
  type: string;
  reason: string;
  message: string;
  objectKind: string | null;
  objectName: string | null;
  count: number;
}

export interface EnvironmentEvents {
  clusterReachable: boolean;
  error: string | null;
  events: EnvironmentEvent[];
}

export interface EnvironmentLogs {
  clusterReachable: boolean;
  error: string | null;
  podName: string | null;
  container: string | null;
  logs: string | null;
  truncated: boolean;
}

export interface CreateEnvironmentRequest {
  name: string;
  applicationId: string;
  version?: string;
  description?: string;
  lifetimeMinutes?: number;
}

export interface EnvironmentListQuery {
  search?: string;
  status?: EnvironmentStatus | '';
  applicationId?: string;
  page?: number;
  pageSize?: number;
}

export interface ActivityListQuery {
  type?: ActivityType | '';
  environmentId?: string;
  page?: number;
  pageSize?: number;
}
