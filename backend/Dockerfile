# syntax=docker/dockerfile:1
# EventFlow API, production image. Build context: backend/.  Runs as the image's non-root "app" user, listens on $PORT
# (default 8080; the platform sets it), and contains no configuration: every setting arrives as an environment variable
# (docs/DEPLOYMENT.md). The API never applies migrations; it refuses to start when the schema is missing.

# ---- build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# global.json is intentionally NOT copied: it pins a local SDK feature band (10.0.4xx)
# that the official sdk:10.0 image may not ship. The image's .NET 10 SDK is used instead.
COPY Directory.Build.props EventFlow.sln ./
COPY src/EventFlow.Api/EventFlow.Api.csproj src/EventFlow.Api/
COPY src/EventFlow.Application/EventFlow.Application.csproj src/EventFlow.Application/
COPY src/EventFlow.Domain/EventFlow.Domain.csproj src/EventFlow.Domain/
COPY src/EventFlow.Infrastructure/EventFlow.Infrastructure.csproj src/EventFlow.Infrastructure/
RUN dotnet restore src/EventFlow.Api/EventFlow.Api.csproj

COPY src/ src/
RUN dotnet publish src/EventFlow.Api/EventFlow.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ---- runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# PORT is read by the API itself (Program.cs). The base image's ASPNETCORE_HTTP_PORTS is cleared so it cannot compete with it.
ENV PORT=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS= \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_gcServer=0
EXPOSE 8080

COPY --from=build /app/publish .

# The official image provides a non-root "app" user.
USER $APP_UID

# The runtime image has no curl: the API's own `healthcheck` verb asks /health/live on $PORT (exit 0 healthy, 1 not).
HEALTHCHECK --interval=30s --timeout=5s --start-period=40s --retries=3 CMD ["dotnet", "EventFlow.Api.dll", "healthcheck"]

ENTRYPOINT ["dotnet", "EventFlow.Api.dll"]
