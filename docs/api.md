# API Contract

> Status: complete, including authentication, environment lifecycle, live Kubernetes reads and background worker processing. The API never mutates Kubernetes directly; the Angular dashboard consumes this contract.

## Conventions

- JSON, camelCase, UTC ISO-8601 timestamps.
- Errors use RFC 7807 ProblemDetails with a stable `code` extension and `traceId`.
- Authentication: operator login sets an HttpOnly, SameSite=Strict session cookie. `/health`, `/ready` and `/api/auth/login` are anonymous; all other endpoints require authentication.
- Operations are asynchronous: create, delete, restart and redeploy return `202 Accepted` with `Location` and `{ environment, operation }`. The operation is processed asynchronously by the background worker.

## Endpoints

| Method | Path | Notes |
|---|---|---|
| `POST` | `/api/auth/login` | Body `{ key }`; sets session cookie |
| `POST` | `/api/auth/logout` | Clears session cookie; returns `204` |
| `GET` | `/api/auth/me` | Current authentication status |
| `POST` | `/api/environments` | `202 Accepted` with `Location` and `{ environment, operation }` |
| `GET` | `/api/environments` | Search, status/application filters, pagination |
| `GET` | `/api/environments/{id}` | Includes active operation summary |
| `DELETE` | `/api/environments/{id}` | `202`, enqueues a `Delete` operation |
| `POST` | `/api/environments/{id}/restart` | `202`, enqueues a `Restart` operation |
| `POST` | `/api/environments/{id}/redeploy` | `202`, optional `{ version }`; enqueues a `Redeploy` operation |
| `POST` | `/api/environments/{id}/extend` | `200`, body `{ additionalMinutes }`; returns updated `EnvironmentDetailDto` |
| `GET` | `/api/environments/{id}/resources` | Live Kubernetes state; degrades with `clusterReachable: false` |
| `GET` | `/api/environments/{id}/events` | Live namespace events; degrades with `clusterReachable: false` |
| `GET` | `/api/environments/{id}/logs` | Bounded pod logs; optional `pod`, `container`, `tailLines` |
| `GET` | `/api/applications` | Catalog |
| `GET` | `/api/applications/{id}` | Application with versions |
| `GET` | `/api/activity` | Paginated, filterable activity |
| `GET` | `/api/dashboard` | Database-backed operational summary |
| `GET` | `/health` | Liveness, no dependencies |
| `GET` | `/ready` | Readiness, database dependency |
| `GET` | `/api/info` | Version, commit, build time, limits, component status |

## Environment lifecycle requests

### Create

`POST /api/environments`

```json
{
  "name": "feature-checkout",
  "applicationId": "sample-app",
  "version": "1.1.0",
  "description": "Checkout feature environment",
  "lifetimeMinutes": 120
}
```

- `name` is required, trimmed and limited to `MaxEnvironmentNameLength` characters; names can be reused only after the previous environment reaches `Deleted`.
- `applicationId` is required. `version` defaults to the application's default version when omitted.
- `description` is optional and limited to 500 characters.
- `lifetimeMinutes` defaults to `DefaultLifetimeMinutes` and must be between `MinLifetimeMinutes` and `MaxLifetimeDays`.
- Success: `202 Accepted`, `Location: /api/environments/{id}`, body `EnvironmentOperationDto`.

### Delete, restart and redeploy

- `DELETE /api/environments/{id}`: requires `Pending`, `Provisioning`, `Ready`, `Failed` or `Expired`; moves the environment to `Deleting` and enqueues `Delete`.
- `POST /api/environments/{id}/restart`: allowed for `Ready` or `Failed`; enqueues `Restart` without changing the environment status immediately.
- `POST /api/environments/{id}/redeploy`: allowed for `Ready` or `Failed`; body is optional, for example `{ "version": "1.1.0" }`. When a new version is supplied, the environment's application version changes immediately and a `Redeploy` operation is enqueued.
- Only one `Pending` or `Running` operation may exist per environment. A concurrent request returns `409 Conflict` with `operation_in_progress`.

