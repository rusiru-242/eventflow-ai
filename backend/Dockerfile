# syntax=docker/dockerfile:1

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

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

COPY --from=build /app/publish .

# The official image provides a non-root "app" user.
USER $APP_UID

ENTRYPOINT ["dotnet", "EventFlow.Api.dll"]
