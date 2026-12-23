# syntax=docker/dockerfile:1.7
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props global.json .editorconfig ./
COPY src/CloudCrate.Domain/CloudCrate.Domain.csproj src/CloudCrate.Domain/
COPY src/CloudCrate.Application/CloudCrate.Application.csproj src/CloudCrate.Application/
COPY src/CloudCrate.Infrastructure/CloudCrate.Infrastructure.csproj src/CloudCrate.Infrastructure/
COPY src/CloudCrate.Api/CloudCrate.Api.csproj src/CloudCrate.Api/
RUN dotnet restore src/CloudCrate.Api/CloudCrate.Api.csproj

COPY src/ ./src/
RUN dotnet publish src/CloudCrate.Api/CloudCrate.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ENV DOTNET_EnableDiagnostics=0
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /home/app/.aspnet/DataProtection-Keys \
    && chown -R "$APP_UID:$APP_UID" /home/app

COPY --from=build /app/publish ./
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=3s --start-period=10s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/health || exit 1
ENTRYPOINT ["dotnet", "CloudCrate.Api.dll"]