### Extend

`POST /api/environments/{id}/extend`

```json
{
  "additionalMinutes": 60
}
```

- Allowed for `Ready` or `Failed`.
- Extends from the current expiration when it is still in the future, otherwise from the current time.
- The resulting expiration cannot exceed `MaxLifetimeDays` from the environment's creation time.
- Success: `200 OK` with `EnvironmentDetailDto`.

## Background processing

- The worker claims queued operations with PostgreSQL row locking and leases, recovers stale leases, and retries transient Kubernetes API or cleanup failures with backoff until the configured attempt limit.
- Provision and redeploy operations wait for the namespace, deployment, service, ingress and expected pod image before marking the environment `Ready`. Restart waits for a new deployment generation and a ready pod with the expected image.
- Delete operations first transition the environment to `Deleting`, verify namespace ownership, delete the namespace and poll until it is gone before marking the environment `Deleted`.
- Cleanup failures keep the environment in `Deleting`, expose `lastError` and `lastErrorCategory`, and log a `CleanupFailed` activity. Ownership, configuration and readiness-timeout failures are not retried.
- The expiration loop marks due environments `Expired` and enqueues `Delete`, skipping environments with active operations.
- The reconciliation loop checks `Ready` environments; unhealthy or missing resources mark the environment `Failed` with an explanatory activity, while unreachable clusters are skipped.
- Worker behavior is configured through the `CloudCrate:Worker` section (poll intervals, lease duration, attempt limit, backoff, readiness/cleanup timeouts, expiration and reconciliation intervals).

## Live Kubernetes reads

- `GET /api/environments/{id}/resources`: returns namespace phase, deployments, pods, services and ingresses filtered by CloudCrate ownership labels.
- `GET /api/environments/{id}/events`: returns up to 100 recent namespace events, newest first.
- `GET /api/environments/{id}/logs`: optional `pod`, `container` and `tailLines`; `tailLines` must be at least 1 and is clamped to `MaxLogLines`. Output is bounded to 65,536 characters with `truncated` set when clipped.
- If `CloudCrate:Kubernetes` is not configured or the cluster is unreachable, these endpoints still return `200 OK` with `clusterReachable: false` and an explanatory `error`; they do not fabricate cluster data.
- A missing environment returns `404 environment_not_found`; invalid `tailLines` returns `400 invalid_tail_lines`.

## Component status

`GET /api/info` reports:

- `components.database.status`: `Available` or `Unavailable`.
- `components.kubernetes.status`: `NotConfigured`, `Available` or `Unavailable`, with optional `detail` and `latencyMs`.
- `limits.defaultLifetimeMinutes` alongside the other configured platform limits.

## Error codes

| HTTP | Example `code` values |
|---|---|
| `400` | `invalid_name`, `invalid_application`, `invalid_description`, `invalid_lifetime`, `invalid_additional_minutes`, `lifetime_limit_exceeded`, `invalid_tail_lines`, `invalid_page`, `invalid_page_size` |
| `401` | `unauthorized`, `invalid_credentials` |
| `404` | `application_not_found`, `application_version_not_found`, `default_version_not_available`, `environment_not_found` |
| `409` | `environment_name_conflict`, `namespace_conflict`, `namespace_unavailable`, `operation_in_progress`, `invalid_environment_state` |

## Creation response example

```json
{
  "environment": {
    "id": "9e7f0d2c-2a59-4a9e-a5f9-8d4e7fd6a111",
    "name": "feature-checkout",
    "status": "Pending",
    "namespace": "cc-feature-checkout-7f3a2c",
    "applicationId": "sample-app",
    "applicationVersion": "1.1.0",
    "expiresAt": "2026-12-21T12:00:00Z"
  },
  "operation": {
    "id": "7a1c5e34-90f2-4a7e-b0df-3c8d1e2f4a56",
    "kind": "Provision",
    "status": "Pending",
    "attemptCount": 0,
    "createdAt": "2026-12-20T12:00:00Z",
    "lastError": null
  }
}
```
