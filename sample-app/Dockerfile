FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY CloudCrate.SampleApp.csproj ./
RUN dotnet restore CloudCrate.SampleApp.csproj

COPY Program.cs ./
ARG APP_VERSION=0.0.0-dev
RUN dotnet publish CloudCrate.SampleApp.csproj \
  --configuration Release \
  --output /app/publish \
  --no-restore \
  -p:Version=${APP_VERSION} \
  /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ARG APP_VERSION=0.0.0-dev
ENV APP_VERSION=${APP_VERSION} \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0

LABEL org.opencontainers.image.title="CloudCrate Sample Application" \
      org.opencontainers.image.description="Reference application managed by CloudCrate" \
      org.opencontainers.image.version="${APP_VERSION}"

COPY --from=build /app/publish ./

USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "CloudCrate.SampleApp.dll"]
