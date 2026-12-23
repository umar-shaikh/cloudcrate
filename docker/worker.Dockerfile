# syntax=docker/dockerfile:1.7
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props global.json .editorconfig ./
COPY src/CloudCrate.Domain/CloudCrate.Domain.csproj src/CloudCrate.Domain/
COPY src/CloudCrate.Application/CloudCrate.Application.csproj src/CloudCrate.Application/
COPY src/CloudCrate.Infrastructure/CloudCrate.Infrastructure.csproj src/CloudCrate.Infrastructure/
COPY src/CloudCrate.Worker/CloudCrate.Worker.csproj src/CloudCrate.Worker/
RUN dotnet restore src/CloudCrate.Worker/CloudCrate.Worker.csproj

COPY src/ ./src/
RUN dotnet publish src/CloudCrate.Worker/CloudCrate.Worker.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
ENV DOTNET_EnableDiagnostics=0
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish ./
USER $APP_UID
ENTRYPOINT ["dotnet", "CloudCrate.Worker.dll"]
