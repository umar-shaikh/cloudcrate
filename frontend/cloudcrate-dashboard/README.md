# CloudCrate Dashboard

Angular 22 operator console for CloudCrate. It is a standalone, route-lazy application that talks to the ASP.NET Core API under `/api` using cookie sessions.

## Features

- Operator login with safe internal return URLs and expired-session messaging.
- Operational overview with live counts, status distribution, recent activity and terminated environments.
- Environment list with search, status/application filters and pagination.
- Environment creation from the application catalog with platform-limit validation and a provisioning preview.
- Environment detail with live Kubernetes resources, events, logs and restart/redeploy/extend/delete actions.
- Application catalog, audit activity, system status and not-found pages.
- Custom responsive design system, skeleton/error/empty states and inline SVG icons without a UI library.

## Development

Node 22 is pinned in `.nvmrc` and `package-lock.json`. A local Node installation is not required; run npm through the repository Docker wrapper.

Start the API on `http://localhost:5000`, then from the repository root:

```bash
./scripts/node.sh npm start
```

Open `http://localhost:4200`. The dev server uses `proxy.conf.json` to forward `/api` requests to the API and preserves the session cookie. Install or refresh dependencies with `./scripts/node.sh npm install`.

## Build

```bash
./scripts/node.sh npm run build
```

Production artifacts are written to `dist/cloudcrate-dashboard/browser`. The root `compose.yaml` builds the multi-stage `Dockerfile` (Node 22 build, unprivileged nginx runtime) and serves the SPA with `nginx.conf`, including `/api/` proxying and `/health`.

```bash
docker compose up -d --build --wait
./scripts/smoke-local.sh
```

The production container runs as nginx UID 101, listens on port 8080 and does not need a local Node installation.

## Test

```bash
./scripts/node.sh npm test -- --watch=false
```

The suite uses Vitest with jsdom and covers the API client, ProblemDetails error handling, authentication service/guards/interceptor, pipes, dashboard rendering and environment creation.

## Structure

```text
src/app/
├── core/
│   ├── api/       # typed DTOs, API client and error extraction
│   ├── auth/      # session state, service, guards and interceptor
│   └── ui/        # enum label and relative-time pipes
├── features/      # login, dashboard, environments, catalog, activity, system, not-found
├── layout/        # authenticated shell and navigation
├── app.config.ts  # HTTP, router and interceptor providers
└── app.routes.ts  # lazy route table with auth/guest guards
```

See the repository [README](../../README.md) and [architecture documentation](../../docs/architecture.md) for the full system context.
