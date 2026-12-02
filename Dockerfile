# syntax=docker/dockerfile:1

# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy solution and project files first for restore layer caching
COPY Directory.Build.props ./
COPY FleetVision.sln ./
COPY src/FleetVision.Core/FleetVision.Core.csproj src/FleetVision.Core/
COPY src/FleetVision.Application/FleetVision.Application.csproj src/FleetVision.Application/
COPY src/FleetVision.Infrastructure/FleetVision.Infrastructure.csproj src/FleetVision.Infrastructure/
COPY src/FleetVision.Web/FleetVision.Web.csproj src/FleetVision.Web/

RUN dotnet restore src/FleetVision.Web/FleetVision.Web.csproj

# Copy full source and publish
COPY src/ src/
RUN dotnet publish src/FleetVision.Web/FleetVision.Web.csproj -c Release -o /app/publish /p:UseAppHost=false --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

COPY --from=build /app/publish .
RUN mkdir -p /app/logs

ENV ASPNETCORE_ENVIRONMENT=Production
ENV DOTNET_RUNNING_IN_CONTAINER=true

EXPOSE 10000

# Bind dynamically to Render's $PORT (defaults to 10000 locally)
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT:-10000} exec dotnet FleetVision.Web.dll"]
